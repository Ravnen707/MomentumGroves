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
        Assert.That(handler.RpcBodies, Has.Count.EqualTo(6));
        foreach (var body in handler.RpcBodies)
        {
            using var request = System.Text.Json.JsonDocument.Parse(body);
            Assert.That(request.RootElement.GetProperty("selected_date").GetString(), Is.EqualTo("2026-01-04"));
        }

        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks rejected references before the image client can access storage or issue a download.</summary>
    /// <param name="reference">Invalid or non-gallery reference.</param>
    /// <returns>The completed reference validation check.</returns>
    [TestCase("/TrainingImages/")]
    [TestCase("/TrainingImages/folder%2Fimage.png")]
    [TestCase("/TrainingImages/folder%5Cimage.png")]
    [TestCase("/TrainingImages/name%00.jpg")]
    [TestCase("/TrainingImages/name.svg")]
    [TestCase("/TrainingImages/name%3Ffile.png")]
    [TestCase("/TrainingImages/name%23file.png")]
    [TestCase("/TrainingImages/name%3Afile.png")]
    public async Task InvalidImageReferenceDoesNotDownload(string reference)
    {
        using var files = new TemporaryAppFiles();
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => ScriptedHttpHandler.Json("unexpected"));
        using var http = new HttpClient(handler);
        var cache = new SupabaseTrainingImageCache(Config, await SignInAsync(http), http, files.CacheDirectory);
        Assert.That(await cache.GetAsync(reference, default), Is.Null);
        Assert.That(handler.Remaining, Is.EqualTo(1));
        Assert.That(Directory.EnumerateFiles(files.CacheDirectory, "*", SearchOption.AllDirectories), Is.Empty);
    }

    /// <summary>Checks that failed image downloads do not poison a later retry or cross account boundaries.</summary>
    /// <param name="failure">Initial transport or response failure.</param>
    /// <returns>The completed retry and account isolation check.</returns>
    [TestCase("transport")]
    [TestCase("timeout")]
    [TestCase("media")]
    [TestCase("truncated")]
    public async Task FailedImageDownloadCanRecoverForOriginalAccount(string failure)
    {
        using var files = new TemporaryAppFiles();
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(SignedIn),
            request => failure switch
            {
                "transport" => throw new HttpRequestException("offline"),
                "timeout" => throw new OperationCanceledException(),
                "media" => ScriptedHttpHandler.Json("{}"),
                _ => PngResponse([137, 80])
            },
            request => PngResponse(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j6yQAAAAASUVORK5CYII=")),
            request => new HttpResponseMessage(System.Net.HttpStatusCode.NoContent),
            request => ScriptedHttpHandler.Json(SignedIn.Replace("11111111-", "22222222-").Replace("owner@", "other@")),
            request => new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
        using var http = new HttpClient(handler);
        var session = await SignInAsync(http);
        var cache = new SupabaseTrainingImageCache(Config, session, http, files.CacheDirectory);
        const string reference = "/TrainingImages/press.png";
        Assert.That(await cache.GetAsync(reference, default), Is.Null);
        Assert.That(Directory.EnumerateFiles(files.CacheDirectory, "*", SearchOption.AllDirectories), Is.Empty);
        var first = await cache.GetAsync(reference, default);
        Assert.That(File.Exists(first), Is.True);
        await session.SignOutAsync();
        Assert.That(await cache.GetAsync(reference, default), Is.Null);
        await session.SignInAsync("other@example.invalid", "fake-password");
        Assert.That(await cache.GetAsync(reference, default), Is.Null);
        Assert.That(handler.Remaining, Is.Zero);
        Assert.That(File.Exists(first), Is.True);
    }

    /// <summary>Creates a synthetic image response with a declared PNG content type.</summary>
    /// <param name="bytes">Image payload supplied by the scenario.</param>
    /// <returns>The disposable HTTP response.</returns>
    private static HttpResponseMessage PngResponse(byte[] bytes)
    {
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        return response;
    }

    /// <summary>Protects the previous image when validation or streamed size checks fail.</summary>
    /// <param name="format">Declared image type.</param>
    /// <param name="header">Synthetic bytes encoded as hexadecimal.</param>
    /// <param name="length">Payload size for testing the eight million byte boundary.</param>
    /// <param name="expected">Whether the signature and length are supported.</param>
    /// <returns>The completed replacement and staging cleanup check.</returns>
    [TestCase("image/jpeg", "FFD8FF", 8000000, true)]
    [TestCase("image/jpeg", "FFD8FF", 8000001, false)]
    [TestCase("image/jpeg", "FFD800", 3, false)]
    [TestCase("image/webp", "524946460400000057454250", 12, true)]
    [TestCase("image/webp", "524946460400000057415645", 12, false)]
    [TestCase("image/webp", "000000000400000057454250", 12, false)]
    [TestCase("image/png", "89504E470D0A1A00", 8, false)]
    [TestCase("text/plain", "FFD8FF", 3, false)]
    public async Task CacheReplacementRequiresSupportedHeaderAndBoundedLength(string format, string header, int length, bool expected)
    {
        using var files = new TemporaryAppFiles();
        var path = Path.Combine(files.CacheDirectory, "previous");
        await File.WriteAllTextAsync(path, "previous image");
        var bytes = new byte[length];
        Convert.FromHexString(header).CopyTo(bytes, 0);
        using var content = new ByteArrayContent(bytes);
        if (length > 8000000)
        {
            Assert.That(await TrainingImageFile.SaveAsync(content, format, path, default), Is.False);
            content.Headers.ContentLength = 100;
        }

        Assert.That(await TrainingImageFile.SaveAsync(content, format, path, default), Is.EqualTo(expected));
        if (expected)
        {
            Assert.That((await File.ReadAllBytesAsync(path)).AsSpan().SequenceEqual(bytes), Is.True);
        }
        else
        {
            Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo("previous image"));
        }

        Assert.That(Directory.EnumerateFiles(files.CacheDirectory), Is.EqualTo(new[] { path }));
    }
}
