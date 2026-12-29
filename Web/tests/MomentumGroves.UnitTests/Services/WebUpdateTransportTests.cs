using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class WebUpdateTransportTests : DatabaseServiceTests
{
    private static readonly WebRelease Release = new(new Version(2, 1), 42, 3,
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");

    /// <summary>Checks that rejected redirects cannot trigger a second request or write any bytes.</summary>
    /// <param name="location">Missing or disallowed redirect destination.</param>
    /// <returns>The rejected redirect check.</returns>
    [TestCase(null)]
    [TestCase("/asset")]
    [TestCase("http://objects.githubusercontent.com/asset")]
    [TestCase("https://objects.githubusercontent.com:8080/asset")]
    [TestCase("https://user@objects.githubusercontent.com/asset")]
    [TestCase("https://unrelated.invalid/asset")]
    public async Task InvalidRedirectStopsBeforeWriting(string? location)
    {
        var http = new TestHttp(request => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = location is null ? null : new Uri(location, UriKind.RelativeOrAbsolute) }
        });
        using var source = new WebReleaseSource(http);
        using var file = File.Create(DataPath("asset"));
        await Assert.ThrowsAsync<InvalidDataException>(() => source.DownloadAsync(Release, file, AssertNoProgress, default));
        Assert.That(file.Length, Is.Zero);
        Assert.That(http.Requests, Has.Count.EqualTo(1));
    }

    /// <summary>Fails if a rejected request reports successful byte transfer.</summary>
    /// <param name="percentage">Unexpected download progress.</param>
    private static void AssertNoProgress(int percentage)
    {
        Assert.Fail($"Unexpected progress of {percentage}%");
    }

    /// <summary>Checks the redirect limit and successful digest verification of the known SHA-256 vector abc.</summary>
    /// <param name="redirects">Number of redirects before a complete payload.</param>
    /// <returns>The completed transfer check.</returns>
    [TestCase(0)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task OnlyBoundedRedirectsCanCompleteDownload(int redirects)
    {
        var count = 0;
        var http = new TestHttp(request => count++ < redirects
            ? new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
            {
                Headers = { Location = new Uri("https://release-assets.githubusercontent.com/asset") }
            }
            : TestHttp.Response("abc"));
        using var source = new WebReleaseSource(http);
        await using var file = File.Create(DataPath("asset"));
        var progress = new List<int>();
        if (redirects > 4)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => source.DownloadAsync(Release, file, progress.Add, default));
            Assert.That(http.Requests, Has.Count.EqualTo(5));
            Assert.That(progress, Is.Empty);
            return;
        }

        await source.DownloadAsync(Release, file, progress.Add, default);
        Assert.That(progress.Last(), Is.EqualTo(100));
        Assert.That(file.Length, Is.EqualTo(3));
        Assert.That(http.Requests.First().Uri.AbsolutePath, Does.EndWith("/releases/assets/42"));
        Assert.That(http.Requests.Select(request => request.Headers["Accept"]), Is.All.EqualTo("application/octet-stream"));
    }

    /// <summary>Rejects partial responses, mismatched lengths and same-length corrupt payloads.</summary>
    /// <param name="status">HTTP response code.</param>
    /// <param name="body">Synthetic payload.</param>
    /// <param name="declared">Optional explicit byte count.</param>
    /// <returns>The failed transfer check.</returns>
    [TestCase(206, "abc", 3)]
    [TestCase(200, "ab", 2)]
    [TestCase(200, "ab", 3)]
    [TestCase(200, "abcd", 3)]
    [TestCase(200, "abd", 3)]
    public async Task InvalidTransferCannotBeAccepted(int status, string body, int declared)
    {
        using var source = new WebReleaseSource(new TestHttp(request =>
        {
            var response = TestHttp.Response(body, (HttpStatusCode)status);
            response.Content.Headers.ContentLength = declared;
            return response;
        }));
        using var file = File.Create(DataPath("asset"));
        var progress = new List<int>();
        await Assert.ThrowsAsync<InvalidDataException>(() => source.DownloadAsync(Release, file, progress.Add, default));
        Assert.That(progress, Is.All.LessThanOrEqualTo(100));
    }

    /// <summary>Checks idle command validation, completed checks, safe diagnostics and rate limiting.</summary>
    /// <param name="status">Synthetic release feed response status.</param>
    /// <param name="body">Response data.</param>
    /// <param name="state">Expected final update state.</param>
    /// <param name="message">Expected user-facing outcome.</param>
    /// <returns>The completed isolated check without application startup or installation.</returns>
    [TestCase(200, "[]", "current", "up to date")]
    [TestCase(200, "invalid", "idle", "Invalid metadata")]
    [TestCase(403, "private", "idle", "request limit")]
    [TestCase(429, "private", "idle", "request limit")]
    [TestCase(503, "private", "idle", "Connection")]
    public async Task CheckReportsOutcomeAndLimitsRepeatedRequests(int status, string body, string state, string message)
    {
        using var host = new HostBuilder().Build();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var http = new TestHttp(request => TestHttp.Response(body, (HttpStatusCode)status));
        using var source = new WebReleaseSource(http);
        var updates = new WebUpdateService(source, new WebInstaller(), lifetime, Environment);
        Assert.That(updates.Snapshot().State, Is.EqualTo("idle"));
        Assert.That(updates.Start("install", "2.1"), Is.False);
        Assert.That(updates.Start("download", "2.1"), Is.False);
        Assert.That(updates.Start("check", null), Is.True);
        await updates.CloseAsync();
        var result = updates.Snapshot();
        Assert.That(result.State, Is.EqualTo(state));
        Assert.That(result.Message, Does.Contain(message).And.Not.Contain("private"));
        Assert.That(result.Available, Is.Null);
        Assert.That(updates.Start("check", null), Is.False);
        Assert.That(updates.Snapshot().Message, Does.Contain("wait"));
        Assert.That(http.Requests, Has.Count.EqualTo(1));
        Assert.That(lifetime.ApplicationStopping.IsCancellationRequested, Is.False);
    }
}
