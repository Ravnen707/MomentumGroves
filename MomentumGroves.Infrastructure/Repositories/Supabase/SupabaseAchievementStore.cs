using System.Text.Json;
using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Infrastructure.Serialization;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Infrastructure.Repositories.Supabase;

public class SupabaseAchievementStore : IAchievementStore
{
    private readonly SupabaseSessionService _session;
    private const int MaxAttempts = 3;

    /// <summary>Uses the project's authenticated session for the entire reconciliation.</summary>
    /// <param name="session">The active project session.</param>
    public SupabaseAchievementStore(SupabaseSessionService session)
    {
        _session = session;
    }

    /// <summary>Retries stale calculations against fresh sources and announces only the winning publication.</summary>
    /// <param name="today">Inclusive local calculation date.</param>
    /// <param name="token">Cancels obsolete work.</param>
    /// <returns>The committed snapshot for the original account.</returns>
    /// <exception cref="DataStoreException">The session changed or concurrent edits prevented publication.</exception>
    public async Task<AchievementUpdate> RefreshAsync(DateOnly today, CancellationToken token)
    {
        var account = await _session.RequireAccountIdAsync(token).ConfigureAwait(false);
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var update = await TryRefreshAsync(account, today, token).ConfigureAwait(false);
            if (update == null)
            {
                continue;
            }

            if (await _session.RequireAccountIdAsync(token).ConfigureAwait(false) != account)
            {
                throw new DataStoreException("The selected account changed. Reopen Achievements.");
            }

            return update;
        }

        throw new DataStoreException("Your records changed during calculation. Refresh achievements again.");
    }

    /// <summary>Reads a cached summary or calculates and conditionally replaces a dirty snapshot.</summary>
    /// <param name="account">Original user identity.</param>
    /// <param name="today">Inclusive local cutoff.</param>
    /// <param name="token">Cancellation for both network operations.</param>
    /// <returns>The current view or null when the revision was superseded.</returns>
    private async Task<AchievementUpdate?> TryRefreshAsync(string account, DateOnly today, CancellationToken token)
    {
        var date = CalendarDate.ToKey(today);
        var request = new { day_key = date, rules = AchievementCatalog.Version };
        var json = await _session.RpcJsonAsync("mobile_achievement_snapshot", request, token, account).ConfigureAwait(false);
        using var snapshot = JsonDocument.Parse(json);
        var root = snapshot.RootElement;
        var previous = root.GetProperty("previous").Deserialize<AchievementProgress>(SupabaseJson.Options);
        var source = root.GetProperty("source");
        if (source.ValueKind == JsonValueKind.Null)
        {
            if (previous?.Values == null)
            {
                throw new DataStoreException("The achievement snapshot is incomplete.");
            }

            return new AchievementUpdate(AchievementEngine.Evaluate(previous), []);
        }

        var priorVersion = root.TryGetProperty("previousVersion", out var version)
            ? version.GetInt32() : AchievementCatalog.Version;
        var current = AchievementEngine.Calculate(AchievementSourceMapper.Read(source), today);
        var revision = root.GetProperty("revision").GetInt64();
        var published = await PublishAsync(account, date, revision, current, token).ConfigureAwait(false);
        return published ? AchievementEngine.Changes(previous, current, priorVersion) : null;
    }

    /// <summary>Compares the source revision and publishes the numeric replacement atomically.</summary>
    /// <param name="account">Original account identifier.</param>
    /// <param name="date">Local assessment date key.</param>
    /// <param name="revision">Revision read before evaluation.</param>
    /// <param name="current">Rebuilt observations.</param>
    /// <param name="token">Cancels obsolete work.</param>
    /// <returns>Whether this request won publication.</returns>
    private async Task<bool> PublishAsync(string account, string date, long revision, AchievementProgress current,
        CancellationToken token)
    {
        var publication = new
        {
            day_key = date, rules = AchievementCatalog.Version, expected_revision = revision,
            measurements = current.Values, journey_limit = current.JourneyLimit ?? 0
        };
        var result = await _session.RpcJsonAsync("mobile_publish_achievements", publication, token, account)
            .ConfigureAwait(false);
        return JsonSerializer.Deserialize<bool>(result);
    }
}
