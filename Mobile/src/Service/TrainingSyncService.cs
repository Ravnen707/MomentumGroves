using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MomentumGroves.Mobile.Data;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Service;

public sealed class TrainingSyncService : ITrainingStore
{
    private readonly SyncService _connection;
    private readonly IFileSystem _files;

    /// <summary>Uses the private application directories for standalone training progress.</summary>
    /// <param name="connection">User-configured PC connection.</param>
    public TrainingSyncService(SyncService connection) : this(connection, FileSystem.Current)
    {
    }

    /// <summary>Scopes training history and cached images to the supplied device storage.</summary>
    /// <param name="connection">User-configured PC connection.</param>
    /// <param name="files">Application data and cache directories.</param>
    public TrainingSyncService(SyncService connection, IFileSystem files)
    {
        _connection = connection;
        _files = files;
    }

    private readonly SemaphoreSlim _storageGate = new(1, 1);
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly SemaphoreSlim _imageGate = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record WeightResult(Guid ChangeId, string Status);

    private sealed record ServerResult(Programmes Programmes, List<WeightResult> Results);

    internal string CacheAddress => _connection.Address;
    public bool IsConfigured => SyncService.IsHttpsAddress(_connection.Address);
    public bool UsesPrivateCertificate => _connection.CertificateFingerprint.Length > 0;
    public Uri EditorAddress => new(new Uri(_connection.Address), "/Training/Phone");

