using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class CalculatorViewModel
{
    private readonly SupabaseNutritionStore _store;
    private readonly DateOnly _date;
    public NutritionSettings Confirmed { get; private set; }
    public NutritionProfile? Unconfirmed { get; private set; }

    /// <summary>
    /// Captures the date and settings version from when the calculator opened.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="date">The selected target date.</param>
    /// <param name="settings">The observed settings and version.</param>
    public CalculatorViewModel(SupabaseNutritionStore store, DateOnly date, NutritionSettings settings)
    {
        _store = store;
        _date = date;
        Confirmed = settings;
    }

    /// <summary>
    /// Reads the latest settings without rebasing any pending edit.
    /// </summary>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The current settings for the selected date.</returns>
    public Task<NutritionSettings> ReadAsync(CancellationToken token)
    {
        return _store.ReadSettingsAsync(_date, token);
    }

    /// <summary>
    /// Submits the calculator profile using the captured version.
    /// </summary>
    /// <param name="profile">The intended profile.</param>
    /// <returns>The server-confirmed dated target.</returns>
    public Task<NutritionSettings> SaveAsync(NutritionProfile profile)
    {
        Unconfirmed = profile;
        return _store.SaveSettingsAsync(_date, profile, Confirmed.Version);
    }

    /// <summary>
    /// Applies a confirmed save or a settings version the user reviewed.
    /// </summary>
    /// <param name="settings">The confirmed or reviewed settings.</param>
    public void Apply(NutritionSettings settings)
    {
        Confirmed = settings;
        Unconfirmed = null;
    }
}
