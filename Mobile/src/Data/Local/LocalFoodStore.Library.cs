using System.Text.Json;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.Data.Local;

public sealed partial class LocalFoodStore
{
    /// <summary>Reads or replaces the device library and signals committed edits under the food transfer gate.</summary>
    /// <param name="change">Optional change to validate and apply before replacing the document.</param>
    /// <param name="token">Cancels an obsolete read or uncommitted write.</param>
    /// <returns>The consistent device library snapshot.</returns>
    /// <exception cref="DataStoreException">The existing document is empty.</exception>
    public async Task<LocalLibrary> LibraryAsync(Action<LocalLibrary>? change, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(_path)!, "recipe-library.json");
            var library = new LocalLibrary();
            if (File.Exists(path))
            {
                await using var input = File.OpenRead(path);
                library = await JsonSerializer.DeserializeAsync<LocalLibrary>(input, cancellationToken: token)
                    .ConfigureAwait(false) ?? throw new DataStoreException("The saved recipe library is empty.");
            }

            if (change != null)
            {
                change(library);
                var temporary = path + ".tmp";
                await using (var output = File.Create(temporary))
                {
                    await JsonSerializer.SerializeAsync(output, library, cancellationToken: token).ConfigureAwait(false);
                }

                File.Move(temporary, path, true);
                ContentChanged?.Invoke();
                Interlocked.Increment(ref _syncRevision);
            }

            return library;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Changes or removes one pending serving only if its source and original request still match.</summary>
    /// <param name="source">Reviewed pending food.</param>
    /// <param name="original">Existing attached serving.</param>
    /// <param name="destination">Reviewed replacement food, or null on deletion.</param>
    /// <param name="replacement">New serving, or null on deletion.</param>
    /// <returns>Completion of the atomic pending batch update.</returns>
    /// <exception cref="DataStoreException">A pending record changed or was transferred.</exception>
    public async Task ChangeServingAsync(FoodDto source, ServingRequest original, FoodDto? destination,
        ServingRequest? replacement)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var foods = await ReadAsync().ConfigureAwait(false);
            var current = foods.SingleOrDefault(food => SameFood(food, source));
            if (current?.Servings?.Remove(original) != true)
            {
                throw new DataStoreException("The pending serving changed or synced. Refresh the library.");
            }

            if (replacement != null)
            {
                var target = foods.SingleOrDefault(food => destination != null && SameFood(food, destination))
                             ?? throw new DataStoreException("The selected food changed or synced.");
                ValidateServing(target, replacement);
                target.Servings ??= [];
                target.Servings.Add(replacement);
            }

            await WriteAsync(foods).ConfigureAwait(false);
            Interlocked.Increment(ref _syncRevision);
        }
        finally
        {
            _gate.Release();
        }
    }
}
