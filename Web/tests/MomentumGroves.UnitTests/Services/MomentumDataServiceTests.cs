using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using MomentumGroves.Data;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class MomentumDataServiceTests : DatabaseServiceTests
{
    private TestLogger<MomentumDataService> _logger = null!;
    private MomentumDataService _service = null!;

    /// <summary>
    /// Creates the state service and logger against the temporary database.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _logger = new();
        _service = new(Environment, _logger);
    }

    /// <summary>
    /// Checks that a new database yields the default empty training document.
    /// </summary>
    /// <returns>A task that completes after the assertions finish.</returns>
    [Test]
    public async Task ReadAll_NewDatabase_ReturnsOnlyEmptyTraining()
    {
        var values = await _service.ReadAllAsync(default);
        Assert.That(values.Keys, Is.EqualTo(new[] { MomentumDataService.TrainingKey }));
        Assert.That(values[MomentumDataService.TrainingKey].GetProperty("groups").GetArrayLength(), Is.Zero);
    }

    /// <summary>
    /// Checks that application state preserves the submitted JSON across a write and read.
    /// </summary>
    /// <param name="json">The JSON submitted for deserialization or storage.</param>
    /// <returns>A task that completes after the assertions finish.</returns>
    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("{\"name\":\"private\",\"weight\":72.5}")]
    [TestCase("42")]
    [TestCase("true")]
    [TestCase("\"æøå\"")]
    public async Task Save_ReadAll_RoundTripsJson(string json)
    {
        await _service.SaveAsync("sunhed.profile.v1", Json(json), default);
        var values = await _service.ReadAllAsync(default);
        Assert.That(values["sunhed.profile.v1"].GetRawText(), Is.EqualTo(json));
        Assert.That(_logger.Entries, Is.Empty);
    }

    /// <summary>
    /// Rejects malformed or negative weights before changing the training document.
    /// </summary>
    /// <param name="weight">Raw JSON weight.</param>
    /// <returns>Completion of the isolated persistence check.</returns>
    [TestCase("-0.1")]
    [TestCase("null")]
    [TestCase("\"oops\"")]
    public async Task InvalidExerciseWeightDoesNotWrite(string weight)
    {
        var document = Json("""{"groups":[{"programmes":[{"exercises":[{"id":"squat","kg":VALUE}]}]}]}"""
            .Replace("VALUE", weight));
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SaveTrainingAsync(new TrainingSave(document, new()), default));
        Assert.That(error!.Message, Does.Contain("zero or more"));
        var saved = await _service.ReadAllAsync(default);
        Assert.That(saved[MomentumDataService.TrainingKey].GetProperty("groups").GetArrayLength(), Is.Zero);
    }

    /// <summary>
    /// Checks that a mobile weight edit persists, can be replayed, and rejects a conflicting edit.
    /// </summary>
    /// <returns>A task that completes after the stored training weight is verified.</returns>
    [Test]
    public async Task SyncTraining_StoresWeightAndRejectsConflictingEdit()
    {
        const string exerciseId = "exercise-1";
        var programmes = Json("""
                              {"groups":[{"id":"group-1","programmes":[{"id":"programme-1","exercises":[{"id":"exercise-1","kg":10}]}]}]}
                              """);
        await _service.SaveTrainingAsync(new TrainingSave(programmes, new()), default);

        var edit = new TrainingWeightEdit(Guid.NewGuid(), exerciseId, 10, 12);
        var conflictingEdit = new TrainingWeightEdit(Guid.NewGuid(), exerciseId, 10, 15);
        var saved = await _service.SyncTrainingAsync([edit], default);
        var replayed = await _service.SyncTrainingAsync([edit], default);
        var conflict = await _service.SyncTrainingAsync([conflictingEdit], default);
        var state = await _service.ReadAllAsync(default);
        var weight = state[MomentumDataService.TrainingKey].GetProperty("groups")[0]
            .GetProperty("programmes")[0].GetProperty("exercises")[0].GetProperty("kg").GetDecimal();

        Assert.That(saved.Results, Is.EqualTo(new[] { new TrainingWeightResult(edit.ChangeId, "saved") }));
        Assert.That(replayed.Results, Is.EqualTo(saved.Results));
        Assert.That(conflict.Results, Is.EqualTo(new[]
        {
            new TrainingWeightResult(conflictingEdit.ChangeId,
                "conflict")
        }));
        Assert.That(weight, Is.EqualTo(12m));
    }

    /// <summary>
    /// Verifies that legacy programmes get stable IDs and malformed entries do not prevent synchronization.
    /// </summary>
    /// <returns>A task that completes after the normalized document and edit outcomes are checked.</returns>
    [Test]
    public async Task SyncTraining_LegacyProgrammesNormalizeAndOnlyStrengthExercisesCanBeEdited()
    {
        const string strengthId = "legacy:full:strength:1";
        var legacy = Json("""
                          {"full":[{"id":"strength","exercises":[null,{"kg":"invalid"},{"id":"run","type":"cardio"}]},{}]}
                          """);
        await _service.SaveAsync("sunhed.training-programs.v2", legacy, default);
        var strength = new TrainingWeightEdit(Guid.NewGuid(), strengthId, 0, 12);
        var cardio = new TrainingWeightEdit(Guid.NewGuid(), "run", 0, 12);
        var missing = new TrainingWeightEdit(Guid.NewGuid(), "unknown", 0, 12);

        var result = await _service.SyncTrainingAsync([strength, cardio, missing], default);
        var values = await _service.ReadAllAsync(default);
        var training = values[MomentumDataService.TrainingKey];
        var exercises = training.GetProperty("groups")[0].GetProperty("programmes")[0].GetProperty("exercises");

        Assert.That(result.Results, Is.EqualTo(new[]
        {
            new TrainingWeightResult(strength.ChangeId, "saved"),
            new TrainingWeightResult(cardio.ChangeId, "missing"),
            new TrainingWeightResult(missing.ChangeId, "missing")
        }));
        Assert.That(training.GetProperty("dashboardGroupId").GetString(), Is.EqualTo("full"));
        Assert.That(exercises[1].GetProperty("id").GetString(), Is.EqualTo(strengthId));
        Assert.That(exercises[1].GetProperty("kg").GetDecimal(), Is.EqualTo(12m));
    }

    /// <summary>
    /// Verifies that browser saves reject a training document without an array of groups.
    /// </summary>
    /// <param name="document">The invalid training document to submit.</param>
    /// <returns>A task that completes after the validation failure is checked.</returns>
    [TestCase("null")]
    [TestCase("{\"groups\":{}}")]
    public async Task SaveTraining_InvalidDocument_IsRejected(string document)
    {
        var save = new TrainingSave(Json(document), new());
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveTrainingAsync(save, default));

        Assert.That(exception!.Message, Is.EqualTo("Invalid training programmes."));
    }

    /// <summary>
    /// Verifies that a valid training document still requires an original-weights map.
    /// </summary>
    /// <returns>A task that completes after the validation failure is checked.</returns>
    [Test]
    public async Task SaveTraining_MissingOriginalWeights_IsRejected()
    {
        var save = new TrainingSave(Json("""{"groups":[]}"""), null!);

        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveTrainingAsync(save, default));
    }

    /// <summary>
    /// Verifies that invalid edit fields reject the entire mobile batch.
    /// </summary>
    /// <param name="exerciseId">The submitted exercise identifier.</param>
    /// <param name="baseKg">The weight the client previously read.</param>
    /// <param name="kg">The weight the client requests.</param>
    /// <param name="expected">Whether the batch should pass validation.</param>
    [TestCase("squat", 0, 0, true)]
    [TestCase(" ", 0, 0, false)]
    [TestCase("squat", -1, 0, false)]
    [TestCase("squat", 0, -1, false)]
    public void IsValidTrainingEditBatch_ValidatesExerciseAndBothWeights(string exerciseId, int baseKg, int kg,
        bool expected)
    {
        var edit = new TrainingWeightEdit(Guid.NewGuid(), exerciseId, baseKg, kg);

        Assert.That(_service.IsValidTrainingEditBatch([edit]), Is.EqualTo(expected));
    }

    /// <summary>
    /// Checks the maximum accepted batch size and the supported empty batch.
    /// </summary>
    /// <param name="count">The number of edits in the batch.</param>
    /// <param name="expected">Whether the batch should pass validation.</param>
    [TestCase(0, true)]
    [TestCase(100, true)]
    [TestCase(101, false)]
    public void IsValidTrainingEditBatch_EnforcesBatchSize(int count, bool expected)
    {
        var edits = Enumerable.Range(0, count)
            .Select(index => new TrainingWeightEdit(Guid.NewGuid(), $"exercise-{index}", 0, 20)).ToArray();

        Assert.That(_service.IsValidTrainingEditBatch(edits), Is.EqualTo(expected));
    }

    /// <summary>
    /// Checks the exercise identifier length boundary and the required change identifier.
    /// </summary>
    /// <param name="length">The number of characters in the exercise identifier.</param>
    /// <param name="hasChangeId">Whether the edit supplies a nonempty change identifier.</param>
    /// <param name="expected">Whether the batch should pass validation.</param>
    [TestCase(300, true, true)]
    [TestCase(301, true, false)]
    [TestCase(300, false, false)]
    public void IsValidTrainingEditBatch_EnforcesIdentifierBoundaries(int length, bool hasChangeId, bool expected)
    {
        var edit = new TrainingWeightEdit(hasChangeId ? Guid.NewGuid() : Guid.Empty, new string('x', length), 0, 20);

        Assert.That(_service.IsValidTrainingEditBatch([edit]), Is.EqualTo(expected));
        Assert.That(_service.IsValidTrainingEditBatch(null), Is.False);
    }

    /// <summary>
    /// Verifies that a state file unreadable by SQLite causes initialization to log and propagate the failure.
    /// </summary>
    [Test]
    public void Constructor_CorruptStateDatabase_LogsAndRethrows()
    {
        var directory = Path.Combine(DataPath(""), "corrupt");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "momentum.db"), "invalid SQLite database");
        using var database = new PersonalDatabase(directory);

        var exception = Assert.Throws<SqliteException>(() => new MomentumDataService(database, _logger));

        _logger.AssertError(exception!, "initialize");
    }

    /// <summary>
    /// Verifies that an unchanged browser weight preserves a more recent mobile edit.
    /// </summary>
    /// <returns>A task that completes after the stored weight is checked.</returns>
    [Test]
    public async Task SaveTraining_UnchangedBrowserWeight_PreservesMobileEdit()
    {
        const string exerciseId = "squat";
        var programmes = Json("""
                              {"groups":[{},{"programmes":[{"exercises":[{"id":"squat","kg":10}]}]}]}
                              """);
        await _service.SaveTrainingAsync(new TrainingSave(programmes, new()), default);
        await _service.SyncTrainingAsync([new TrainingWeightEdit(Guid.NewGuid(), exerciseId, 10, 15)], default);

        await _service.SaveTrainingAsync(new TrainingSave(programmes, new() { [exerciseId] = 10 }), default);

        var values = await _service.ReadAllAsync(default);
        var groups = values[MomentumDataService.TrainingKey].GetProperty("groups");
        var exercises = groups[1].GetProperty("programmes")[0].GetProperty("exercises");
        Assert.That(exercises[0].GetProperty("kg").GetDecimal(), Is.EqualTo(15m));
    }

    /// <summary>
    /// Checks that saving an existing key replaces its stored value.
    /// </summary>
    /// <returns>A task that completes after the assertions finish.</returns>
    [Test]
    public async Task Save_ExistingKey_ReplacesValue()
    {
        await _service.SaveAsync("sunhed.goal.v1", Json("1"), default);
        await _service.SaveAsync("sunhed.goal.v1", Json("2"), default);
        var result = await _service.ReadAllAsync(default);
        Assert.That(result.Keys, Is.EquivalentTo(new[] { "sunhed.goal.v1", MomentumDataService.TrainingKey }));
        Assert.That(result["sunhed.goal.v1"].GetInt32(), Is.EqualTo(2));
    }

    /// <summary>
    /// Checks that each supported application data key can be saved.
    /// </summary>
    /// <param name="key">The synchronization key or application data key exercised by the case.</param>
    /// <returns>A task that completes after the assertions finish.</returns>
    [TestCase("sunhed.food.v1")]
    [TestCase("sunhed.workouts.v1")]
    [TestCase("sunhed.done.v1")]
    [TestCase("sunhed.training-programs.v1")]
    [TestCase("sunhed.training-programs.v2")]
    [TestCase("sunhed.training-programs.v3")]
    [TestCase("sunhed.training-history.v1")]
    [TestCase("sunhed.profile.v1")]
    [TestCase("sunhed.goal.v1")]
    [TestCase("sunhed.cheat-days.v1")]
    [TestCase("sunhed.sick-days.v1")]
    [TestCase("sunhed.weight-history.v1")]
    [TestCase("sunhed.weight-goals.v1")]
    [TestCase("sunhed.fiber-start.v1")]
    [TestCase("momentum.drinks.recent.v1")]
    public async Task Save_AllSupportedKeys_Accepted(string key)
    {
        await _service.SaveAsync(key, Json("{}"), default);
        Assert.That((await _service.ReadAllAsync(default)).ContainsKey(key), Is.True);
    }

    /// <summary>
    /// Verifies that cloud-backed training documents must use the dedicated training endpoint.
    /// </summary>
    /// <param name="key">The current or legacy training document key.</param>
    /// <returns>A task that completes after the rejection is checked.</returns>
    [TestCase(MomentumDataService.TrainingKey)]
    [TestCase("sunhed.training-programs.v2")]
    public async Task SaveAsync_CloudTrainingKey_RequiresTrainingEndpoint(string key)
    {
        using var database = new PersonalDatabase(DataPath(""),
            "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");
        // Simulate completed schema initialization so this validation test requires no PostgreSQL connection.
        var schema =
            typeof(PersonalDatabase).GetField("_postgresSchema", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(schema, Is.Not.Null);
        schema!.SetValue(database, new Lazy<bool>(() => true));
        var service = new MomentumDataService(database, _logger);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(key, Json("{}"), default));

        Assert.That(exception!.Message, Is.EqualTo("Use the training endpoint to save programmes."));
        Assert.That(_logger.Entries, Is.Empty);
    }

    /// <summary>
    /// Checks that an unsupported application data key produces a validation error.
    /// </summary>
    /// <param name="key">The synchronization key or application data key exercised by the case.</param>
    [TestCase("")]
    [TestCase("unknown")]
    [TestCase("SUNHED.PROFILE.V1")]
    public async System.Threading.Tasks.Task Save_UnknownKey_ThrowsValidationError(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveAsync(key, Json("{}"), default));
        Assert.That(_logger.Entries.Single().Level, Is.EqualTo(LogLevel.Warning));
    }

    /// <summary>
    /// Checks that the JSON size limit includes the serialized string quotes.
    /// </summary>
    /// <param name="length">The number of characters used in the boundary case.</param>
    /// <param name="accepted">Whether the service should accept the input.</param>
    /// <returns>A task that completes after the assertions finish.</returns>
    [TestCase(9_999_998, true)]
    [TestCase(9_999_999, false)]
    public async Task Save_JsonSizeBoundary_IncludesStringQuotes(int length, bool accepted)
    {
        var value = Json("\"" + new string('a', length) + "\"");
        if (accepted)
        {
            await _service.SaveAsync("sunhed.profile.v1", value, default);
            Assert.That((await _service.ReadAllAsync(default))["sunhed.profile.v1"].GetString(),
                Has.Length.EqualTo(length));
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveAsync("sunhed.profile.v1", value, default));
        }
    }

    /// <summary>
    /// Checks that importing state preserves existing values and counts only inserted keys.
    /// </summary>
    /// <returns>A task that completes after the assertions finish.</returns>
    [Test]
    public async Task ImportMissing_PreservesExistingValues_AndCountsOnlyNewKeys()
    {
        await _service.SaveAsync("sunhed.profile.v1", Json("1"), default);
        var batch = new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["sunhed.profile.v1"] = Json("2"), ["sunhed.goal.v1"] = Json("3")
        };
        Assert.That(await _service.ImportMissingAsync(batch, default), Is.EqualTo(1));
        Assert.That(await _service.ImportMissingAsync(batch, default), Is.Zero);
        Assert.That((await _service.ReadAllAsync(default))["sunhed.profile.v1"].GetInt32(), Is.EqualTo(1));
    }

    /// <summary>
    /// Checks that an empty state import inserts zero values.
    /// </summary>
    /// <returns>A task that completes after the assertions finish.</returns>
    [Test]
    public async Task ImportMissing_EmptyBatch_ReturnsZero()
    {
        Assert.That(await _service.ImportMissingAsync(new(), default), Is.Zero);
    }

    /// <summary>
    /// Checks that an invalid final import key prevents earlier values from being saved.
    /// </summary>
    /// <returns>A task that completes after the assertions finish.</returns>
    [Test]
    public async Task ImportMissing_InvalidLastKey_DoesNotWriteFirstKey()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ImportMissingAsync(new()
        {
            ["sunhed.profile.v1"] = Json("1"), ["invalid"] = Json("2")
        }, default));
        Assert.That((await _service.ReadAllAsync(default)).Keys,
            Is.EqualTo(new[] { MomentumDataService.TrainingKey }));
    }

    /// <summary>
    /// Checks that a database operation logs and rethrows a storage failure.
    /// </summary>
    /// <param name="operation">The operation exercised by the case.</param>
    [TestCase("read")]
    [TestCase("save")]
    [TestCase("import")]
    public async Task DatabaseFailure_LogsAndRethrows(string operation)
    {
        Sql("momentum.db", "DROP TABLE AppState");
        var exception = await Assert.ThrowsAsync<SqliteException>(() => Execute(operation, default));
        _logger.AssertError(exception!,
            operation == "read" ? "ReadAllAsync" : operation == "save" ? "SaveAsync" : "ImportMissingAsync");
    }

    /// <summary>
    /// Checks that caller cancellation propagates without an error log.
    /// </summary>
    /// <param name="operation">The operation exercised by the case.</param>
    [TestCase("read")]
    [TestCase("save")]
    [TestCase("import")]
    public async Task CallerCancellation_PropagatesWithoutErrorLog(string operation)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.CatchAsync<OperationCanceledException>(() => Execute(operation, cts.Token));
        Assert.That(_logger.Entries, Is.Empty);
    }

    /// <summary>
    /// Checks that reading corrupt stored JSON logs and rethrows the error.
    /// </summary>
    [Test]
    public async Task ReadAll_CorruptStoredJson_IsLoggedAndRethrown()
    {
        Sql("momentum.db", "INSERT INTO AppState(Key,JsonValue) VALUES ('sunhed.profile.v1','broken')");
        var exception = await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => _service.ReadAllAsync(default));
        _logger.AssertError(exception!, "ReadAllAsync");
    }

    /// <summary>
    /// Checks that an invalid state database path is logged and rejected during initialization.
    /// </summary>
    [Test]
    public void Constructor_InvalidStoragePath_LogsAndThrows()
    {
        File.WriteAllText(Path.Combine(Environment.ContentRootPath, "blocked"), "file");
        Environment.ContentRootPath = Path.Combine(Environment.ContentRootPath, "blocked", "child");
        var originalRoot = Path.GetDirectoryName(Path.GetDirectoryName(Environment.ContentRootPath))!;
        try
        {
            Assert.Catch<IOException>(() => new MomentumDataService(Environment, _logger));
            Assert.That(_logger.Entries.Single().Level, Is.EqualTo(LogLevel.Error));
        }
        finally
        {
            Environment.ContentRootPath = originalRoot;
        }
    }

    /// <summary>
    /// Invokes the named state operation for failure or cancellation checks.
    /// </summary>
    /// <param name="operation">The operation exercised by the case.</param>
    /// <param name="token">The token used to cancel the test operation.</param>
    /// <returns>The task for the selected operation.</returns>
    private Task Execute(string operation, CancellationToken token)
    {
        return operation switch
        {
            "read" => _service.ReadAllAsync(token),
            "save" => _service.SaveAsync("sunhed.profile.v1", Json("{}"), token),
            _ => _service.ImportMissingAsync(new() { ["sunhed.profile.v1"] = Json("{}") }, token)
        };
    }
}