    public async Task<TrainingState> ReadAsync(CancellationToken token = default)
    {
        if (!IsConfigured)
            return new(null, []);

        await _storageGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ReadFileAsync(CachePath(_connection.Address), token).ConfigureAwait(false);
        }
        finally
        {
            _storageGate.Release();
        }
    }

    public async Task<WeightSave> SaveWeightAsync(string exerciseId, decimal kg, decimal baseline)
    {
        var path = CachePath(_connection.Address);
        await _storageGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var state = await ReadFileAsync(path).ConfigureAwait(false);
            var exercise = state.Programmes?.Groups.SelectMany(group => group.Programmes)
                .SelectMany(programme => programme.Exercises)
                .FirstOrDefault(exercise => exercise.Id == exerciseId && exercise.Type != "cardio");
            if (exercise is null)
                throw new InvalidOperationException("This exercise is no longer in the saved programme.");
            var pending = state.Pending.Find(edit => edit.ExerciseId == exerciseId);
            var original = pending is { Status: null } ? pending.BaseKg : baseline;
            state.Pending.RemoveAll(edit => edit.ExerciseId == exerciseId);
            // Also record a revert while an earlier edit may still be in flight.
            var queueEdit = kg != original || pending is { Status: null };
            if (queueEdit)
                state.Pending.Add(new(Guid.NewGuid(), exerciseId, original, kg));
            if (queueEdit || pending is not null)
                await WriteFileAsync(path, state).ConfigureAwait(false);
            return new(queueEdit ? kg : exercise.Kg, state.Pending, exercise.Kg);
        }
        finally
        {
            _storageGate.Release();
        }
    }

    public async Task<IReadOnlyList<WeightEdit>> DiscardConflictsAsync()
    {
        var path = CachePath(_connection.Address);
        await _storageGate.WaitAsync();
        try
        {
            var state = await ReadFileAsync(path).ConfigureAwait(false);
            if (state.Pending.RemoveAll(edit => edit.Status is not null) > 0)
                await WriteFileAsync(path, state).ConfigureAwait(false);
            return state.Pending;
        }
        finally
        {
            _storageGate.Release();
        }
    }

    /// <summary>
    /// Synchronizes pending weights and caches optional images for the updated programme.
    /// </summary>
    /// <param name="token">Cancels reads, image downloads and subsequent batches.</param>
    /// <returns>The number of local edits that need review.</returns>
    public async Task<int> SyncAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var client = _connection.CreateClient(TimeSpan.FromSeconds(12));
        while (await SyncBatchAsync(client, token))
        {
            // The API accepts up to 100 queued edits per request.
        }

        var state = await ReadAsync(token);
        if (state.Programmes is not null)
        {
            using var download = CancellationTokenSource.CreateLinkedTokenSource(token);
            download.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                await CacheImagesAsync(client, state.Programmes, download.Token);
            }
            catch (OperationCanceledException) when (download.IsCancellationRequested && !token.IsCancellationRequested)
            {
                // The optional image budget expired after the training state was saved.
            }
            catch (IOException exception)
            {
                System.Diagnostics.Debug.WriteLine(exception.GetType().Name);
            }
        }

        return state.Pending.Count(edit => edit.Status is not null);
    }

    /// <summary>
    /// Sends one training batch and reconciles the response with edits made during the request.
    /// </summary>
    /// <param name="client">The configured PC client.</param>
    /// <param name="token">Cancels reads and prevents dispatch of another write batch.</param>
    /// <returns>Whether another batch of edits is ready to send.</returns>
    private async Task<bool> SyncBatchAsync(HttpClient client, CancellationToken token)
    {
        await _syncGate.WaitAsync(token);
        try
        {
            var address = _connection.Address;
            if (!SyncService.IsHttpsAddress(address))
            {
                return false;
            }

            var path = CachePath(address);
            TrainingState snapshot;
            await _storageGate.WaitAsync(token);
            try
            {
                snapshot = await ReadFileAsync(path, token);
            }
            finally
            {
                _storageGate.Release();
            }

            var sent = snapshot.Pending.Where(edit => edit.Status is null).Take(100).ToList();
            var key = await _connection.GetSecretAsync();
            if (key.Length < 16)
            {
                throw new InvalidOperationException("Save your PC address and sync key in Food settings.");
            }

            using var request = new HttpRequestMessage(sent.Count == 0 ? HttpMethod.Get : HttpMethod.Post,
                new Uri(new Uri(address), "/api/mobile/training/sync"));
            if (sent.Count > 0)
            {
                request.Content = JsonContent.Create(sent, options: Json);
            }
            else if (snapshot.Version is not null)
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", snapshot.Version);
            }

            request.Headers.Add("X-Momentum-Sync-Key", key);
            // Once a POST starts, finish reading its acknowledgement under the existing HTTP timeout.
            token.ThrowIfCancellationRequested();
            var responseToken = sent.Count == 0 ? token : CancellationToken.None;
            using var response = await client.SendAsync(request, responseToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified && sent.Count == 0)
            {
                return false;
            }

            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<ServerResult>(Json, responseToken);
            if (result?.Programmes?.Groups is null || result.Results is null ||
                result.Results.Count != sent.Count ||
                !result.Results.Select(item => item.ChangeId).ToHashSet()
                    .SetEquals(sent.Select(edit => edit.ChangeId)) ||
                result.Results.Any(item => item.Status is not ("saved" or "missing" or "conflict")))
            {
                throw new InvalidOperationException("The PC returned an incomplete training sync response.");
            }

            // Finish persisting acknowledged edits even if the caller cancels after the response.
            await _storageGate.WaitAsync(CancellationToken.None);
            try
            {
                var pending = (await ReadFileAsync(path, CancellationToken.None)).Pending;
                ReconcileWeights(pending, sent, result);

                await WriteFileAsync(path, new(result.Programmes, pending, response.Headers.ETag?.ToString()));
                return pending.Any(edit => edit.Status is null);
            }
            finally
            {
                _storageGate.Release();
            }
        }
        finally
        {
            _syncGate.Release();
        }
    }

    /// <summary>
    /// Applies acknowledged edits and rebases newer changes without dropping them.
    /// </summary>
    /// <param name="pending">The latest local queue under the storage gate.</param>
    /// <param name="sent">The edits included in this request.</param>
    /// <param name="result">The validated server acknowledgement.</param>
    private static void ReconcileWeights(List<WeightEdit> pending, List<WeightEdit> sent, ServerResult result)
    {
        var statuses = result.Results.ToDictionary(item => item.ChangeId, item => item.Status);
        foreach (var edit in sent)
        {
            var index = pending.FindIndex(item => item.ExerciseId == edit.ExerciseId);
            if (index < 0)
            {
                continue;
            }

            var local = pending[index];
            var status = statuses[edit.ChangeId];
            if (local.ChangeId == edit.ChangeId)
            {
                if (status == "saved")
                {
                    pending.RemoveAt(index);
                }
                else
                {
                    pending[index] = local with { Status = status };
                }
            }
            else if (status == "saved")
            {
                pending[index] = local with { BaseKg = edit.Kg };
            }
        }
    }

    public string? CachedImage(string? image)
    {
        var uri = ImageAddress(_connection.Address, image);
        if (uri is null)
            return null;

        var path = ImagePath(uri);
        return File.Exists(path) ? path : null;
    }

    private async Task CacheImagesAsync(HttpClient client, Programmes programmes, CancellationToken token)
    {
        await _imageGate.WaitAsync(token);
        try
        {
            var address = _connection.Address;
            var key = await _connection.GetSecretAsync();
            var images = programmes.Groups.SelectMany(group => group.Programmes)
                .SelectMany(programme => programme.Exercises)
                .Select(exercise => ImageAddress(address, exercise.Image)).OfType<Uri>().Distinct();
            foreach (var image in images)
            {
                token.ThrowIfCancellationRequested();
                var path = ImagePath(image);
                if (File.Exists(path))
                    continue;

                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, image);
                    if (!string.IsNullOrEmpty(key))
                        request.Headers.Add("X-Momentum-Sync-Key", key);
                    using var response =
                        await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    var mediaType = response.Content.Headers.ContentType?.MediaType;
                    if (response.IsSuccessStatusCode && mediaType is ("image/jpeg" or "image/png" or "image/webp"))
                        await TrainingImageFile.SaveAsync(response.Content, mediaType, path, token);
                }
                catch (HttpRequestException)
                {
                    // Pictures are optional. The programme and weight queue are already saved.
                    break;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            _imageGate.Release();
        }
    }

    private static Uri? ImageAddress(string address, string? image)
    {
        if (!SyncService.IsHttpsAddress(address) || image is null ||
            !image.StartsWith("/TrainingImages/", StringComparison.Ordinal))
            return null;

        return Uri.TryCreate(new Uri(address), image, out var uri) &&
               uri.AbsolutePath.StartsWith("/TrainingImages/", StringComparison.Ordinal) &&
               Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp"
            ? uri
            : null;
    }

    /// <summary>Separates cached images by their complete PC address.</summary>
    /// <param name="uri">Validated PC image location.</param>
    /// <returns>The cache path preserving the image extension.</returns>
    private string ImagePath(Uri uri)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        return Path.Combine(_files.CacheDirectory, "training-images", id + Path.GetExtension(uri.AbsolutePath));
    }

    /// <summary>Scopes standalone progress to the configured PC origin.</summary>
    /// <param name="address">Configured PC address.</param>
    /// <returns>The private training document path.</returns>
    private string CachePath(string address)
    {
        var host = new Uri(address).GetLeftPart(UriPartial.Authority);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(host)));
        return Path.Combine(_files.AppDataDirectory, $"training-{id}.json");
    }

    private static async Task<TrainingState> ReadFileAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path))
            return new(null, []);

        await using var stream =
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        return await JsonSerializer.DeserializeAsync<TrainingState>(stream, Json, token).ConfigureAwait(false) ??
               new(null, []);
    }

    private static async Task WriteFileAsync(string path, TrainingState state)
    {
        var temporary = path + ".tmp";
        await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                         useAsync: true))
            await JsonSerializer.SerializeAsync(stream, state, Json).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }
}
