using System.Diagnostics;
using System.Threading.Channels;
using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.Configuration;

namespace MomentumGroves.Mobile.Service;

public class AchievementMonitor
{
    private static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(250);
    private readonly IAchievementStore _store;
    private readonly DataProvider _provider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Channel<bool> _requests = Channel.CreateBounded<bool>(1);

    public event Action<AchievementSummary>? Refreshed;
    public event Action<string>? Congratulations;

    /// <summary>Shares a single reconciliation path between foreground monitoring and explicit page reads.</summary>
    /// <param name="store">Account-bound cloud or standalone numeric snapshots.</param>
    /// <param name="provider">Current session generation.</param>
    public AchievementMonitor(IAchievementStore store, DataProvider provider)
    {
        _store = store;
        _provider = provider;
        provider.AccountChanged += RequestRefresh;
    }

    /// <summary>Coalesces pending invalidations without blocking the source transaction or its session lock.</summary>
    public void RequestRefresh()
    {
        _requests.Writer.TryWrite(true);
    }

    /// <summary>Checks the database revision after a potential source mutation, including offline replay.</summary>
    /// <param name="name">Completed RPC name, without parameters or response data.</param>
    public void OnRpcCompleted(string name)
    {
        if (name is "mobile_save_food" or "mobile_delete_food" or "mobile_create_serving" or "mobile_manage_library"
            or "mobile_save_food_diary_entry" or "mobile_delete_food_diary_entry" or "mobile_move_food_diary_entry"
            or "mobile_save_nutrition_day_flags" or "mobile_save_nutrition_settings" or "mobile_nutrition_breaks"
            or "mobile_save_training_completion")
        {
            RequestRefresh();
        }
    }

    /// <summary>Consumes foreground invalidations, retaining a pending change that arrives during evaluation.</summary>
    /// <param name="token">Cancelled when the application leaves the foreground.</param>
    /// <returns>Completion when monitoring stops.</returns>
    public async Task RunAsync(CancellationToken token)
    {
        RequestRefresh();
        try
        {
            while (await _requests.Reader.WaitToReadAsync(token))
            {
                // Let a short burst of synchronized writes settle before requesting a historical snapshot.
                await Task.Delay(BatchDelay, token);
                if (_requests.Reader.TryRead(out _))
                {
                    await CheckAsync(token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The next foreground visit checks the persisted revision again.
        }
    }

    /// <summary>Leaves a failed check retryable without interrupting unrelated work or announcing a loss.</summary>
    /// <param name="token">Foreground lifetime.</param>
    /// <returns>Completion of one automatic attempt.</returns>
    private async Task CheckAsync(CancellationToken token)
    {
        try
        {
            await RefreshAsync(token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
        {
            Trace.TraceWarning("Automatic achievement check failed ({0}).", exception.GetType().Name);
        }
    }

    /// <summary>Serializes publication, suppressing obsolete account results and reporting gains only.</summary>
    /// <param name="token">Page or foreground lifetime.</param>
    /// <returns>Current committed progress for the requesting account.</returns>
    public async Task<AchievementSummary> RefreshAsync(CancellationToken token)
    {
        var revision = _provider.AccountRevision;
        await _gate.WaitAsync(token);
        try
        {
            EnsureAccount(revision);
            var update = await _store.RefreshAsync(DateOnly.FromDateTime(DateTime.Today), token);
            token.ThrowIfCancellationRequested();
            EnsureAccount(revision);
            Refreshed?.Invoke(update.Summary);
            if (update.NewlyEarned.Count > 0)
            {
                Congratulations?.Invoke(Message(update));
            }

            return update.Summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Prevents an outgoing account's progress from reaching another user's screen.</summary>
    /// <param name="revision">Session generation at the time of the request.</param>
    /// <exception cref="InvalidOperationException">The active session changed.</exception>
    private void EnsureAccount(int revision)
    {
        if (_provider.AccountRevision != revision)
        {
            throw new InvalidOperationException("The selected account changed. Refresh achievements again.");
        }
    }

    /// <summary>Summarizes a winning publication in one short, positive message.</summary>
    /// <param name="update">Newly earned badges from this publication.</param>
    /// <returns>A message suitable for an Android notification.</returns>
    private static string Message(AchievementUpdate update)
    {
        var points = update.NewlyEarned.Sum(badge => badge.Points);
        var earned = update.NewlyEarned.Count == 1
            ? update.Summary.Series.Single(item => item.Earned.Contains(update.NewlyEarned[0])).Definition.Title
            : $"{update.NewlyEarned.Count} badges";
        return $"Congratulations! {earned} · +{points:N0} MP";
    }
}
