using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public sealed class TrainingCompletionTests : DatabaseServiceTests
{
    private MomentumDataService _service = null!;

    /// <summary>
    /// Creates a training state service using the fixture's isolated SQLite database.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _service = new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance);
    }

    /// <summary>
    /// Checks that either boundary of the week removes the same paired records and preserves adjacent weeks.
    /// </summary>
    /// <param name="selectedDay">The calendar date to use when unchecking the programme.</param>
    /// <returns>A task that completes after the resulting maps are checked.</returns>
    [TestCase("2026-12-07")]
    [TestCase("2026-12-13")]
    public async Task Uncheck_OnMondayOrSunday_RemovesOnlyMatchingWeekEntries(string selectedDay)
    {
        await SaveProgrammesAsync("dashboard");
        var dates = new[] { "2026-12-06", "2026-12-07", "2026-12-14" };
        foreach (var date in dates)
        {
            await SetCompletionAsync("main", date, true);
        }

        var existing = await _service.ReadTrainingCompletionAsync(default);
        existing.Done["2026-12-13:main"] = true;
        existing.History["2026-12-13:main"] = existing.History["2026-12-07:main"]!.DeepClone();
        await _service.SaveAsync("sunhed.done.v1", Json(existing.Done.ToJsonString()), default);
        await _service.SaveAsync("sunhed.training-history.v1", Json(existing.History.ToJsonString()), default);
        await SetCompletionAsync("another", "2026-12-08", true);

        await SetCompletionAsync("main", selectedDay, false);

        var stored = await _service.ReadTrainingCompletionAsync(default);
        var expected = new[] { "2026-12-06:main", "2026-12-14:main", "2026-12-08:another" };
        Assert.That(stored.Done.Select(entry => entry.Key), Is.EquivalentTo(expected));
        Assert.That(stored.History.Select(entry => entry.Key), Is.EquivalentTo(expected));
    }

    /// <summary>
    /// Verifies that changing the saved dashboard group changes which programme can be completed.
    /// </summary>
    /// <returns>A task that completes after both the rejection and stored markers are checked.</returns>
    [Test]
    public async Task ChangeDashboardGroup_RejectsPreviousProgrammeAndPreservesItsHistory()
    {
        await SaveProgrammesAsync("dashboard");
        await SetCompletionAsync("main", "2026-12-07", true);
        await SetCompletionAsync("main", "2026-12-13", true);
        await SaveProgrammesAsync("other");

        await Assert.ThrowsAsync<ArgumentException>(() => SetCompletionAsync("main", "2026-12-07", false));
        await SetCompletionAsync("alternate", "2026-12-08", true);

        var stored = await _service.ReadTrainingCompletionAsync(default);
        var expected = new[] { "2026-12-07:main", "2026-12-08:alternate" };
        Assert.That(stored.Done.Select(entry => entry.Key), Is.EquivalentTo(expected));
        Assert.That(stored.History.Select(entry => entry.Key), Is.EquivalentTo(expected));
    }

    /// <summary>
    /// Verifies which stored JSON ID values are eligible for completion.
    /// </summary>
    /// <param name="programmeJson">The stored programme object.</param>
    /// <param name="requestedId">The ID submitted by the browser.</param>
    /// <param name="accepted">Whether the programme can be completed.</param>
    /// <returns>A task that completes after the stored result is checked.</returns>
    [TestCase("""{"id":"main"}""", "main", true)]
    [TestCase("""{"id":42}""", "42", true)]
    [TestCase("""{"id":42.0}""", "42", true)]
    [TestCase("""{"id":"0"}""", "0", true)]
    [TestCase("""{"id":0}""", "0", false)]
    [TestCase("""{"id":""}""", "", false)]
    [TestCase("""{"id":"   "}""", "   ", false)]
    [TestCase("""{"id":null}""", "null", false)]
    [TestCase("{}", "missing", false)]
    [TestCase("""{"id":true}""", "true", false)]
    public async Task SetCompletion_UsesOnlySupportedStoredIds(string programmeJson, string requestedId, bool accepted)
    {
        var document =
            Json($$"""{"dashboardGroupId":"main","groups":[{"id":"main","programmes":[{{programmeJson}}]}]}""");
        await _service.SaveTrainingAsync(new TrainingSave(document, new()), default);

        if (accepted)
        {
            var stored = await SetCompletionAsync(requestedId, "2026-12-07", true);
            Assert.That(stored.Done.ContainsKey($"2026-12-07:{requestedId}"), Is.True);
            Assert.That(stored.History.ContainsKey($"2026-12-07:{requestedId}"), Is.True);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => SetCompletionAsync(requestedId, "2026-12-07", true));
            var stored = await _service.ReadTrainingCompletionAsync(default);
            Assert.That(stored.Done.Count, Is.Zero);
            Assert.That(stored.History.Count, Is.Zero);
        }
    }

    /// <summary>
    /// Forces the second write to fail and verifies that the completion write rolls back with it.
    /// </summary>
    /// <returns>A task that completes after querying the persisted maps.</returns>
    [Test]
    public async Task SetCompletion_WhenHistoryWriteFails_RollsBackCompletion()
    {
        await SaveProgrammesAsync("dashboard");
        Sql("momentum.db", """
                           CREATE TRIGGER reject_training_history BEFORE INSERT ON AppState
                           WHEN NEW.Key = 'sunhed.training-history.v1'
                           BEGIN
                               SELECT RAISE(ABORT, 'History write failed');
                           END;
                           """);

        await Assert.ThrowsAsync<SqliteException>(() => SetCompletionAsync("main", "2026-12-07", true));

        var stored = await _service.ReadTrainingCompletionAsync(default);
        Assert.That(stored.Done.Count, Is.Zero);
        Assert.That(stored.History.Count, Is.Zero);
    }

    /// <summary>
    /// Checks that a completion retains exercise details without image references and is idempotent within the week.
    /// </summary>
    /// <returns>A task that completes after rereading the stored history.</returns>
    [Test]
    public async Task SetCompletion_RepeatedRequest_PreservesOriginalHistoryWithoutImages()
    {
        var document = Json("""
                            {"dashboardGroupId":"main","groups":[{"id":"main","programmes":[
                                {"id":"push","title":"Push","exercises":[{"id":"press","name":"Press","kg":20,"image":"local","imageKey":"cloud"}]}
                            ]}]}
                            """);
        await _service.SaveTrainingAsync(new(document, []), default);

        await SetCompletionAsync("push", "2026-12-07", true);
        await SetCompletionAsync("push", "2026-12-13", true);
        var stored = await _service.ReadTrainingCompletionAsync(default);

        Assert.That(stored.Done.Select(entry => entry.Key), Is.EqualTo(new[] { "2026-12-07:push" }));
        var history = stored.History["2026-12-07:push"]!;
        var exercise = (System.Text.Json.Nodes.JsonObject)history["exercises"]![0]!;
        Assert.That(history["title"]!.GetValue<string>(), Is.EqualTo("Push"));
        Assert.That(exercise["kg"]!.GetValue<int>(), Is.EqualTo(20));
        Assert.That(exercise.ContainsKey("image"), Is.False);
        Assert.That(exercise.ContainsKey("imageKey"), Is.False);
    }

    /// <summary>
    /// Checks that incomplete completion changes are rejected without creating markers.
    /// </summary>
    /// <param name="id">The submitted programme identifier.</param>
    /// <param name="hasDate">Whether the input includes a completion date.</param>
    /// <param name="completed">The submitted completion state, or null when omitted.</param>
    /// <returns>A task that completes after checking the stored maps.</returns>
    [TestCase(null, true, true)]
    [TestCase(" ", true, true)]
    [TestCase("push", false, true)]
    [TestCase("push", true, null)]
    public async Task SetCompletion_IncompleteRequest_LeavesEmptySnapshot(string? id, bool hasDate, bool? completed)
    {
        var change = new TrainingCompletionChange(id, hasDate ? new DateOnly(2026, 12, 7) : null, completed);

        await Assert.ThatAsync(() => _service.SetTrainingCompletionAsync(change, default),
            Throws.TypeOf<ArgumentException>());
        var stored = await _service.ReadTrainingCompletionAsync(default);

        Assert.That(stored.Done.Count, Is.Zero);
        Assert.That(stored.History.Count, Is.Zero);
    }

    /// <summary>
    /// Saves two groups with the supplied dashboard selection.
    /// </summary>
    /// <param name="dashboardGroupId">The ID of the group to show on the dashboard.</param>
    /// <returns>A task that completes after saving the training document.</returns>
    private Task SaveProgrammesAsync(string dashboardGroupId)
    {
        var document = Json($$"""
                              {"dashboardGroupId":"{{dashboardGroupId}}","groups":[
                                  {"id":"dashboard","programmes":[{"id":"main"},{"id":"another"}]},
                                  {"id":"other","programmes":[{"id":"alternate"}]}]}
                              """);
        return _service.SaveTrainingAsync(new TrainingSave(document, new()), default);
    }

    /// <summary>
    /// Submits the requested weekly state for a stored programme.
    /// </summary>
    /// <param name="programmeId">The programme ID to update.</param>
    /// <param name="selectedDay">The selected local date in ISO format.</param>
    /// <param name="completed">The desired weekly state.</param>
    /// <returns>The completion and history maps after the change.</returns>
    private Task<TrainingCompletionSnapshot> SetCompletionAsync(string programmeId, string selectedDay, bool completed)
    {
        var date = DateOnly.ParseExact(selectedDay, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return _service.SetTrainingCompletionAsync(new TrainingCompletionChange(programmeId, date, completed), default);
    }
}