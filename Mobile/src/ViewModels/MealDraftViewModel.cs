using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;

namespace MomentumGroves.Mobile.ViewModels;

/// <summary>Coordinates the ordered portions of one unsaved diary registration.</summary>
public class MealDraftViewModel
{
    private readonly List<MealItemViewModel> _items = [];
    public int Count => _items.Count;

    private bool _leaving;

    /// <summary>Confirms a pending registration and discards its portions only after navigation succeeds.</summary>
    /// <param name="finished">Whether the meal was saved or queued.</param>
    /// <param name="confirm">Asks whether to leave the unfinished registration.</param>
    /// <param name="navigate">Attempts the requested back or section navigation.</param>
    /// <returns>Whether the editor was removed from its stack.</returns>
    public async Task<bool> LeaveAsync(bool finished, Func<Task<bool>> confirm, Func<Task<bool>> navigate)
    {
        if (_leaving)
        {
            return false;
        }

        _leaving = true;
        try
        {
            if (!finished && Count > 0 && !await confirm())
            {
                return false;
            }

            if (!await navigate())
            {
                return false;
            }

            _items.Clear();
            return true;
        }
        finally
        {
            _leaving = false;
        }
    }

    /// <summary>Adds an independent card, including repeated selections of the same record.</summary>
    /// <param name="item">The selected library portion.</param>
    public void Add(MealItemViewModel item)
    {
        _items.Add(item);
    }

    /// <summary>Excludes the chosen card from totals, source checks and submission.</summary>
    /// <param name="item">The specific card to discard.</param>
    public void Remove(MealItemViewModel item)
    {
        _items.Remove(item);
    }

    /// <summary>Calculates live totals without serializing recipe snapshots on each keystroke.</summary>
    /// <returns>Unrounded totals, or null while any card is invalid.</returns>
    public Nutrients? Totals()
    {
        if (_items.Count == 0)
        {
            return new Nutrients(0, 0, 0, 0, 0);
        }

        if (_items.Any(item => item.Portion == null))
        {
            return null;
        }

        return NutrientValue.Summarize(_items.Select(item => DiaryPortions.ReadNutrients(item.Portion!))).Totals;
    }

    /// <summary>Builds a single registration using the original diary identity.</summary>
    /// <param name="template">The page's original template.</param>
    /// <param name="name">The requested meal name.</param>
    /// <param name="notes">Optional notes.</param>
    /// <returns>A deep snapshot suitable for reconciliation and retry.</returns>
    /// <exception cref="DataStoreException">The draft or a portion is invalid.</exception>
    public JsonObject Build(JsonObject template, string name, string notes)
    {
        return DiaryPortions.Combine(template, name, notes, _items.Select(item => item.Portion ??
            throw new DataStoreException($"Check the quantity and nutrition for {item.Name}.")));
    }

    /// <summary>Rechecks all remaining selections in order through the shared session gate.</summary>
    /// <param name="date">The captured diary date.</param>
    /// <param name="token">Cancels verification when leaving the editor.</param>
    /// <returns>Whether any portion requires cached-source confirmation.</returns>
    /// <exception cref="DataStoreException">A selected source is missing, invalid or changed.</exception>
    /// <exception cref="OperationCanceledException">The editor cancelled the verification.</exception>
    public async Task<bool> VerifyAsync(DateOnly date, CancellationToken token)
    {
        var cached = false;
        foreach (var item in _items)
        {
            cached |= await item.VerifyAsync(date, token);
        }

        return cached;
    }
}
