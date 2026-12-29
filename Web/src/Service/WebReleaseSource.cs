using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

internal sealed class WebReleaseSource : IDisposable
{
    private const string Releases = "https://api.github.com/repos/Ravnen707/MomentumGroves/releases";
    private const string Assets = Releases + "/assets/";

    private readonly HttpClient _client;

    /// <summary>Keeps release requests anonymous and requires explicit redirect validation.</summary>
    public WebReleaseSource() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
    }

    /// <summary>Creates a dedicated client that owns the supplied single-hop HTTP transport.</summary>
    /// <param name="transport">Anonymous transport with automatic redirects disabled.</param>
    public WebReleaseSource(HttpMessageHandler transport)
    {
        _client = new HttpClient(transport)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 8 * 1024 * 1024,
            DefaultRequestHeaders = { { "User-Agent", "MomentumGroves-Web" } }
        };
    }

    /// <summary>
    /// Scans bounded pages without trusting pagination URLs or repository release order.
    /// </summary>
    /// <param name="token">Deadline for the complete check.</param>
    /// <returns>The highest unique stable Web release, or null for an empty Web history.</returns>
    internal async Task<WebRelease?> LatestAsync(CancellationToken token)
    {
        var versions = new HashSet<Version>();
        WebRelease? latest = null;
        for (var page = 1; page <= 100; page++)
        {
            using var response = await _client.GetAsync($"{Releases}?per_page=100&page={page}", token);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token),
                new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
            var items = document.RootElement;
            foreach (var item in items.EnumerateArray())
            {
                var release = StableWebRelease(item);
                if (release is null)
                {
                    continue;
                }

                if (!versions.Add(release.Version))
                {
                    throw new InvalidDataException();
                }

                if (latest is null || latest.Version < release.Version)
                {
                    latest = release;
                }
            }

            if (items.GetArrayLength() < 100)
            {
                return latest;
            }
        }

        throw new InvalidDataException();
    }

    /// <summary>
    /// Binds a canonical Web tag to its single uploaded x64 asset and GitHub digest.
    /// </summary>
    /// <param name="item">Stable GitHub release metadata.</param>
    /// <param name="number">Version suffix on the Web tag.</param>
    /// <returns>Validated download coordinates.</returns>
    private static WebRelease Parse(JsonElement item, string number)
    {
        if (!WebDistribution.TryReleaseVersion(number, out var version) ||
            item.GetProperty("id").GetInt64() <= 0 ||
            !item.GetProperty("published_at").TryGetDateTimeOffset(out _) ||
            item.GetProperty("assets").GetArrayLength() != 1)
        {
            throw new InvalidDataException();
        }

        var asset = item.GetProperty("assets")[0];
        var id = asset.GetProperty("id").GetInt64();
        var size = asset.GetProperty("size").GetInt64();
        var digest = asset.GetProperty("digest").GetString();
        if (id <= 0 || size is <= 0 or > 536870912 || asset.GetProperty("url").GetString() != Assets + id ||
            asset.GetProperty("state").GetString() != "uploaded" || digest is null ||
            !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z") ||
            asset.GetProperty("name").GetString() != $"MomentumGroves-Web-{number}-win-x64.zip")
        {
            throw new InvalidDataException();
        }

        return new WebRelease(version, id, size, digest[7..]);
    }

    /// <summary>
    /// Streams an anonymous asset into a private file with strict size and redirect limits.
    /// </summary>
    /// <param name="release">Coordinates obtained from GitHub.</param>
    /// <param name="file">Empty staging stream retained through extraction.</param>
    /// <param name="progress">Percentage callback for Admin.</param>
    /// <param name="token">Transfer cancellation and deadline.</param>
    /// <returns>A task completed after verification of the full payload.</returns>
    internal async Task DownloadAsync(WebRelease release, FileStream file, Action<int> progress,
        CancellationToken token)
    {
        var uri = new Uri(Assets + release.AssetId);
        for (var redirects = 0; redirects <= 4; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                uri = response.Headers.Location ?? throw new InvalidDataException();
                if (!uri.IsAbsoluteUri || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    uri.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                {
                    throw new InvalidDataException();
                }

                continue;
            }

            await SaveVerifiedAssetAsync(response, release, file, progress, token);

            return;
        }

        throw new InvalidDataException();
    }

    /// <summary>
    /// Filters draft, prerelease and non-Web records before parsing the asset.
    /// </summary>
    /// <param name="item">The release metadata.</param>
    /// <returns>The verified release metadata or null for an unrelated release.</returns>
    public static WebRelease? StableWebRelease(JsonElement item)
    {
        if (item.GetProperty("draft").GetBoolean() || item.GetProperty("prerelease").GetBoolean())
        {
            return null;
        }

        var tag = item.GetProperty("tag_name").GetString() ?? throw new InvalidDataException();
        const string patchPrefix = "web-patch-";
        const string regularPrefix = "web-v";
        var patch = tag.StartsWith(patchPrefix, StringComparison.Ordinal);
        if (!patch && !tag.StartsWith(regularPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = patch ? patchPrefix : regularPrefix;
        var release = Parse(item, tag[prefix.Length..]);
        if (patch != (release.Version.Build > 0))
        {
            throw new InvalidDataException();
        }

        return release;
    }

    /// <summary>
    /// Streams the final response into the staging file and checks the declared length and digest.
    /// </summary>
    /// <param name="response">The final HTTP response.</param>
    /// <param name="release">The expected release metadata.</param>
    /// <param name="file">The staging archive.</param>
    /// <param name="progress">The download progress callback.</param>
    /// <param name="token">The download deadline.</param>
    /// <returns>The copy and verification task.</returns>
    private static async Task SaveVerifiedAssetAsync(HttpResponseMessage response, WebRelease release, FileStream file,
        Action<int> progress, CancellationToken token)
    {
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK ||
            response.Content.Headers.ContentLength is long length && length != release.Size)
        {
            throw new InvalidDataException();
        }

        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (file.Position + count > release.Size)
            {
                throw new InvalidDataException();
            }

            await file.WriteAsync(buffer.AsMemory(0, count), token);
            progress((int)(file.Position * 100 / release.Size));
        }

        file.Position = 0;
        if (file.Length != release.Size || !CryptographicOperations.FixedTimeEquals(
                await SHA256.HashDataAsync(file, token), Convert.FromHexString(release.Digest)))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Releases the dedicated anonymous GitHub connection pool.
    /// </summary>
    public void Dispose()
    {
        _client.Dispose();
    }
}
