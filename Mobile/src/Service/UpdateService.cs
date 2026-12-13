using System.Security.Cryptography;
using System.Text.Json;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Service;

internal sealed class UpdateService
{
    internal static string Package => Path.Combine(FileSystem.CacheDirectory, "updates", "release.apk");
    internal static int Installed => int.Parse(AppInfo.BuildString);

#if PRIVATE_UPDATES
    internal static bool Configured => true;
#else
    internal static bool Configured => false;
#endif

    /// <summary>Loads the provisioned origin and mandatory certificate pin.</summary>
    /// <returns>A dedicated client independent of PC sync settings.</returns>
    private static HttpClient Connect()
    {
#if PRIVATE_UPDATES
        using var resource = typeof(UpdateService).Assembly.GetManifestResourceStream("update.endpoint")
            ?? throw new InvalidDataException("Update server not configured. Install a configured build via ADB.");
        using var reader = new StreamReader(resource);
        var parts = reader.ReadToEnd().Trim().Split('|');
        if (parts.Length != 2 || !Uri.TryCreate(parts[0], UriKind.Absolute, out var address) ||
            address.Scheme != "https" || parts[1].Length != 64 || !parts[1].All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Invalid update server configuration.");
        }
        return SyncService.CreateClient(address, parts[1], TimeSpan.FromSeconds(15));
#else
        throw new InvalidOperationException("No update source is configured.");
#endif
    }

    /// <summary>Validates release metadata before exposing it to Settings.</summary>
    /// <returns>The latest published release.</returns>
    internal async Task<UpdateRelease> CheckAsync()
    {
        using var client = Connect();
        client.MaxResponseContentBufferSize = 16384;
        var json = await client.GetStringAsync("latest.json").ConfigureAwait(false);
        var release = JsonSerializer.Deserialize(json, UpdateJsonContext.Default.UpdateRelease);
        if (release == null || string.IsNullOrWhiteSpace(release.Version) || release.Build < 1 || release.Released == default ||
            release.Size is <= 0 or > int.MaxValue || release.Sha256?.Length != 64 || !release.Sha256.All(Uri.IsHexDigit) ||
            release.Download != release.Sha256 + ".apk")
        {
            throw new InvalidDataException("Invalid release details. Republish on the PC.");
        }
        return release;
    }

    /// <summary>Streams a bounded response to the private update cache.</summary>
    /// <param name="release">Release to fetch.</param>
    /// <param name="progress">Number of bytes written so far.</param>
    /// <returns>Completion of the download.</returns>
    internal async Task DownloadAsync(UpdateRelease release, IProgress<long> progress)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Package)!);
        File.Delete(Package);
        using var client = Connect();
        using var response = await client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength != release.Size)
        {
            throw new InvalidDataException("Unexpected file size. Check for updates again.");
        }

        using var timeout = new CancellationTokenSource();
        using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var target = File.Create(Package);
        var buffer = new byte[81920];
        long reported = 0;
        while (target.Length < release.Size)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (count == 0 || target.Length + count > release.Size)
            {
                throw new InvalidDataException("Download interrupted. Try again.");
            }
            await target.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
            if (target.Length - reported >= release.Size / 100 || target.Length == release.Size)
            {
                reported = target.Length;
                progress.Report(reported);
            }
        }
    }

    /// <summary>Checks the cached bytes and Android package identity off the UI thread.</summary>
    /// <param name="release">Expected release.</param>
    internal static void Verify(UpdateRelease release)
    {
        using var file = File.OpenRead(Package);
        if (file.Length != release.Size || Convert.ToHexString(SHA256.HashData(file)) != release.Sha256)
        {
            throw new InvalidDataException("File verification failed. Download again.");
        }
        UpdateInstaller.Verify(Package, release);
    }

    /// <summary>Discards only this updater's temporary file.</summary>
    internal static void Cleanup()
    {
        try
        {
            File.Delete(Package);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(error.Message);
        }
    }
}
