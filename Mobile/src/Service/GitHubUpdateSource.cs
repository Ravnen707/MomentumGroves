using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Service;

/// <summary>Resolves stable, anonymous GitHub Releases.</summary>
internal sealed class GitHubUpdateSource
{
    private const string Repository = "Ravnen707/MomentumGroves";
    private const string Api = "https://api.github.com/repos/" + Repository;
    private const string Assets = Api + "/releases/assets/";
    private const int MaxRedirects = 4;

    /// <summary>
    /// Creates an anonymous client with bounded metadata and explicit redirect handling.
    /// </summary>
    /// <returns>A client using normal HTTPS certificate validation.</returns>
    public HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 1024 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MomentumGroves-Mobile/1.0");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
        return client;
    }

    /// <summary>
    /// Checks the latest stable release and confirms repository visibility before treating a 404 as an empty feed.
    /// </summary>
    /// <param name="client">Anonymous GitHub client.</param>
    /// <returns>Validated release metadata or null for a visible repository without a stable release.</returns>
    public async Task<UpdateRelease?> CheckAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.GetAsync(Api + "/releases/latest").ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            using var repository = await client.GetAsync(Api).ConfigureAwait(false);
            using var details = await ReadMetadataAsync(repository).ConfigureAwait(false);
            if (!string.Equals(details.RootElement.GetProperty("full_name").GetString(), Repository, StringComparison.OrdinalIgnoreCase) ||
                details.RootElement.GetProperty("private").GetBoolean())
            {
                throw new InvalidDataException("The public update repository is unavailable.");
            }

            return null;
        }

        using var document = await ReadMetadataAsync(response).ConfigureAwait(false);
        return ParseRelease(document.RootElement);
    }

    /// <summary>
    /// Rejects inaccessible repositories and malformed or ambiguous JSON before reading release fields.
    /// </summary>
    /// <param name="response">Buffered GitHub API response.</param>
    /// <returns>A JSON document owned by the caller.</returns>
    private static async Task<JsonDocument> ReadMetadataAsync(HttpResponseMessage response)
    {
        EnsureSuccess(response);
        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
    }

    /// <summary>
    /// Reads the display version from the tag and the Android build independently from the unique Public APK name.
    /// </summary>
    /// <param name="release">Published GitHub release object.</param>
    /// <returns>The APK asset API URL, version, publication time, size and digest.</returns>
    private static UpdateRelease ParseRelease(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            tag is not { Length: > 1 and <= 65 } || !Regex.IsMatch(tag, @"\Av[0-9]+(?:\.[0-9]+){1,3}\z"))
        {
            throw new InvalidDataException("Expected a published stable release with a numeric version tag.");
        }

        var published = release.GetProperty("published_at").GetDateTimeOffset();
        UpdateRelease? result = null;
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name == null || !name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = Regex.Match(name, @"\AMomentumGroves-Public-([1-9][0-9]{0,9})\.apk\z");
            if (result != null || !match.Success || asset.GetProperty("state").GetString() != "uploaded" ||
                !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var build))
            {
                throw new InvalidDataException("Expected exactly one uploaded MomentumGroves Public APK.");
            }

            var digest = asset.GetProperty("digest").GetString();
            var url = asset.GetProperty("url").GetString();
            var id = asset.GetProperty("id").GetInt64();
            if (digest == null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || id <= 0 ||
                url != Assets + id.ToString(CultureInfo.InvariantCulture))
            {
                throw new InvalidDataException("Invalid GitHub asset URL or missing SHA-256 digest.");
            }

            result = new UpdateRelease(tag[1..], build, asset.GetProperty("size").GetInt64(), published, url, digest[7..].ToUpperInvariant());
        }

        return result ?? throw new InvalidDataException("The latest release has no Public Android APK.");
    }

    /// <summary>
    /// Streams the selected asset through GitHub's binary API and follows only HTTPS release storage redirects.
    /// </summary>
    /// <param name="client">Anonymous client with automatic redirects disabled.</param>
    /// <param name="release">Validated GitHub asset metadata.</param>
    /// <returns>The final unbuffered response owned by the download service.</returns>
    public async Task<HttpResponseMessage> OpenAsync(HttpClient client, UpdateRelease release)
    {
        if (!release.Download.StartsWith(Assets, StringComparison.Ordinal) ||
            !long.TryParse(release.Download.AsSpan(Assets.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            throw new InvalidDataException("Invalid GitHub download location.");
        }

        var uri = new Uri(Assets + id.ToString(CultureInfo.InvariantCulture));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/octet-stream");
        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return response;
            }

            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                {
                    EnsureSuccess(response);
                }

                if (response.Headers.Location is not { } location ||
                    !Uri.TryCreate(uri, location, out uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
                    uri.UserInfo.Length != 0 || uri.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                {
                    throw new InvalidDataException("Unexpected GitHub download redirect.");
                }
            }
        }

        throw new InvalidDataException("Unexpected GitHub download redirect.");
    }

    /// <summary>
    /// Maps API limits and access failures to actionable messages without exposing signed download URLs.
    /// </summary>
    /// <param name="response">GitHub API or asset response.</param>
    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden &&
            (response.Headers.RetryAfter != null || response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0")))
        {
            throw new InvalidDataException("GitHub rate limit reached. Try again later.");
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
        {
            throw new InvalidDataException("GitHub repository or asset inaccessible. Check access or retry later.");
        }

        throw new HttpRequestException("GitHub request failed.", null, response.StatusCode);
    }
}
