using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class NutritionDayViewModel
{
    private readonly SupabaseNutritionStore _store;
    public DateOnly SelectedDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public System.Collections.ObjectModel.ObservableCollection<DiaryEntry> Entries { get; } = [];
    public DiaryDay? Day { get; private set; }
    public NutritionSettings? Settings { get; private set; }

    /// <summary>
    /// Holds the confirmed diary and effective targets for the selected date.
    /// </summary>
    /// <param name="store">The authenticated nutrition store.</param>
    public NutritionDayViewModel(SupabaseNutritionStore store)
    {
        _store = store;
    }

    /// <summary>
    /// Reads the date's diary and target without changing the displayed state.
    /// </summary>
    /// <param name="date">The selected local date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>Both confirmed responses for the same date.</returns>
    public async Task<(DiaryDay Day, NutritionSettings Settings)> ReadAsync(DateOnly date, CancellationToken token)
    {
        var day = await _store.ReadDayAsync(date, token).ConfigureAwait(false);
        var settings = await _store.ReadSettingsAsync(date, token).ConfigureAwait(false);
        return (day, settings);
    }

    /// <summary>
    /// Deletes the selected diary entry using its captured version.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="entry">The confirmed entry to delete.</param>
    /// <returns>The server confirmation task.</returns>
    public Task DeleteAsync(DateOnly date, DiaryEntry entry)
    {
        return _store.DeleteEntryAsync(date, entry);
    }

    /// <summary>
    /// Applies a confirmed date snapshot together with its applicable targets.
    /// </summary>
    /// <param name="day">The diary response.</param>
    /// <param name="settings">The effective settings response.</param>
    public void Apply(DiaryDay day, NutritionSettings settings)
    {
        Day = day;
        Settings = settings;
    }

    /// <summary>
    /// Replaces the selected day's settings after a server-confirmed calculator save.
    /// </summary>
    /// <param name="settings">The saved settings.</param>
    public void ApplySettings(NutritionSettings settings)
    {
        Settings = settings;
    }

    /// <summary>
    /// Builds the selected day's progress using its stored target and fibre tracking flags.
    /// </summary>
    /// <returns>The five daily metrics and whether fibre is complete.</returns>
    public (IReadOnlyList<NutrientBand> Bands, bool CompleteFiber) Overview()
    {
        if (Day is not { } day)
        {
            return ([], false);
        }

        var (totals, complete) = DiaryPortions.Summarize(day);
        var excluded = NutritionCalendar.Excluded(day.Date, day.BreakDates);
        return (NutritionCalculator.Bands(excluded ? null : Settings?.Target, totals, excluded || day.SickDay, day.FiberActive && complete),
            complete);
    }
}
