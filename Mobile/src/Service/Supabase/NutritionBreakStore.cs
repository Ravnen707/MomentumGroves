using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Service.Supabase;

internal sealed partial class SupabaseNutritionStore
{
    /// <summary>Fetches or conditionally replaces the signed-in user's nutrition calendar.</summary>
    /// <param name="version">Previously confirmed version, empty for a read.</param>
    /// <param name="dates">Complete edited list, including an explicit empty list when all dates are removed.</param>
    /// <returns>Account-confirmed dates and their new version.</returns>
    /// <exception cref="DataStoreException">No active account or the account changed.</exception>
    public async Task<NutritionBreaks> BreaksAsync(string version, string[] dates)
    {
        var account = await _offline.AccountAsync() ?? throw new DataStoreException("Sign in to edit nutrition days off.");
        var request = new { expected_version = version, replacement = dates };
        var snapshot = await _session.CallNutritionAsync<NutritionBreaks>("mobile_nutrition_breaks", request, "ok", default, account);
        if (account != await _offline.AccountAsync())
        {
            throw new DataStoreException("Account changed. Reopen Settings.");
        }
        await WriteOptionalCacheAsync(account, CalendarCache, snapshot.Dates ?? MomentumGroves.Core.Nutrition.NutritionCalendar.Defaults.ToArray());
        if (version.Length > 0)
        {
            Interlocked.Increment(ref _syncRevision);
        }
        return snapshot;
    }
}
