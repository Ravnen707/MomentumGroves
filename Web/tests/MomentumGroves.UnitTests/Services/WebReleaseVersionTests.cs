using System.Text.Json;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class WebReleaseVersionTests
{
    /// <summary>Checks that discovery and installed assembly identities agree across upgrades.</summary>
    /// <param name="installed">Four-part Windows assembly identity.</param>
    /// <param name="tag">Stable release tag.</param>
    /// <param name="number">Advertised ZIP version.</param>
    /// <param name="newer">Whether the update should be offered.</param>
    [TestCase("1.7.0.0", "web-patch-1.7.1", "1.7.1", true)]
    [TestCase("1.7.9.0", "web-patch-1.7.10", "1.7.10", true)]
    [TestCase("1.7.10.0", "web-patch-1.7.9", "1.7.9", false)]
    [TestCase("1.7.10.0", "web-patch-1.7.10", "1.7.10", false)]
    [TestCase("1.7.10.0", "web-v1.8", "1.8", true)]
    [TestCase("1.7.10.0", "web-v1.7", "1.7", false)]
    public void DiscoveryComparesNumericVersions(string installed, string tag, string number, bool newer)
    {
        var current = WebDistribution.PublicVersion(Version.Parse(installed));
        var release = WebReleaseSource.StableWebRelease(Release(tag, number));
        Assert.That(release, Is.Not.Null);
        Assert.That(release!.Version.ToString(), Is.EqualTo(number));
        Assert.That(release.Version > current, Is.EqualTo(newer));
    }

    /// <summary>Rejects ambiguous aliases, invalid assembly versions and mismatched downloads.</summary>
    /// <param name="tag">Untrusted tag.</param>
    /// <param name="number">Version in the asset filename.</param>
    [TestCase("web-patch-1.7.0", "1.7.0")]
    [TestCase("web-patch-1.7.01", "1.7.01")]
    [TestCase("web-patch-1.7.65535", "1.7.65535")]
    [TestCase("web-patch-1.7.1.1", "1.7.1.1")]
    [TestCase("web-patch-1.7.1", "1.7")]
    [TestCase("web-patch-1.7", "1.7")]
    [TestCase("web-v1.7.1", "1.7.1")]
    public void InvalidReleaseIsRejected(string tag, string number)
    {
        Assert.Throws<InvalidDataException>(() => WebReleaseSource.StableWebRelease(Release(tag, number)));
    }

    /// <summary>Creates stable release metadata without accessing GitHub.</summary>
    /// <param name="tag">Public tag name.</param>
    /// <param name="number">ZIP version.</param>
    /// <returns>One release with a single uploaded asset.</returns>
    private static JsonElement Release(string tag, string number)
    {
        var asset = new
        {
            id = 42,
            size = 100,
            state = "uploaded",
            url = "https://api.github.com/repos/Ravnen707/MomentumGroves/releases/assets/42",
            digest = "sha256:" + new string('a', 64),
            name = $"MomentumGroves-Web-{number}-win-x64.zip"
        };
        return JsonSerializer.SerializeToElement(new
        {
            id = 1,
            draft = false,
            prerelease = false,
            tag_name = tag,
            published_at = "2026-12-24T12:00:00Z",
            assets = new[] { asset }
        });
    }
}
