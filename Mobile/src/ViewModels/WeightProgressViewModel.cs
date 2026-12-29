using System.Globalization;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.ViewModels;

public class WeightProgressViewModel
{
    private readonly WeightStore _store;
    private readonly DataProvider _provider;
    private readonly int _revision;
    private WeightSnapshot _state = new();

    public bool Current => _revision == _provider.AccountRevision;
    public bool Cloud => _provider.IsCloud;
    public bool Loaded { get; private set; }
    public bool Enabled => _state.Goals.Mode == "milestone";
    public bool ShowBmi => _state.Profile?.IncludeBmi == true;
    public double? Bmi { get; private set; }
    public List<WeightMeasurement> Points { get; } = [];
    public WeightMeasurement? Latest => Points.LastOrDefault();
    public (double Next, double Lowest, double Final, double Target) Goals { get; private set; }
    public (string Status, DateOnly? Date, double? WeeklyRate) Forecast { get; private set; }
    public DateOnly[] Days { get; private set; } = [];

    /// <summary>Scopes the editor to one provider session.</summary>
    /// <param name="store">Weight persistence for this provider.</param>
    /// <param name="provider">Active account generation.</param>
    public WeightProgressViewModel(WeightStore store, DataProvider provider)
    {
        _store = store;
        _provider = provider;
        _revision = provider.AccountRevision;
    }

    /// <summary>Looks up a date without manufacturing a skipped registration.</summary>
    /// <param name="day">Local calendar day.</param>
    /// <returns>Stored registration or null.</returns>
    public WeightEntry? EntryFor(DateOnly day)
    {
        return _state.History.GetValueOrDefault(CalendarDate.ToKey(day));
    }

    /// <summary>Replaces all derived state only after confirmation by the original provider.</summary>
    /// <param name="operation">Requested registration or goal action.</param>
    /// <param name="day">Selected calendar day.</param>
    /// <param name="kg">Entered measurement or target.</param>
    /// <returns>Completion of the read or conditional write.</returns>
    /// <exception cref="DataStoreException">Invalid weight or obsolete session.</exception>
    public async Task ApplyAsync(string operation, DateOnly day, double? kg)
    {
        if (!Current || (!Loaded && operation != "read"))
        {
            throw new DataStoreException("Reopen Weight Progress for the current account.");
        }

        if (operation is "weighed" or "milestone" && !WeightProgress.Valid(kg ?? double.NaN))
        {
            throw new DataStoreException("Enter a weight between 20 and 500 kg.");
        }

        var snapshot = await _store.ApplyAsync(operation, _state.Version, CalendarDate.ToKey(day), kg);
        if (!Current)
        {
            return;
        }

        _state = snapshot;
        Recalculate();
        Loaded = true;
    }

    /// <summary>Computes the estimate before applying any chart date range.</summary>
    private void Recalculate()
    {
        Points.Clear();
        var days = new List<DateOnly>();
        foreach (var key in _state.History.Keys.Order(StringComparer.Ordinal))
        {
            if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out var day))
            {
                continue;
            }

            days.Add(day);
            if (_state.History[key] is not { Status: "weighed", Weight: { } kg } || !WeightProgress.Valid(kg))
            {
                continue;
            }

            var previous = Latest;
            var elapsed = day.DayNumber - (previous?.Date.DayNumber ?? day.DayNumber);
            Points.Add(new(day, kg, WeightProgress.Trend(previous?.Trend ?? double.NaN, kg, elapsed)));
        }

        days.Reverse();
        Days = days.ToArray();
        var profile = _state.Profile;
        Goals = WeightProgress.Goals(Latest?.Kg ?? double.NaN, profile?.TargetWeight ?? double.NaN, Enabled,
            _state.Goals.Milestones ?? []);
        Forecast = WeightProgress.Forecast(Points.Select(point => (point.Date, point.Trend)), Goals.Target);
        var source = Latest?.Kg ?? profile?.Weight ?? double.NaN;
        Bmi = profile is { IncludeBmi: true, Height: >= 100 and <= 250 } && WeightProgress.Valid(source)
            ? NutritionCalculator.BodyMassIndex(source, profile.Height)
            : null;
    }
}
