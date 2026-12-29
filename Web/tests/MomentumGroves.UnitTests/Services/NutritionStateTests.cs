using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public sealed class NutritionStateTests : DatabaseServiceTests
{
    private const string Diary = "sunhed.food.v1";
    private const string Profile = "sunhed.profile.v1";
    private const string Targets = "sunhed.goal.v1";
    private MomentumDataService _service = null!;

    /// <summary>
    /// Creates a nutrition state service backed by temporary SQLite files.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _service = new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance);
    }

    /// <summary>
    /// Checks that either supported day flag map can be created from a missing original.
    /// </summary>
    /// <param name="key">The flag map key.</param>
    /// <returns>A task that completes after reading the stored map.</returns>
    [TestCase("sunhed.sick-days.v1")]
    [TestCase("sunhed.cheat-days.v1")]
    public async Task SaveNutritionAsync_MissingDayFlags_AcceptsNullOriginal(string key)
    {
        var flags = Json("""{"2026-01-05":true}""");

        Assert.That(await _service.SaveNutritionAsync(new() { [key] = new(Json("null"), flags) }, default), Is.True);

        var stored = await _service.ReadAllAsync(default);
        Assert.That(JsonElement.DeepEquals(stored[key], flags), Is.True);
    }

    /// <summary>
    /// Verifies that an invalid optional percentage rejects both calculator documents.
    /// </summary>
    /// <param name="fat">Raw JSON percentage.</param>
    /// <returns>The isolated read following rejection.</returns>
    [TestCase("0")]
    [TestCase("100")]
    [TestCase("\"bad\"")]
    public async Task InvalidBodyFatDoesNotCommitTargets(string fat)
    {
        var changes = new Dictionary<string, NutritionStateChange>
        {
            [Profile] = new(Json("null"), Json("{\"bodyFatPercent\":" + fat + "}")),
            [Targets] = new(Json("null"), Json("{}"))
        };
        var error = await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveNutritionAsync(changes, default));
        Assert.That(error!.Message, Does.Contain("body-fat"));
        var saved = await _service.ReadAllAsync(default);
        Assert.That(saved.ContainsKey(Profile), Is.False);
        Assert.That(saved.ContainsKey(Targets), Is.False);
    }

    /// <summary>
    /// Checks that a stale target prevents both calculator writes, even when the profile still matches.
    /// </summary>
    /// <returns>A task that completes after the committed profile and targets are checked.</returns>
    [Test]
    public async Task SaveNutritionAsync_StaleTarget_DoesNotWriteEitherCalculatorDocument()
    {
        var originalProfile = Json("""{"height":180,"age":30}""");
        var originalTarget = Json("""{"kcal":2000}""");
        await _service.SaveAsync(Profile, originalProfile, default);
        await _service.SaveAsync(Targets, originalTarget, default);

        var changes = new Dictionary<string, NutritionStateChange>
        {
            [Profile] = new(Json("""{"age":30,"height":180}"""), Json("""{"height":185}""")),
            [Targets] = new(Json("""{"kcal":1800}"""), Json("""{"kcal":2100}"""))
        };
        Assert.That(await _service.SaveNutritionAsync(changes, default), Is.False);
        var unchanged = await _service.ReadAllAsync(default);
        Assert.That(JsonElement.DeepEquals(unchanged[Profile], originalProfile), Is.True);
        Assert.That(JsonElement.DeepEquals(unchanged[Targets], originalTarget), Is.True);

        changes[Targets] = changes[Targets] with { Original = originalTarget };
        Assert.That(await _service.SaveNutritionAsync(changes, default), Is.True);
        var updated = await _service.ReadAllAsync(default);
        Assert.That(updated[Profile].GetProperty("height").GetInt32(), Is.EqualTo(185));
        Assert.That(updated[Targets].GetProperty("kcal").GetInt32(), Is.EqualTo(2100));
    }

    /// <summary>
    /// Forces the second calculator write to fail and checks that the first write rolls back.
    /// </summary>
    /// <returns>A task that completes after rereading the database.</returns>
    [Test]
    public async Task SaveNutritionAsync_SecondWriteFails_RollsBackEntireBatch()
    {
        var original = Json("{}");
        await _service.SaveAsync(Profile, original, default);
        await _service.SaveAsync(Targets, original, default);
        Sql("momentum.db", """
                           CREATE TRIGGER reject_nutrition_targets BEFORE UPDATE ON AppState
                           WHEN NEW.Key = 'sunhed.goal.v1'
                           BEGIN
                               SELECT RAISE(ABORT, 'Target write failed');
                           END;
                           """);
        var changes = new Dictionary<string, NutritionStateChange>
        {
            [Profile] = new(original, Json("""{"height":180}""")),
            [Targets] = new(original, Json("""{"kcal":2100}"""))
        };

        await Assert.ThatAsync(() => _service.SaveNutritionAsync(changes, default),
            Throws.TypeOf<Microsoft.Data.Sqlite.SqliteException>());
        var stored = await _service.ReadAllAsync(default);
        Assert.That(JsonElement.DeepEquals(stored[Profile], original), Is.True);
        Assert.That(JsonElement.DeepEquals(stored[Targets], original), Is.True);
    }

    /// <summary>
    /// Checks that a non-null original cannot match a diary that has never been saved.
    /// </summary>
    /// <returns>A task that completes after checking that no diary was stored.</returns>
    [Test]
    public async Task SaveNutritionAsync_MissingDiaryWithNonNullOriginal_ReturnsConflict()
    {
        var changes = new Dictionary<string, NutritionStateChange> { [Diary] = new(Json("[]"), Json("[1]")) };

        Assert.That(await _service.SaveNutritionAsync(changes, default), Is.False);
        Assert.That((await _service.ReadAllAsync(default)).ContainsKey(Diary), Is.False);
    }

    /// <summary>
    /// Checks that the service rejects unsupported batch shapes and incomplete documents.
    /// </summary>
    /// <param name="scenario">The invalid input to exercise.</param>
    /// <returns>A task that completes after checking the validation error and stored state.</returns>
    [TestCase("empty")]
    [TestCase("profile only")]
    [TestCase("unknown pair")]
    [TestCase("null change")]
    [TestCase("undefined original")]
    [TestCase("wrong diary kind")]
    [TestCase("wrong flag kind")]
    public async Task SaveNutritionAsync_InvalidInput_ThrowsBeforeStoringAnything(string scenario)
    {
        var changes = scenario switch
        {
            "empty" => new Dictionary<string, NutritionStateChange>(),
            "profile only" => new() { [Profile] = new(Json("null"), Json("{}")) },
            "unknown pair" => new()
                { [Targets] = new(Json("null"), Json("{}")), ["unknown"] = new(Json("null"), Json("{}")) },
            "null change" => new() { [Diary] = null! },
            "undefined original" => new() { [Diary] = new(default, Json("[]")) },
            "wrong diary kind" => new() { [Diary] = new(Json("null"), Json("{}")) },
            "wrong flag kind" => new() { ["sunhed.sick-days.v1"] = new(Json("null"), Json("[]")) },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        await Assert.ThatAsync(() => _service.SaveNutritionAsync(changes, default), Throws.TypeOf<ArgumentException>());
        Assert.That((await _service.ReadAllAsync(default)).Keys,
            Is.EquivalentTo(new[] { MomentumDataService.TrainingKey }));
    }

    /// <summary>Checks nested diary measurements before a batch can change any existing snapshot.</summary>
    /// <param name="invalid">Replacement entry containing one invalid field.</param>
    /// <returns>The completed rejection and read-back check.</returns>
    [TestCase("""{"kcal":-1}""")]
    [TestCase("""{"protein":1e999}""")]
    [TestCase("""{"carbs":"NaN"}""")]
    [TestCase("""{"fat":false}""")]
    [TestCase("""{"fiber":"-0.01"}""")]
    [TestCase("""{"grams":"ten"}""")]
    [TestCase("""{"per100ml":{"kcal":-1}}""")]
    [TestCase("""{"per100g":{"fiber":[]}}""")]
    [TestCase("""{"ingredientItems":[{"servingBasis":{"protein":"Infinity"}}]}""")]
    [TestCase("""{"ingredientItems":[{"recipeIngredients":[{"fat":-1}]}]}""")]
    [TestCase("""{"ingredientItems":[{"servingQuantity":1.5}]}""")]
    [TestCase("""{"servingQuantity":0}""")]
    [TestCase("""{"servingQuantity":"not a count"}""")]
    public async Task RejectedMeasurementLeavesOriginalDiaryUntouched(string invalid)
    {
        var original = Json("""[{"id":"old","kcal":3.702,"fiber":null}]""");
        await _service.SaveAsync(Diary, original, default);
        var replacement = Json("""[{"id":"old","kcal":4},""" + invalid + "]");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SaveNutritionAsync(new() { [Diary] = new(original, replacement) }, default));
        Assert.That(JsonElement.DeepEquals((await _service.ReadAllAsync(default))[Diary], original), Is.True);
    }

    /// <summary>Checks that appending a precise serving retains untouched historical entries and nullable fibre.</summary>
    /// <returns>The completed append and read-back check.</returns>
    [Test]
    public async Task AppendRetainsUnchangedLegacyMeasurementsAndPreciseServingBasis()
    {
        var original = Json("""[{"id":"old","kcal":"unknown","fiber":null}]""");
        await _service.SaveAsync(Diary, original, default);
        var replacement = Json("""
            [{"id":"old","kcal":"unknown","fiber":null},
             {"id":"new","kcal":3.702,"protein":"1.20","fat":0,"carbs":0,"fiber":0,"grams":30,
              "ingredientItems":[{"servingQuantity":3,"servingBasis":{"kcal":1.234,"grams":10},"per100g":{"kcal":12.34}}]}]
            """);
        var saved = await _service.SaveNutritionAsync(new() { [Diary] = new(original, replacement) }, default);
        Assert.That(saved, Is.True);
        Assert.That(JsonElement.DeepEquals((await _service.ReadAllAsync(default))[Diary], replacement), Is.True);
    }

    /// <summary>Rejects malformed calendar edits before creating any calendar document.</summary>
    /// <param name="original">Observed calendar state.</param>
    /// <param name="replacement">Proposed calendar state.</param>
    /// <returns>The completed validation and read-back check.</returns>
    [TestCase("[]", """{"dates":[]}""")]
    [TestCase("null", "[]")]
    [TestCase("null", "{}")]
    [TestCase("null", """{"dates":null}""")]
    [TestCase("null", """{"dates":[null]}""")]
    [TestCase("null", """{"dates":["02-29","2027-02-29"]}""")]
    public async Task MalformedCalendarIsRejectedAtomically(string original, string replacement)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SaveBreaksAsync(new(Json(original), Json(replacement)), default));
        Assert.That((await _service.ReadAllAsync(default)).ContainsKey("sunhed.nutrition-breaks.v1"), Is.False);
    }
}
