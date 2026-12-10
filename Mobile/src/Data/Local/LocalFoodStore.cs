using System.Text.Json;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Data.Local;

/// <summary>
/// Stores foods in the Android application's private data directory.
/// </summary>
public sealed class LocalFoodStore : IFoodStore
{
    private readonly string _path;

    public LocalFoodStore() : this(FileSystem.AppDataDirectory)
    {
    }

    internal LocalFoodStore(string directory) => _path = Path.Combine(directory, "foods.json");

    private readonly SemaphoreSlim _gate = new(1, 1);

    public int SyncRevision => Volatile.Read(ref _syncRevision);
    private int _syncRevision;

    /// <summary>
    /// Returns locally stored foods.
    /// </summary>
    /// <returns>The saved foods.</returns>
    public async Task<List<FoodDto>> GetFoodsAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ReadAsync(token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Saves a food locally.
    /// </summary>
    public async Task<FoodDto?> SaveAsync(FoodDto food)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            var index = foods.FindIndex(item => item.Id == food.Id);
            if (index >= 0)
            {
                foods[index] = food;
            }
            else
            {
                foods.Add(food);
            }

            await WriteAsync(foods).ConfigureAwait(false);
            return food;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Deletes a food from local storage.
    /// </summary>
    public Task DeleteAsync(FoodDto food) => DeleteAsync(food.Id);

    public Task DeleteAsync(Guid id) => DeleteCoreAsync([id], fromSync: false);

    public Task DeleteBatchAsync(IEnumerable<Guid> ids) => DeleteCoreAsync(ids, fromSync: true);

    private async Task DeleteCoreAsync(IEnumerable<Guid> ids, bool fromSync)
    {
        var acknowledgedIds = ids.ToHashSet();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            if (foods.RemoveAll(item => acknowledgedIds.Contains(item.Id)) > 0)
            {
                await WriteAsync(foods).ConfigureAwait(false);
                if (fromSync)
                    Interlocked.Increment(ref _syncRevision);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Reads the private JSON database.
    /// </summary>
    /// <returns>The saved foods.</returns>
    private async Task<List<FoodDto>> ReadAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(_path))
        {
            return new List<FoodDto>();
        }

        await using var stream =
            new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        return await JsonSerializer.DeserializeAsync<List<FoodDto>>(stream, cancellationToken: token)
            .ConfigureAwait(false) ?? new List<FoodDto>();
    }

    /// <summary>
    /// Writes the private JSON database atomically.
    /// </summary>
    private async Task WriteAsync(List<FoodDto> foods)
    {
        var temporaryPath = _path + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                         4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, foods).ConfigureAwait(false);
        }

        File.Move(temporaryPath, _path, true);
    }
}