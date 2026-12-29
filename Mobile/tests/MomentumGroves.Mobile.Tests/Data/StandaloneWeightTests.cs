using System.Text.Json;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Tests.Infrastructure;
using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.Data;

public class StandaloneWeightTests
{
    private static readonly DateOnly Day = new(2028, 2, 29);

    /// <summary>Checks that measured history projects an enabled milestone and deletion removes the estimate.</summary>
    /// <returns>Completion of the isolated history edits.</returns>
    [Test]
    public async Task ForecastTracksChangesToMeasuredHistory()
    {
        using var files = new TemporaryAppFiles();
        var model = new WeightProgressViewModel(new WeightStore(null, files), new DataProvider(false));
        await model.ApplyAsync("read", Day, null);
        await model.ApplyAsync("milestone", Day, 75);
        await model.ApplyAsync("enable", Day, null);
        for (var index = 0; index < 6; index++)
        {
            await model.ApplyAsync("weighed", Day.AddDays(index * 3), 90 - index);
        }

        Assert.That(model.Forecast.Status, Is.EqualTo("estimated"));
        Assert.That(model.Forecast.Date, Is.GreaterThan(Day.AddDays(15)));
        Assert.That(model.Forecast.WeeklyRate, Is.LessThan(0));
        await model.ApplyAsync("delete", Day, null);
        Assert.That(model.Forecast.Date, Is.Null);
    }

    /// <summary>Checks ordering, skipped dates, revisions, goal settings and deletion across independent editors.</summary>
    /// <returns>The completed sequence of local reads and writes.</returns>
    [Test]
    public async Task StaleEditorCannotOverwriteHistoryOrMilestones()
    {
        using var files = new TemporaryAppFiles();
        var provider = new DataProvider(false);
        var store = new WeightStore(null, files);
        var editor = new WeightProgressViewModel(store, provider);
        var other = new WeightProgressViewModel(new WeightStore(null, files), provider);
        Assert.ThrowsAsync<DataStoreException>(() => editor.ApplyAsync("weighed", Day, 80));
        await editor.ApplyAsync("read", Day, null);
        await other.ApplyAsync("read", Day, null);
        await editor.ApplyAsync("weighed", Day, 80.125);
        await editor.ApplyAsync("skipped", Day.AddDays(-1), null);
        await editor.ApplyAsync("weighed", Day.AddDays(-2), 81);
        await editor.ApplyAsync("milestone", Day, 75);
        await editor.ApplyAsync("disable", Day, null);
        Assert.That(editor.Enabled, Is.False);
        await editor.ApplyAsync("enable", Day, null);
        Assert.ThrowsAsync<NutritionConflictException>(() => other.ApplyAsync("delete", Day, null));
        Assert.That(other.Days, Is.Empty);
        await other.ApplyAsync("read", Day, null);
        Assert.That(other.Days, Is.EqualTo(new[] { Day, Day.AddDays(-1), Day.AddDays(-2) }));
        Assert.That(other.EntryFor(Day.AddDays(-1)), Is.EqualTo(new WeightEntry("skipped")));
        Assert.That(other.Points.Select(point => point.Kg), Is.EqualTo(new[] { 81, 80.125 }));
        Assert.That(other.Enabled, Is.True);
        Assert.That((await store.ApplyAsync("read", "", "", null)).Goals.Milestones, Is.EqualTo(new[] { 75d }));
        Assert.ThrowsAsync<ArgumentException>(() => other.ApplyAsync("unknown", Day, null));
        await other.ApplyAsync("delete", Day, null);
        Assert.That(other.EntryFor(Day), Is.Null);
        Assert.That(other.Latest!.Kg, Is.EqualTo(81));
        provider.AccountRevision++;
        Assert.ThrowsAsync<DataStoreException>(() => other.ApplyAsync("delete", Day.AddDays(-2), null));
        Assert.That((await store.ApplyAsync("read", "", "", null)).History, Has.Count.EqualTo(2));
    }

    /// <summary>Checks that rejected values leave the last confirmed registration and file revision intact.</summary>
    /// <param name="operation">Weight form action.</param>
    /// <param name="kilograms">Missing or invalid weight.</param>
    /// <returns>The completed rejection and persistence check.</returns>
    [TestCase("weighed", null)]
    [TestCase("weighed", 19.999)]
    [TestCase("milestone", 500.001)]
    [TestCase("milestone", double.PositiveInfinity)]
    public async Task InvalidWeightDoesNotCommit(string operation, double? kilograms)
    {
        using var files = new TemporaryAppFiles();
        var store = new WeightStore(null, files);
        var model = new WeightProgressViewModel(store, new DataProvider(false));
        await model.ApplyAsync("read", Day, null);
        await model.ApplyAsync("weighed", Day, 20);
        var snapshot = await store.ApplyAsync("read", "", "", null);
        Assert.ThrowsAsync<DataStoreException>(() => model.ApplyAsync(operation, Day, kilograms));
        Assert.That(model.Latest!.Kg, Is.EqualTo(20));
        Assert.That((await store.ApplyAsync("read", "", "", null)).Version, Is.EqualTo(snapshot.Version));
    }

    /// <summary>Preserves corrupt data for recovery and recalculates BMI from valid dated measurements only.</summary>
    /// <param name="invalid">Unreadable or missing snapshot payload.</param>
    /// <returns>The completed recovery check.</returns>
    [TestCase("null")]
    [TestCase("{")]
    public async Task FailedReadCanRecoverWithoutLosingHistoricalData(string invalid)
    {
        using var files = new TemporaryAppFiles();
        var path = Path.Combine(files.AppDataDirectory, "weight-progress.json");
        await File.WriteAllTextAsync(path, invalid);
        var model = new WeightProgressViewModel(new WeightStore(null, files), new DataProvider(false));
        Assert.CatchAsync<JsonException>(() => model.ApplyAsync("read", Day, null));
        Assert.That(model.Loaded, Is.False);
        Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo(invalid));
        var restored = new WeightSnapshot
        {
            Profile = new(100, 70, 200, 30, "male", true, false, 0, 0, null, 2, 30),
            History = { ["bad-date"] = new("weighed", 90), ["2028-02-28"] = new("weighed", 501) }
        };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(restored));
        await model.ApplyAsync("read", Day, null);
        Assert.That(model.Days, Is.EqualTo(new[] { Day.AddDays(-1) }));
        Assert.That(model.Points, Is.Empty);
        Assert.That(model.Bmi, Is.EqualTo(25));
        await model.ApplyAsync("weighed", Day, 80);
        Assert.That(model.Bmi, Is.EqualTo(20));
    }
}
