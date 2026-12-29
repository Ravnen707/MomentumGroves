using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Achievements;

[TestFixture]
public class AchievementMonitorTests
{
    /// <summary>Pending work from another account cannot update points or show congratulations.</summary>
    /// <returns>Completion of both the stale check and a fresh account check.</returns>
    [Test]
    public async Task AccountChangeSuppressesPendingProgressAndNotifications()
    {
        var provider = new DataProvider(true);
        var store = new ScriptedAchievementStore();
        var pending = new TaskCompletionSource<AchievementUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Add(() => pending.Task);
        store.Add(() => Task.FromResult(AchievementEngine.Changes(null, new AchievementProgress(new()))));
        var monitor = new AchievementMonitor(store, provider);
        var summaries = new List<int>();
        var messages = new List<string>();
        monitor.Refreshed += summary => summaries.Add(summary.Points);
        monitor.Congratulations += messages.Add;
        var first = monitor.RefreshAsync(CancellationToken.None);
        provider.AccountRevision++;
        pending.SetResult(AchievementEngine.Changes(null, new AchievementProgress(new() { ["a013"] = 1 })));
        Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.That(summaries, Is.Empty);
        await monitor.RefreshAsync(CancellationToken.None);
        Assert.That(summaries, Is.EqualTo(new[] { 0 }));
        Assert.That(messages, Is.Empty);
    }

    /// <summary>Bursts of replayed writes schedule one follow-up check after an interrupted request.</summary>
    /// <param name="rpc">Source-changing operation confirmed by the session.</param>
    /// <returns>Completion of recovery and clean foreground shutdown.</returns>
    [TestCase("mobile_save_food")]
    [TestCase("mobile_delete_food")]
    [TestCase("mobile_manage_library")]
    [TestCase("mobile_create_serving")]
    [TestCase("mobile_save_food_diary_entry")]
    [TestCase("mobile_delete_food_diary_entry")]
    [TestCase("mobile_move_food_diary_entry")]
    [TestCase("mobile_save_nutrition_day_flags")]
    [TestCase("mobile_save_nutrition_settings")]
    [TestCase("mobile_nutrition_breaks")]
    [TestCase("mobile_save_training_completion")]
    public async Task SourceWritesRecoverAfterAnAutomaticReadFailure(string rpc)
    {
        var store = new ScriptedAchievementStore();
        var monitor = new AchievementMonitor(store, new DataProvider(true));
        var notification = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Congratulations += message => notification.TrySetResult(message);
        store.Add(() =>
        {
            monitor.OnRpcCompleted(rpc);
            monitor.OnRpcCompleted(rpc);
            return Task.FromException<AchievementUpdate>(new IOException("Synthetic interruption"));
        });
        store.Add(() => Task.FromResult(AchievementEngine.Changes(null, new AchievementProgress(new() { ["a001"] = 1 }))));
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var running = monitor.RunAsync(lifetime.Token);
        try
        {
            var text = await notification.Task.WaitAsync(lifetime.Token);
            Assert.That(text, Does.Contain("First Rep").And.Contain("+10 MP"));
            Assert.That(store.Reads, Is.EqualTo(2));
        }
        finally
        {
            lifetime.Cancel();
            await running;
        }
    }
}
