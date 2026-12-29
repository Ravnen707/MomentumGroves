using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile.ViewModels;

/// <summary>Maintains one editable portion separately from the original account-bound source.</summary>
public class MealItemViewModel
{
    private readonly JsonObject _source;
    private readonly Func<CancellationToken, Task<(object? Source, bool Cached)>>? _reload;
    private readonly double? _recipeSize;
    private double? _pieceSize;

    /// <summary>Returns the original ingredient quantities scaled to the current portion.</summary>
    /// <param name="amount">Selected recipe amount.</param>
    /// <returns>Independent editor values in source order.</returns>
    public (string Name, string Unit, double Amount)[] Ingredients(double amount)
    {
        var parts = DiaryPortions.RegistrationIngredient(_source)["recipeIngredients"]!.AsArray();
        var factor = NutritionPortions.ConvertRecipeAmount(amount, Unit == "pc" ? 1 : InitialAmount, true)
                     ?? throw new DataStoreException("Check the recipe portion.");
        return parts.Select(part => (part!["name"]!.ToString(), part["unit"]!.ToString(),
            DiaryPortions.Number(part["amount"])!.Value * factor)).ToArray();
    }

    /// <summary>Replaces only the draft portion with adjusted recipe ingredients.</summary>
    /// <param name="amount">Selected portion before adjustment.</param>
    /// <param name="amounts">New raw quantities.</param>
    public void Customize(double amount, IReadOnlyList<double> amounts)
    {
        Portion = null;
        Portion = DiaryPortions.Customize(_source, amount, Unit, amounts);
    }

    public string Name { get; }
    public string Kind { get; }
    public string Measurement { get; }
    public string Unit { get; private set; }
    public double InitialAmount { get; }
    public Nutrients Basis { get; }
    public JsonObject? Portion { get; private set; }
    public bool ManualTotals => _reload == null && Kind == "Food";
    public bool CanConvert => _reload != null && Kind != "Serving" && Measurement != "pc";

    /// <summary>Retains the library snapshot independently of subsequent card edits.</summary>
    /// <param name="source">A new single-source diary template.</param>
    /// <param name="reload">Reads the same record from its account-bound library.</param>
    /// <exception cref="DataStoreException">The template has no library item.</exception>
    public MealItemViewModel(JsonObject source, Func<CancellationToken, Task<(object? Source, bool Cached)>> reload)
    {
        var item = DiaryPortions.RegistrationIngredient(source);
        _source = source;
        _reload = reload;
        Name = item["name"]!.ToString();
        Measurement = Unit = item["unit"]!.ToString();
        Kind = item["entryMode"]?.ToString() switch
        {
            "recipe" => "Recipe",
            "serving" => "Serving",
            _ => Unit == "ml" ? "Drink" : "Food"
        };
        _recipeSize = DiaryPortions.Number(item["recipeFinishedWeight"]);
        InitialAmount = DiaryPortions.Number(item["servingQuantity"] ?? item["grams"])!.Value;
        Basis = DiaryPortions.ReadNutrients(item);
        Portion = source;
    }

    /// <summary>Creates a meal-only item with no library identity or verification request.</summary>
    /// <param name="date">The captured diary date.</param>
    /// <param name="name">The ingredient name.</param>
    /// <param name="amount">The consumed quantity.</param>
    /// <param name="unit">The selected unit.</param>
    /// <param name="values">Food totals or drink measurements per 100 ml.</param>
    /// <param name="drink">Whether the input represents a drink.</param>
    /// <exception cref="DataStoreException">The entered portion is invalid.</exception>
    public MealItemViewModel(DateOnly date, string name, double amount, string unit, Nutrients values, bool drink)
    {
        _source = DiaryPortions.ManualPortion(date, name, amount, unit, values, drink);
        Name = name.Trim();
        Kind = drink ? "Drink" : "Food";
        Measurement = Unit = unit;
        InitialAmount = amount;
        Basis = NutrientValue.ResolveInput(values);
        Portion = _source;
    }

    /// <summary>Switches between the original measurement and equivalent pieces.</summary>
    /// <param name="amount">Current quantity in the previous unit.</param>
    /// <returns>The equivalent quantity, retaining the current food size as one piece.</returns>
    /// <exception cref="DataStoreException">The quantity or conversion is unavailable.</exception>
    public double SwitchUnit(double amount)
    {
        var toPieces = Unit != "pc";
        var size = _recipeSize ?? (toPieces ? amount : _pieceSize);
        if (!CanConvert || size == null ||
            NutritionPortions.ConvertRecipeAmount(amount, size.Value, toPieces) is not double converted)
        {
            throw new DataStoreException("Enter a valid quantity before changing units.");
        }

        Unit = toPieces ? "pc" : Measurement;
        _pieceSize = toPieces && _recipeSize == null ? size : null;
        return converted;
    }

    /// <summary>Excludes stale values while a numeric field cannot be parsed.</summary>
    public void Invalidate()
    {
        Portion = null;
    }

    /// <summary>Recalculates the portion from its original basis, invalidating stale totals on failure.</summary>
    /// <param name="amount">Current quantity or whole serving count.</param>
    /// <param name="nutrition">Edited source measurements, if changed.</param>
    /// <exception cref="DataStoreException">The portion or nutrition is invalid.</exception>
    public void Update(double amount, Nutrients? nutrition)
    {
        Portion = null;
        var basis = nutrition == null ? _source : DiaryPortions.WithNutrition(_source, nutrition);
        Portion = DiaryPortions.Edit(basis, Name, "", amount, Unit, null, true, _pieceSize);
    }

    /// <summary>Rejects changed or missing sources while leaving user overrides intact.</summary>
    /// <param name="date">The captured diary date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>Whether verification relied on cached data.</returns>
    /// <exception cref="DataStoreException">The original record is unavailable or changed.</exception>
    /// <exception cref="OperationCanceledException">The editor cancelled the source read.</exception>
    public async Task<bool> VerifyAsync(DateOnly date, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_reload == null)
        {
            return false;
        }

        var (source, cached) = await _reload(token);
        token.ThrowIfCancellationRequested();
        if (source == null)
        {
            throw new DataStoreException($"{Name} is no longer available. Remove it before saving.");
        }

        var latest = DiaryPortions.Create(date, false, source);
        latest["id"] = _source["id"]!.DeepClone();
        if (!JsonNode.DeepEquals(latest, _source))
        {
            throw new DataStoreException($"{Name} changed. Remove it and search again to review the latest values.");
        }

        return cached;
    }
}
