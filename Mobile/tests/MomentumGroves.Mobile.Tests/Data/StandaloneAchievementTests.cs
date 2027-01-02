using System.Text.Json;
using System.Threading.Channels;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

[TestFixture]
public class StandaloneAchievementTests
{
    /// <summary>Local acknowledgements survive reopening and permit genuine gains after a deletion.</summary>
    /// <returns>Completion of the isolated file-backed changes.</returns>
    [Test]
    public async Task ReopeningAndCorrectingAnActualWeightReconcilesLocalPoints()
    {
        using var files = new TemporaryAppFiles();
        var foods = new LocalFoodStore(files.AppDataDirectory);
        var weights = new WeightStore(null, files);
        var today = new DateOnly(2026, 1, 1);
        var empty = await weights.ApplyAsync("read", "", "", null);
        var saved = await weights.ApplyAsync("weighed", empty.Version, "2026-01-01", 75.5);
        var store = new LocalAchievementStore(foods, weights, files);
        var first = await store.RefreshAsync(today, default);
        Assert.That(first.Summary.Points, Is.EqualTo(35));
        Assert.That(first.NewlyEarned, Has.Count.EqualTo(2));
        var reopened = new LocalAchievementStore(foods, weights, files);
        Assert.That((await reopened.RefreshAsync(today, default)).NewlyEarned, Is.Empty);
        var removed = await weights.ApplyAsync("delete", saved.Version, "2026-01-01", null);
        var corrected = await reopened.RefreshAsync(today, default);
        Assert.That(corrected.Summary.Points, Is.Zero);
        Assert.That(corrected.NewlyEarned, Is.Empty);
        await weights.ApplyAsync("weighed", removed.Version, "2026-01-01", 75.5);
        Assert.That((await reopened.RefreshAsync(today, default)).NewlyEarned, Has.Count.EqualTo(2));
    }

    /// <summary>Replaces a clean same-day legacy snapshot without replaying retained badges.</summary>
    /// <returns>Completion of the isolated upgrade and subsequent read.</returns>
    [Test]
    public async Task ReopeningOldCatalogueDropsRetiredProgress()
    {
        using var files = new TemporaryAppFiles();
        var foods = new LocalFoodStore(files.AppDataDirectory);
        var weights = new WeightStore(null, files);
        var today = new DateOnly(2026, 1, 1);
        var initial = await weights.ApplyAsync("read", "", "", null);
        await weights.ApplyAsync("weighed", initial.Version, "2026-01-01", 75.5);
        var store = new LocalAchievementStore(foods, weights, files);
        await store.RefreshAsync(today, default);
        var path = Path.Combine(files.AppDataDirectory, "achievement-progress.json");
        var snapshot = JsonSerializer.Deserialize<LocalAchievementSnapshot>(await File.ReadAllTextAsync(path))!;
        snapshot.Progress.Values["a029"] = 100;
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot with { Version = 2 }));

        var reopened = new LocalAchievementStore(foods, weights, files);
        var upgraded = await reopened.RefreshAsync(today, default);
        Assert.That(upgraded.Summary.Points, Is.EqualTo(35));
        Assert.That(upgraded.NewlyEarned, Is.Empty);
        var saved = JsonSerializer.Deserialize<LocalAchievementSnapshot>(await File.ReadAllTextAsync(path))!;
        Assert.That(saved.Version, Is.EqualTo(3));
        Assert.That(saved.Progress.Values.ContainsKey("a029"), Is.False);
        Assert.That((await reopened.RefreshAsync(today, default)).NewlyEarned, Is.Empty);
    }

    /// <summary>Confirms standalone commits update MP and announce genuine gains with no page or manual refresh.</summary>
    /// <returns>Completion of the foreground monitor and isolated file operations.</returns>
    [Test]
    public async Task StandaloneCommitsAutomaticallyEarnRevokeAndRegainBadges()
    {
        using var files = new TemporaryAppFiles();
        var foods = new LocalFoodStore(files.AppDataDirectory);
        var weights = new WeightStore(null, files);
        var store = new LocalAchievementStore(foods, weights, files);
        var monitor = new AchievementMonitor(store, new DataProvider(false));
        store.SourceChanged += monitor.RequestRefresh;
        var summaries = Channel.CreateUnbounded<AchievementSummary>();
        var messages = Channel.CreateUnbounded<string>();
        monitor.Refreshed += summary => summaries.Writer.TryWrite(summary);
        monitor.Congratulations += message => messages.Writer.TryWrite(message);
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var running = monitor.RunAsync(lifetime.Token);
        try
        {
            await VerifyAutomaticWeightsAsync(weights, summaries.Reader, messages.Reader, lifetime.Token);
            await foods.LibraryAsync(library =>
                library.Recipes.Add(new(library.NextId++, "Test recipe", 100, 100, 100, 10, 10, 2, 1, [])));
            Assert.That((await summaries.Reader.ReadAsync(lifetime.Token)).Points, Is.EqualTo(45));
            Assert.That(await messages.Reader.ReadAsync(lifetime.Token), Does.Contain("Master Chef"));
            await foods.LibraryAsync(library => library.Recipes.Clear());
            Assert.That((await summaries.Reader.ReadAsync(lifetime.Token)).Points, Is.EqualTo(35));
            Assert.That(messages.Reader.TryRead(out _), Is.False);
        }
        finally
        {
            lifetime.Cancel();
            await running;
        }
    }

    /// <summary>Edits historical weight records while observing only the live application event streams.</summary>
    /// <param name="weights">Isolated standalone weight store.</param>
    /// <param name="summaries">Confirmed foreground balances.</param>
    /// <param name="messages">Positive notifications.</param>
    /// <param name="token">Bounded test lifetime.</param>
    /// <returns>Completion of the automatic progression cycle.</returns>
    private static async Task VerifyAutomaticWeightsAsync(WeightStore weights, ChannelReader<AchievementSummary> summaries,
        ChannelReader<string> messages, CancellationToken token)
    {
        Assert.That((await summaries.ReadAsync(token)).Points, Is.Zero);
        var initial = await weights.ApplyAsync("read", "", "", null);
        var saved = await weights.ApplyAsync("weighed", initial.Version, "2020-02-01", 75.5);
        Assert.That((await summaries.ReadAsync(token)).Points, Is.EqualTo(35));
        Assert.That(await messages.ReadAsync(token), Does.Contain("+35 MP"));
        var deleted = await weights.ApplyAsync("delete", saved.Version, "2020-02-01", null);
        Assert.That((await summaries.ReadAsync(token)).Points, Is.Zero);
        Assert.That(messages.TryRead(out _), Is.False);
        await weights.ApplyAsync("weighed", deleted.Version, "2020-02-01", 75.5);
        Assert.That((await summaries.ReadAsync(token)).Points, Is.EqualTo(35));
        Assert.That(await messages.ReadAsync(token), Does.Contain("+35 MP"));
    }
}
