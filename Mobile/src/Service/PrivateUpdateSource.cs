using System.Text.Json;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Service;

/// <summary>Reads the provisioned, certificate-pinned LAN feed.</summary>
internal sealed class PrivateUpdateSource : IUpdateSource
{
    /// <summary>
    /// Loads the embedded LAN origin and mandatory certificate fingerprint.
    /// </summary>
    /// <returns>A pinned client with redirects disabled.</returns>
    public HttpClient CreateClient()
    {
        using var resource = typeof(PrivateUpdateSource).Assembly.GetManifestResourceStream("update.endpoint")
            ?? throw new InvalidDataException("Update server not configured. Install a configured build via ADB.");
        using var reader = new StreamReader(resource);
        var parts = reader.ReadToEnd().Trim().Split('|');
        if (parts.Length != 2 || !Uri.TryCreate(parts[0], UriKind.Absolute, out var address) ||
            address.Scheme != "https" || parts[1].Length != 64 || !parts[1].All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Invalid update server configuration.");
        }

        var client = SyncService.CreateClient(address, parts[1], TimeSpan.FromSeconds(15));
        client.MaxResponseContentBufferSize = 16384;
        return client;
    }

    /// <summary>
    /// Reads the LAN manifest and restricts downloads to its content-addressed filename.
    /// </summary>
    /// <param name="client">Pinned LAN client.</param>
    /// <returns>The advertised Private release.</returns>
    public async Task<UpdateRelease?> CheckAsync(HttpClient client)
    {
        var json = await client.GetStringAsync("latest.json").ConfigureAwait(false);
        var release = JsonSerializer.Deserialize(json, UpdateJsonContext.Default.UpdateRelease);
        if (release == null || release.Download != release.Sha256 + ".apk")
        {
            throw new InvalidDataException("Invalid release details. Republish on the PC.");
        }

        return release;
    }

    /// <summary>
    /// Requests the hash-named APK from the same pinned origin.
    /// </summary>
    /// <param name="client">Pinned LAN client.</param>
    /// <param name="release">Validated LAN metadata.</param>
    /// <returns>The streaming APK response.</returns>
    public Task<HttpResponseMessage> OpenAsync(HttpClient client, UpdateRelease release)
    {
        return client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead);
    }
}
