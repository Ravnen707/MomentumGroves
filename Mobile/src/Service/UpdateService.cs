using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Service;

/// <summary>
/// Coordinates release discovery, bounded downloads and verification for the selected distribution.
/// </summary>
/// <param name="source">Transport and metadata reader registered for this build.</param>
internal sealed class UpdateService(IUpdateSource source)
{
    internal static string Package => Path.Combine(FileSystem.CacheDirectory, "updates", "release.apk");
    internal static int Installed => int.Parse(AppInfo.BuildString);

    /// <summary>
    /// Validates shared metadata before exposing a release to the update screen.
    /// </summary>
    /// <returns>The latest release, or null when no stable release exists.</returns>
    internal async Task<UpdateRelease?> CheckAsync()
    {
        using var client = source.CreateClient();
        UpdateRelease? release;
        try
        {
            release = await source.CheckAsync(client).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid update metadata. Check the published release.", error);
        }

        if (release == null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(release.Version) || release.Build is < 1 or > 2100000000 || release.Released == default ||
            release.Size is <= 0 or > int.MaxValue || release.Sha256?.Length != 64 || !release.Sha256.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("Invalid release details. Check the published release.");
        }

        return release;
    }

    /// <summary>
    /// Streams a newer APK into the updater's private cache with bounded reads and progress reporting.
    /// </summary>
    /// <param name="release">Release to fetch.</param>
    /// <param name="progress">Number of bytes written so far.</param>
    /// <returns>Completion of the download.</returns>
    internal async Task DownloadAsync(UpdateRelease release, IProgress<long> progress)
    {
        if (release.Build <= Installed)
        {
            throw new InvalidDataException("The selected build is no longer newer than the installed app.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Package)!);
        File.Delete(Package);
        using var client = source.CreateClient();
        using var response = await source.OpenAsync(client, release).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength != release.Size)
        {
            throw new InvalidDataException("Unexpected file size. Check for updates again.");
        }

        using var timeout = new CancellationTokenSource();
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var target = File.Create(Package);
        var buffer = new byte[81920];
        long reported = 0;
        while (target.Length < release.Size)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var count = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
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

    /// <summary>
    /// Checks the cached bytes, signed distribution marker and Android package identity off the UI thread.
    /// </summary>
    /// <param name="release">Expected release.</param>
    internal static void Verify(UpdateRelease release)
    {
        using var file = File.OpenRead(Package);
        if (file.Length != release.Size || Convert.ToHexString(SHA256.HashData(file)) != release.Sha256)
        {
            throw new InvalidDataException("File verification failed. Download again.");
        }
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var markers = archive.Entries.Where(entry => entry.FullName == "assets/distribution.txt").ToArray();
        if (markers.Length != 1 || markers[0].Length is < 1 or > 32)
        {
            throw new InvalidDataException("Missing or invalid APK distribution marker.");
        }

#if PRIVATE_UPDATES
        const string expected = "Private";
#else
        const string expected = "Public";
#endif
        using var marker = markers[0].Open();
        Span<byte> bytes = stackalloc byte[33];
        var count = marker.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count != markers[0].Length || System.Text.Encoding.UTF8.GetString(bytes[..count]).Trim() != expected)
        {
            throw new InvalidDataException("The APK belongs to another distribution.");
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
