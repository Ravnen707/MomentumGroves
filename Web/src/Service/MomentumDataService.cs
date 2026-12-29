using MomentumGroves.Data;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Models;
using MomentumGroves.Repositories;
using static MomentumGroves.Repositories.MomentumDataRepository;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MomentumGroves.Service;

public sealed partial class MomentumDataService
{
    private const string FoodKey = "sunhed.food.v1";
    private static readonly string[] DiaryMeasurements = ["kcal", "protein", "carbs", "fat", "fiber", "grams"];

    /// <summary>Conditionally replaces the local administrator's nutrition calendar.</summary>
    /// <param name="change">Observed and edited calendar documents.</param>
    /// <param name="token">Request cancellation.</param>
    /// <returns>False if another client changed the dates first.</returns>
    /// <exception cref="ArgumentException">The calendar contains invalid dates.</exception>
    public Task<bool> SaveBreaksAsync(NutritionStateChange change, CancellationToken token)
    {
        if (change.Original.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object) ||
            change.Value.ValueKind != JsonValueKind.Object || !change.Value.TryGetProperty("dates", out var dates) ||
            dates.ValueKind != JsonValueKind.Array || dates.EnumerateArray().Any(item =>
                item.ValueKind != JsonValueKind.String || !NutritionCalendar.Valid(item.GetString())))
        {
            throw new ArgumentException("Choose valid calendar dates.");
        }

