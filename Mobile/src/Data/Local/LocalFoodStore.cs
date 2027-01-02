using System.Text.Json;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Infrastructure.Mapping;
using MomentumGroves.Models;
using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Data.Local;

/// <summary>
/// Stores foods in the Android application's private data directory.
/// </summary>
public sealed partial class LocalFoodStore : IFoodStore
{
    private readonly string _path;

    public event Action? ContentChanged;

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
    /// <param name="food">The new or edited food.</param>
    /// <returns>The saved pending food including any attached servings.</returns>
    /// <exception cref="DataStoreException">The nutrition or unit is invalid for the pending food.</exception>
    public async Task<FoodDto?> SaveAsync(FoodDto food)
    {
        LibraryFoodMapping.PrepareNutritionForSave(food);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            var index = foods.FindIndex(item => item.Id == food.Id);
            if (index >= 0)
            {
                if (foods[index].Servings is { Count: > 0 } && food.Unit != foods[index].Unit)
                {
                    throw new DataStoreException("Keep the original unit for foods with pending servings.");
                }

                food.Servings = foods[index].Servings;
                foreach (var serving in food.Servings ?? [])
                {
                    ValidateServing(food, serving);
                }

                foods[index] = food;
            }
            else
            {
                foods.Add(food);
            }

            await WriteAsync(foods).ConfigureAwait(false);
            Interlocked.Increment(ref _syncRevision);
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

    /// <summary>Deletes a single pending food without bypassing serving checks.</summary>
    /// <param name="id">Device food identity.</param>
    /// <returns>Completion of the local removal.</returns>
    public Task DeleteAsync(Guid id)
    {
        return DeleteCoreAsync([id]);
    }

    /// <summary>Removes pending foods that do not require a serving acknowledgement.</summary>
    /// <param name="ids">Device food identities.</param>
    /// <returns>Completion of the guarded batch removal.</returns>
    public Task DeleteBatchAsync(IEnumerable<Guid> ids)
    {
        return DeleteCoreAsync(ids);
    }

    /// <summary>Attaches a serving to its pending food under the same atomic JSON write lock.</summary>
    /// <param name="source">The food reviewed on the serving form.</param>
    /// <param name="serving">The stable serving request.</param>
    /// <returns>The local persistence task.</returns>
    /// <exception cref="DataStoreException">The food was synchronized, changed or removed.</exception>
    public async Task SaveServingAsync(FoodDto source, ServingRequest serving)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            var food = foods.SingleOrDefault(item => item.Id == source.Id);
            if (food == null || !SameFood(food, source))
            {
                throw new DataStoreException(
                    "This food changed or synced. Select a pending food or create the serving on the PC.");
            }

            ValidateServing(food, serving);
            food.Servings ??= [];
            if (food.Servings.Any(item => item.Id == serving.Id))
            {
                return;
            }

            food.Servings.Add(serving);
            await WriteAsync(foods).ConfigureAwait(false);
            Interlocked.Increment(ref _syncRevision);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Checks that an attached serving remains valid for the source.</summary>
    /// <param name="food">The pending food.</param>
    /// <param name="serving">The attached definition.</param>
    /// <exception cref="DataStoreException">A serving would lose its measurement basis.</exception>
    private static void ValidateServing(FoodDto food, ServingRequest serving)
    {
        if (food.Unit is not ("g" or "ml"))
        {
            throw new DataStoreException("Foods with pending servings must use g or ml.");
        }

        ServingRules.Validate(serving.Name, serving.Weight, true);
        ServingRules.Calculate(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber), 100, serving.Weight);
    }

    /// <summary>Compares the persisted source fields independently of attached serving requests.</summary>
    /// <param name="current">The current pending food.</param>
    /// <param name="original">The reviewed or sent food.</param>
    /// <returns>Whether both describe the same food.</returns>
    private static bool SameFood(FoodDto current, FoodDto original)
    {
        return current.Id == original.Id && current.Name == original.Name && current.Unit == original.Unit &&
               current.Kcal == original.Kcal && current.Protein == original.Protein &&
               current.Carbs == original.Carbs &&
               current.Fat == original.Fat && current.Fiber == original.Fiber;
    }

    /// <summary>Removes only the exact food and serving batch confirmed by the PC.</summary>
    /// <param name="batch">The dispatched snapshot.</param>
    /// <returns>The acknowledgement task.</returns>
    public Task AcknowledgeAsync(FoodDto[] batch)
    {
        return DeleteCoreAsync(batch.Select(food => food.Id), batch.ToDictionary(food => food.Id));
    }

    /// <summary>Protects pending definitions from deletion and stale acknowledgements.</summary>
    /// <param name="ids">The target identities.</param>
    /// <param name="sent">The corresponding transfer snapshot.</param>
    /// <returns>The atomic removal task.</returns>
    /// <exception cref="DataStoreException">Pending changes prevent removal.</exception>
    private async Task DeleteCoreAsync(IEnumerable<Guid> ids, Dictionary<Guid, FoodDto>? sent = null)
    {
        var acknowledgedIds = ids.ToHashSet();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            foreach (var food in foods.Where(item => acknowledgedIds.Contains(item.Id)))
            {
                if (sent == null && food.Servings is { Count: > 0 })
                {
                    throw new DataStoreException("Sync pending servings before removing this food.");
                }

                if (sent != null && (!SameFood(food, sent[food.Id]) ||
                                     !(food.Servings ?? []).SequenceEqual(sent[food.Id].Servings ?? [])))
                {
                    throw new DataStoreException("Pending changes were made during transfer. Sync again.");
                }
            }

            if (foods.RemoveAll(item => acknowledgedIds.Contains(item.Id)) > 0)
            {
                await WriteAsync(foods).ConfigureAwait(false);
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
    /// Signals a local change after atomically replacing the private food database.
    /// </summary>
    /// <param name="foods">Replacement standalone food library.</param>
    /// <returns>Completion of atomic replacement and the local change signal.</returns>
    private async Task WriteAsync(List<FoodDto> foods)
    {
        var temporaryPath = _path + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                         4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, foods).ConfigureAwait(false);
        }

        File.Move(temporaryPath, _path, true);
        ContentChanged?.Invoke();
    }
}
