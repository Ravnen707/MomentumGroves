using System.Buffers;

namespace MomentumGroves.Mobile.Data;

internal static class TrainingImageFile
{
    private const int MaxBytes = 8_000_000;
    private const int BufferSize = 32 * 1024;

    /// <summary>
    /// Validates and stages a training image before replacing the cached file.
    /// </summary>
    /// <param name="content">The downloaded image content.</param>
    /// <param name="mediaType">The expected image format.</param>
    /// <param name="path">The destination cache path.</param>
    /// <param name="token">Cancels the download before the cache entry is replaced.</param>
    /// <returns>True if the image was stored, or false for an invalid header or excessive size.</returns>
    public static async Task<bool> SaveAsync(HttpContent content, string mediaType, string path,
        CancellationToken token)
    {
        if (content.Headers.ContentLength > MaxBytes)
        {
            return false;
        }

        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var headerSize = mediaType switch { "image/jpeg" => 3, "image/png" => 8, "image/webp" => 12, _ => 0 };
        var header = new byte[headerSize];
        if (headerSize == 0 || await input.ReadAtLeastAsync(header, headerSize, false, token)
                .ConfigureAwait(false) < headerSize || !HasImageHeader(header, mediaType))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, useAsync: true))
            {
                await output.WriteAsync(header, token).ConfigureAwait(false);
                var written = headerSize;
                int count;
                while ((count = await input.ReadAsync(buffer.AsMemory(0, BufferSize), token)
                           .ConfigureAwait(false)) > 0)
                {
                    if (count > MaxBytes - written)
                    {
                        return false;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    written += count;
                }
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine($"Training image cleanup failed: {exception.GetType().Name}");
            }
        }
    }

    private static bool HasImageHeader(ReadOnlySpan<byte> bytes, string mediaType) => mediaType switch
    {
        "image/jpeg" => bytes is [0xff, 0xd8, 0xff],
        "image/png" => bytes is [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a],
        "image/webp" => bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8),
        _ => false
    };
}