        var keys = dates.EnumerateArray().Select(item => item.GetString()).Distinct().ToArray();
        var replacement = JsonSerializer.SerializeToElement(new { dates = keys });
        return _repository.CompareAndSaveAsync(new() { [NutritionCalendar.Key] = change with { Value = replacement } }, token);
    }
    private const string ProfileKey = "sunhed.profile.v1";
    private const string SickDayKey = "sunhed.sick-days.v1";
    private const string CheatDayKey = "sunhed.cheat-days.v1";
    private const string GoalKey = "sunhed.goal.v1";

    private readonly ILogger<MomentumDataService> _logger;
    private readonly MomentumDataRepository _repository;

    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        FoodKey, "sunhed.workouts.v1", TrainingDoneKey,
        "sunhed.training-programs.v1", "sunhed.training-programs.v2", "sunhed.training-programs.v3",
        TrainingHistoryKey,
        ProfileKey, GoalKey, CheatDayKey,
        SickDayKey, "sunhed.weight-history.v1",
        "sunhed.weight-goals.v1", "sunhed.fiber-start.v1",
        "momentum.drinks.recent.v1"
    };

    /// <summary>
    /// Initializes application state operations and prepares the configured state schema.
    /// </summary>
    /// <param name="environment">The environment that supplies the application content root.</param>
    /// <param name="logger">The logger for diagnostics and operation failures.</param>
    public MomentumDataService(IWebHostEnvironment environment, ILogger<MomentumDataService> logger)
        : this(PersonalDatabase.Local(environment), logger)
    {
    }

    /// <summary>
    /// Initializes application state operations and prepares the configured state schema.
    /// </summary>
    /// <param name="database">The configured personal database.</param>
    /// <param name="logger">The logger for diagnostics and operation failures.</param>
    public MomentumDataService(PersonalDatabase database, ILogger<MomentumDataService> logger)
    {
        _repository = new MomentumDataRepository(database);
        _logger = logger;
        try
        {
            database.InitializeState();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not initialize MomentumDataService storage");
            throw;
        }
    }

    /// <summary>
    /// Loads stored application state and normalizes the training document.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The JSON values keyed by their application state keys.</returns>
    public async Task<Dictionary<string, JsonElement>> ReadAllAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _repository.ReadAllAsync(cancellationToken);
            result[TrainingKey] = JsonSerializer.SerializeToElement(NormalizeTraining(
                result.TryGetValue(TrainingKey, out var current) ? JsonNode.Parse(current.GetRawText()) : null,
                result.TryGetValue(LegacyTrainingKey, out var legacy) ? JsonNode.Parse(legacy.GetRawText()) : null));

            return result;
        }
        catch (Exception exception)
            when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            _logger.LogError(exception, "Application data operation {Operation} failed", nameof(ReadAllAsync));
            throw;
        }
    }

    /// <summary>
    /// Validates and saves a state document that accepts unconditional updates.
    /// </summary>
    /// <param name="key">The application data key to validate or update.</param>
    /// <param name="value">The supplied value to process.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>A task that completes after the value is stored.</returns>
    public async Task SaveAsync(string key, JsonElement value, CancellationToken cancellationToken)
    {
        Validate(key, value);
        ValidateProfileInput(key, value);
        if (key == TrainingKey && JsonNode.Parse(value.GetRawText()) is JsonObject training)
        {
            ValidateExerciseWeights(training);
        }

        if (_repository.UsesCloudStorage && (key is TrainingKey or LegacyTrainingKey))
        {
            throw new ArgumentException("Use the training endpoint to save programmes.");
        }

        if (_repository.UsesCloudStorage && (key is FoodKey or ProfileKey or GoalKey or SickDayKey or CheatDayKey
            or "sunhed.weight-history.v1" or "sunhed.weight-goals.v1"))
        {
            throw new ArgumentException("Reload the page to use the current nutrition save endpoint.");
        }

        if (_repository.UsesCloudStorage && (key is TrainingDoneKey or TrainingHistoryKey))
        {
            throw new ArgumentException("Reload the page to use the current training completion endpoint.");
        }

        try
        {
            await _repository.SaveAsync(key, value, cancellationToken);
        }
        catch (Exception exception)
            when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            _logger.LogError(exception, "Application data operation {Operation} failed", nameof(SaveAsync));
            throw;
        }
    }

    /// <summary>
    /// Validates diary, day-flag and calculator changes and rejects stale snapshots.
    /// </summary>
    /// <param name="changes">The original and proposed values submitted by the browser.</param>
    /// <param name="token">The token used to cancel the save.</param>
    /// <returns>True if the save commits, or false if a stored value changed.</returns>
    /// <exception cref="ArgumentException">The change set or a submitted diary measurement is invalid.</exception>
    public async Task<bool> SaveNutritionAsync(Dictionary<string, NutritionStateChange> changes,
        CancellationToken token)
    {
        var diary = changes.Count == 1 && changes.ContainsKey(FoodKey);
        var calculator = changes.Count == 2 && changes.ContainsKey(ProfileKey) && changes.ContainsKey(GoalKey);
        var dayFlags = changes.Count == 1 && (changes.ContainsKey(SickDayKey) || changes.ContainsKey(CheatDayKey));
        var weight = changes.Count == 1 && (changes.ContainsKey("sunhed.weight-history.v1") || changes.ContainsKey("sunhed.weight-goals.v1"));
        if (!diary && !calculator && !dayFlags && !weight)
        {
            throw new ArgumentException(
                "Submit one diary, weight or day flag document, or the calculator profile and targets together.");
        }

        foreach (var (key, change) in changes)
        {
            var expectedKind = key == FoodKey ? JsonValueKind.Array : JsonValueKind.Object;
            if (change is null || change.Original.ValueKind == JsonValueKind.Undefined ||
                change.Value.ValueKind != expectedKind)
            {
                throw new ArgumentException("The original and replacement nutrition documents are required.");
            }

            Validate(key, change.Original);
            Validate(key, change.Value);
            ValidateProfileInput(key, change.Value);

            if (diary)
            {
                ValidateDiaryChanges(change);
            }
        }

        return await _repository.CompareAndSaveAsync(changes, token);
    }

    /// <summary>Rejects invalid body-fat measurements on proposed calculator profiles.</summary>
    /// <param name="key">State document identifier.</param>
    /// <param name="value">Replacement state.</param>
    /// <exception cref="ArgumentException">A supplied percentage is malformed or out of range.</exception>
    private static void ValidateProfileInput(string key, JsonElement value)
    {
        if (key == ProfileKey && value.ValueKind == JsonValueKind.Object &&
            value.TryGetProperty("bodyFatPercent", out var fat) && fat.ValueKind != JsonValueKind.Null &&
            (fat.ValueKind != JsonValueKind.Number || !fat.TryGetDouble(out var percent) || !NutritionCalculator.ValidBodyFat(percent)))
        {
            throw new ArgumentException("Invalid body-fat percentage.");
        }
    }

    /// <summary>Checks changed diary entries without imposing current limits on untouched historical snapshots.</summary>
    /// <param name="change">The original and replacement diary documents for the conditional save.</param>
    /// <exception cref="ArgumentException">A newly submitted measurement is invalid.</exception>
    private void ValidateDiaryChanges(NutritionStateChange change)
    {
        var originals = new Dictionary<string, JsonElement>();
        if (change.Original.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in change.Original.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("id", out var identifier))
                {
                    originals[identifier.ToString()] = entry;
                }
            }
        }

        foreach (var entry in change.Value.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                entry.TryGetProperty("id", out var identifier) &&
                originals.TryGetValue(identifier.ToString(), out var original) && JsonElement.DeepEquals(original, entry))
            {
                continue;
            }

            ValidateMeasurements(entry, _repository.UsesCloudStorage);
        }
    }

    /// <summary>Checks supplied values and applies the cloud diary bound only to final entry totals.</summary>
    /// <param name="entry">A diary snapshot, ingredient or nutritional basis.</param>
    /// <param name="limitTotals">Whether this is the top-level entry in a Supabase diary.</param>
    /// <exception cref="ArgumentException">A measurement or serving count cannot be stored.</exception>
    private static void ValidateMeasurements(JsonElement entry, bool limitTotals)
    {
        foreach (var key in DiaryMeasurements)
        {
            if (!entry.TryGetProperty(key, out var field) || field.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (ReadMeasurement(field) is not double amount || limitTotals && amount > NutritionPortions.MaximumDiaryValue)
            {
                throw new ArgumentException("Check the amount and nutritional values.");
            }
        }

        if (entry.TryGetProperty("servingQuantity", out var quantity) && quantity.ValueKind != JsonValueKind.Null &&
            (ReadMeasurement(quantity) is not double count || NutritionPortions.WholeServings(count) is null))
        {
            throw new ArgumentException("Enter a whole number of servings.");
        }

        foreach (var property in entry.EnumerateObject())
        {
            if (property.Name is ("per100g" or "per100ml" or "servingBasis") &&
                property.Value.ValueKind == JsonValueKind.Object)
            {
                ValidateMeasurements(property.Value, false);
            }
            else if (property.Name is ("ingredientItems" or "recipeIngredients") &&
                     property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var ingredient in property.Value.EnumerateArray())
                {
                    if (ingredient.ValueKind == JsonValueKind.Object)
                    {
                        ValidateMeasurements(ingredient, false);
                    }
                }
            }
        }
    }

    /// <summary>Reads numeric diary fields and compatible legacy numeric strings.</summary>
    /// <param name="field">The supplied JSON measurement.</param>
    /// <returns>A finite nonnegative measurement or null for invalid data.</returns>
    private static double? ReadMeasurement(JsonElement field)
    {
        if (field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out var amount))
        {
            return NutrientValue.IsNonNegative(amount) ? amount : null;
        }

        return field.ValueKind == JsonValueKind.String &&
               double.TryParse(field.GetString(), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var legacy) && NutrientValue.IsNonNegative(legacy)
            ? legacy : null;
    }

    /// <summary>
    /// Validates the entire batch before inserting missing values.
    /// </summary>
    /// <param name="values">The submitted values keyed by application data key.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The number of previously missing values inserted.</returns>
    public async Task<int> ImportMissingAsync(Dictionary<string, JsonElement> values,
        CancellationToken cancellationToken)
    {
        foreach (var (key, value) in values)
        {
            Validate(key, value);
        }

        try
        {
            return await _repository.ImportMissingAsync(values, cancellationToken);
        }
        catch (Exception exception)
            when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            _logger.LogError(exception, "Application data operation {Operation} failed",
                nameof(ImportMissingAsync));
            throw;
        }
    }

    /// <summary>
    /// Rejects unsupported application data keys and oversized JSON values.
    /// </summary>
    /// <param name="key">The application data key to validate or update.</param>
    /// <param name="value">The supplied value to process.</param>
    private void Validate(string key, JsonElement value)
    {
        if (!AllowedKeys.Contains(key))
        {
            _logger.LogWarning("Application data write rejected: unknown data key");
            throw new ArgumentException("Unknown data key.", nameof(key));
        }

        if (value.GetRawText().Length > 10_000_000)
        {
            _logger.LogWarning("Application data write rejected: value exceeds the size limit");
            throw new ArgumentException("The data value exceeds the size limit.", nameof(value));
        }
    }
}
