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
        }

        return await _repository.CompareAndSaveAsync(changes, token);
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
