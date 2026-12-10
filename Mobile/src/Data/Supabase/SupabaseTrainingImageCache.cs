using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.Data.Supabase;

internal sealed class SupabaseTrainingImageCache(
    SupabaseConfiguration configuration,
    SupabaseSessionService session,
    HttpClient http,
    string cacheRoot) : ITrainingImageCache
{
    private const string ReferencePrefix = "/TrainingImages/";
    private const string Bucket = "momentum-training-images";
    private readonly SemaphoreSlim _downloads = new(3, 3);

    public async Task<string?> GetAsync(string reference, CancellationToken token)
    {
        if (ObjectName(reference) is not { } name)
            return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var requestToken = timeout.Token;
        try
        {
            var identity = await session.GetImageSessionAsync(requestToken).ConfigureAwait(false);
            var scope = Hash($"{configuration.Url}/{identity.Account}");
            var directory = Path.Combine(cacheRoot, "supabase-training-images", scope);
            var path = Path.Combine(directory, Hash(name) + Path.GetExtension(name).ToLowerInvariant());
            if (File.Exists(path))
                return path;

            await _downloads.WaitAsync(requestToken).ConfigureAwait(false);
            try
            {
                return File.Exists(path) || await TryDownloadAsync(name, path, identity.Token, requestToken)
                    .ConfigureAwait(false)
                    ? path
                    : null;
            }
            finally
            {
                _downloads.Release();
            }
        }
        catch (DataStoreException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<bool> TryDownloadAsync(string name, string path, string accessToken, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{configuration.Url}/storage/v1/object/authenticated/{Bucket}/{Uri.EscapeDataString(name)}");
            request.Headers.Add("apikey", configuration.Key);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || mediaType is not ("image/jpeg" or "image/png" or "image/webp"))
                return false;

            return await TrainingImageFile.SaveAsync(response.Content, mediaType, path, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or
                                              UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? ObjectName(string reference)
    {
        if (!reference.StartsWith(ReferencePrefix, StringComparison.Ordinal))
            return null;
        var name = Uri.UnescapeDataString(reference[ReferencePrefix.Length..]);
        return name.Length is > 0 and <= 255 && name.IndexOfAny(['/', '\\', '?', '#', ':']) == -1 &&
               !name.Any(char.IsControl) &&
               Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp"
            ? name
            : null;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}