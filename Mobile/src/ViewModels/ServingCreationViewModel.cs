using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.ViewModels;

/// <summary>Holds the selected source and one request identity for the life of a serving draft.</summary>
public class ServingCreationViewModel
{
    private readonly IFoodStore _foods;
    private readonly DataProvider _provider;
    private readonly int _revision;
    private readonly Guid _request = Guid.NewGuid();
    private string? _account;
    public bool Saved { get; private set; }
    public bool Current => _revision == _provider.AccountRevision;
    public FoodDto? Selected { get; set; }
    public List<FoodDto> Sources { get; private set; } = [];

    /// <summary>Captures the active provider and account revision for a new serving.</summary>
    /// <param name="foods">The active provider's authorized food library.</param>
    /// <param name="provider">The active account state.</param>
    public ServingCreationViewModel(IFoodStore foods, DataProvider provider)
    {
        _foods = foods;
        _provider = provider;
        _revision = provider.AccountRevision;
    }

    public string? ScanUnit { get; set; }

    /// <summary>Loads foods in the requested unit and restores selection by provider identity only.</summary>
    /// <param name="token">Cancels the load when the page leaves the active section.</param>
    /// <returns>The selection refresh task.</returns>
    /// <exception cref="DataStoreException">The account changed during selection.</exception>
    public async Task LoadAsync(CancellationToken token)
    {
        if (_foods is SupabaseFoodStore cloud)
        {
            var account = await cloud.ServingAccountAsync(token);
            _account ??= account;
            if (_account != account)
            {
                throw new DataStoreException("Reopen the serving form for the active account.");
            }
        }

        var rows = await _foods.GetFoodsAsync(token);
        token.ThrowIfCancellationRequested();
        if (!Current)
        {
            throw new DataStoreException("Reopen the serving form for the active account.");
        }

        Sources = rows.Where(food => food.Unit is ("g" or "ml") && (ScanUnit == null || ScanUnit == food.Unit))
            .OrderBy(food => food.Name).ToList();
        var previous = Selected;
        Selected = previous == null
            ? null
            : Sources.FirstOrDefault(food => food.Unit == previous.Unit &&
                                             (_provider.IsCloud
                                                 ? food.CloudId != null && food.CloudId == previous.CloudId
                                                 : food.Id == previous.Id));
    }

    /// <summary>Computes a preview from the current source without storing a nutritional snapshot.</summary>
    /// <param name="weight">Serving quantity in the source unit.</param>
    /// <returns>The unrounded nutrition for the requested serving.</returns>
    /// <exception cref="ArgumentException">The source measurements or requested quantity are invalid.</exception>
    /// <exception cref="DataStoreException">The selected source is unavailable.</exception>
    public Nutrients Preview(double weight)
    {
        if (Selected is not { Unit: "g" or "ml" } food)
        {
            throw new DataStoreException("Choose a food measured in g or ml.");
        }

        return ServingRules.Calculate(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), 100, weight);
    }

    /// <summary>Validates and saves the definition once to the active provider.</summary>
    /// <param name="name">The entered name.</param>
    /// <param name="weight">The quantity reviewed in the source unit.</param>
    /// <returns>The explicit save task.</returns>
    /// <exception cref="ArgumentException">The serving definition is invalid.</exception>
    /// <exception cref="DataStoreException">The active provider cannot confirm the source or write.</exception>
    public async Task SaveAsync(string name, double weight)
    {
        if (Saved)
        {
            return;
        }

        if (!Current || Selected is not { Unit: "g" or "ml" } food || !Sources.Contains(food))
        {
            throw new DataStoreException("Select an available food measured in g or ml.");
        }

        ServingRules.Validate(name, weight, true);
        Preview(weight);
        var request = new ServingRequest(_request, name.Trim(), weight);
        switch (_foods)
        {
            case LocalFoodStore local when !_provider.IsCloud:
                await local.SaveServingAsync(food, request);
                break;
            case SupabaseFoodStore cloud when _provider.IsCloud && _account != null:
                await cloud.CreateServingAsync(food, request, _account);
                break;
            default:
                throw new DataStoreException("Reopen the serving form for the active account.");
        }

        Saved = true;
    }
}
