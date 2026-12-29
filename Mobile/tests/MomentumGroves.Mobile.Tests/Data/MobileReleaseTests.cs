using System.Net;
using System.Text.Json;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public class MobileReleaseTests
{
    private const string AssetUrl = "https://api.github.com/repos/Ravnen707/MomentumGroves/releases/assets/42";
    private const string Repository = "Ravnen707/MomentumGroves";

    /// <summary>Builds a synthetic public APK listing without contacting a release server.</summary>
    /// <param name="tag">Candidate release tag.</param>
    /// <param name="name">Candidate package name.</param>
    /// <param name="duplicate">Whether two APKs compete for the same release.</param>
    /// <returns>The serialized release listing.</returns>
    private static string Listing(string tag, string name, bool duplicate)
    {
        var asset = new { name, id = 42, state = "uploaded", size = 1234, url = AssetUrl, digest = "sha256:" + new string('a', 64) };
        return JsonSerializer.Serialize(new
        {
            tag_name = tag, draft = false, prerelease = false, published_at = "2026-01-01T00:00:00Z",
            assets = duplicate ? new[] { asset, asset } : new[] { asset }
        });
    }

    /// <summary>Checks release identity and permitted redirect handling with an isolated byte response.</summary>
    /// <returns>The completed metadata and package request check.</returns>
    [Test]
    public async Task StablePackageKeepsBuildAndDigestAcrossRedirect()
    {
        var handler = new ScriptedHttpHandler(
            request => ScriptedHttpHandler.Json(Listing("v2.1.3", "MomentumGroves-Public-75.apk", false)),
            request =>
            {
                Assert.That(request.RequestUri!.AbsoluteUri, Is.EqualTo(AssetUrl));
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("https://objects.githubusercontent.com/mobile") }
                };
            },
            request =>
            {
                Assert.That(request.RequestUri!.Host, Is.EqualTo("objects.githubusercontent.com"));
                Assert.That(request.Headers.Authorization, Is.Null);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1234]) };
            });
        using var http = new HttpClient(handler);
        var source = new GitHubUpdateSource();
        var release = await source.CheckAsync(http);
        Assert.That(release!.Build, Is.EqualTo(75));
        Assert.That(release.Version, Is.EqualTo("2.1.3"));
        Assert.That(release.Sha256, Is.EqualTo(new string('A', 64)));
        using var response = await source.OpenAsync(http, release);
        Assert.That(response.Content.Headers.ContentLength, Is.EqualTo(1234));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Rejects unrelated releases and ambiguous or invalid package identities.</summary>
    /// <param name="tag">Published tag.</param>
    /// <param name="name">Asset filename.</param>
    /// <param name="duplicate">Whether another APK is present.</param>
    [TestCase("web-v2.1", "MomentumGroves-Public-75.apk", false)]
    [TestCase("v2.1-beta", "MomentumGroves-Public-75.apk", false)]
    [TestCase("v2.1", "MomentumGroves-Public-0.apk", false)]
    [TestCase("v2.1", "MomentumGroves-Public-9999999999.apk", false)]
    [TestCase("v2.1", "MomentumGroves-Public-75.apk", true)]
    [TestCase("v2.1", "notes.txt", false)]
    public void InvalidListingCannotOfferAnUpdate(string tag, string name, bool duplicate)
    {
        using var http = new HttpClient(new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(Listing(tag, name, duplicate))));
        Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdateSource().CheckAsync(http));
    }

    /// <summary>Distinguishes a public repository with no release from missing or inaccessible metadata.</summary>
    /// <param name="repository">Identity returned by the repository endpoint.</param>
    /// <param name="isPrivate">Whether access is restricted.</param>
    /// <returns>The completed availability check.</returns>
    [TestCase(Repository, false)]
    [TestCase(Repository, true)]
    [TestCase("other/repository", false)]
    public async Task EmptyReleaseHistoryRequiresConfirmedPublicRepository(string repository, bool isPrivate)
    {
        var handler = new ScriptedHttpHandler(request => new HttpResponseMessage(HttpStatusCode.NotFound),
            request => ScriptedHttpHandler.Json(JsonSerializer.Serialize(new { full_name = repository, @private = isPrivate })));
        using var http = new HttpClient(handler);
        var source = new GitHubUpdateSource();
        if (repository == Repository && !isPrivate)
        {
            Assert.That(await source.CheckAsync(http), Is.Null);
        }
        else
        {
            Assert.ThrowsAsync<InvalidDataException>(() => source.CheckAsync(http));
        }

        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks that rejected download locations cannot issue a follow-up request.</summary>
    /// <param name="location">Missing or unsafe redirect address.</param>
    [TestCase(null)]
    [TestCase("https://unrelated.invalid/package")]
    [TestCase("http://objects.githubusercontent.com/package")]
    [TestCase("https://objects.githubusercontent.com:8443/package")]
    [TestCase("https://user@release-assets.githubusercontent.com/package")]
    public void UnexpectedDownloadLocationStopsTheTransfer(string? location)
    {
        var handler = new ScriptedHttpHandler(request => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = location == null ? null : new Uri(location) }
        });
        using var http = new HttpClient(handler);
        var release = new UpdateRelease("2.1", 75, 1234, DateTimeOffset.UnixEpoch, AssetUrl, new string('A', 64));
        var source = new GitHubUpdateSource();
        Assert.ThrowsAsync<InvalidDataException>(() => source.OpenAsync(http, release with { Download = "https://other.invalid/file" }));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        Assert.ThrowsAsync<InvalidDataException>(() => source.OpenAsync(http, release));
        Assert.That(handler.Remaining, Is.Zero);
    }
}
