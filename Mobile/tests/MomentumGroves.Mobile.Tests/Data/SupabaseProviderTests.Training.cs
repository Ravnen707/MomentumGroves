using static MomentumGroves.Mobile.DTO.TrainingData;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public partial class SupabaseProviderTests
{
    /// <summary>Checks failure details when a weight update cannot be confirmed.</summary>
    /// <param name="status">Server outcome with no confirmed measurement.</param>
    /// <param name="message">Expected diagnostic for the recovery action.</param>
    /// <returns>The completed weight rejection check.</returns>
    [TestCase("saved", "did not return")]
    [TestCase("missing", "unavailable")]
    [TestCase("conflict", "Refresh")]
    [TestCase("invalid", "valid weight")]
    public async Task WeightSaveRequiresAcknowledgedMeasurement(string status, string message)
    {
        using var http = new HttpClient(new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(System.Text.Json.JsonSerializer.Serialize(new { status }))));
        var store = new SupabaseTrainingStore(await SignInAsync(http));
        var error = Assert.ThrowsAsync<DataStoreException>(() => store.SaveWeightAsync("press", 10, 5));
        Assert.That(error!.Message, Does.Contain(message));
    }

    /// <summary>Rejects stale weeks and incomplete programme summaries, including the first week spanning New Year.</summary>
    /// <param name="status">Read outcome.</param>
    /// <param name="week">Week returned by the service.</param>
    /// <param name="programmes">Programme list payload.</param>
    /// <returns>The completed week validation check.</returns>
    [TestCase("invalid", "2025-12-29", "[]")]
    [TestCase("ok", "2025-12-22", "[]")]
    [TestCase("ok", "2025-12-29", "null")]
    [TestCase("ok", "2025-12-29", "[null]")]
    [TestCase("ok", "2025-12-29", """[{"programmeId":" ","title":"Legs","completed":false}]""")]
    [TestCase("ok", "2025-12-29", """[{"programmeId":"a","completed":false}]""")]
    [TestCase("ok", "2025-12-29", """[{"programmeId":"a","title":"Legs"}]""")]
    public async Task InvalidProgrammeWeekCannotBePresentedAsIncomplete(string status, string week, string programmes)
    {
        var response = $$"""{"status":"{{status}}","weekStart":"{{week}}","programmes":{{programmes}}}""";
        using var http = new HttpClient(new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(response)));
        var store = new SupabaseTrainingStore(await SignInAsync(http));
        var error = Assert.ThrowsAsync<DataStoreException>(() => store.ReadCompletionAsync(new(2026, 1, 4), default));
        Assert.That(error!.Message, Does.Contain("week"));
    }

    /// <summary>Verifies the read and acknowledgement for unchecking a completed programme across a year boundary.</summary>
    /// <returns>The completed training workflow.</returns>
    [Test]
    public async Task UncheckingRequiresTheSameProgrammeAndRequestedState()
    {
        const string week = """
            {"status":"ok","weekStart":"2025-12-29","programmes":[{"programmeId":"a","title":"Legs","completed":true}]}
            """;
        const string saved = """{"status":"saved","programmeId":"a","weekStart":"2025-12-29","completed":false}""";
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json(week),
            request => ScriptedHttpHandler.Json(saved.Replace("\"a\"", "\"b\"")),
            request => ScriptedHttpHandler.Json(saved.Replace("false", "true")),
            request => ScriptedHttpHandler.Json("""{"status":"invalid"}"""),
            request => ScriptedHttpHandler.Json("""{"status":"missing"}"""),
            request => ScriptedHttpHandler.Json(saved));
        using var http = new HttpClient(handler);
        var store = new SupabaseTrainingStore(await SignInAsync(http));
        var sunday = new DateOnly(2026, 1, 4);
        var state = await store.ReadCompletionAsync(sunday, default);
        Assert.That(state.Programmes!.Single(), Is.EqualTo(new ProgrammeCompletion("a", "Legs", true)));
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveCompletionAsync("a", sunday, false));
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveCompletionAsync("a", sunday, false));
        Assert.ThrowsAsync<DataStoreException>(() => store.SaveCompletionAsync("a", sunday, false));
        Assert.That((await store.SaveCompletionAsync("a", sunday, false)).Status, Is.EqualTo("missing"));
        Assert.That((await store.SaveCompletionAsync("a", sunday, false)).Completed, Is.False);
        Assert.That(handler.Remaining, Is.Zero);
    }
}
