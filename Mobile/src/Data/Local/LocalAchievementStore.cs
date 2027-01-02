using System.Globalization;
using System.Text.Json;
using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Data.Local;

public class LocalAchievementStore : IAchievementStore
{
    private readonly LocalFoodStore _foods;
    private readonly WeightStore _weights;
    private readonly string _path;
    private int _changes;
    private int _published;

    public event Action? SourceChanged;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Keeps standalone notifications and measurements separate from every Supabase project.</summary>
    /// <param name="foods">On-device library.</param>
    /// <param name="weights">Standalone measurement history.</param>
    /// <param name="files">Private application storage.</param>
    public LocalAchievementStore(LocalFoodStore foods, WeightStore weights, IFileSystem files)
    {
        _foods = foods;
        _weights = weights;
        _path = Path.Combine(files.AppDataDirectory, "achievement-progress.json");
        foods.ContentChanged += Invalidate;
        weights.ContentChanged += Invalidate;
    }

    /// <summary>Records a committed write even when a same-size edit shares a filesystem timestamp.</summary>
    private void Invalidate()
    {
        Interlocked.Increment(ref _changes);
        SourceChanged?.Invoke();
    }

    /// <summary>Reconciles available local data and atomically replaces the previous notification baseline.</summary>
    /// <param name="today">Inclusive local calculation date.</param>
    /// <param name="token">Cancels obsolete work before publication.</param>
    /// <returns>Standalone progress and newly earned badges.</returns>
    public async Task<AchievementUpdate> RefreshAsync(DateOnly today, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var previous = await ReadSnapshotAsync(token).ConfigureAwait(false);
            var change = Volatile.Read(ref _changes);
            var revision = Revision();
            if (change == _published && previous?.Date == today && previous.Version == AchievementCatalog.Version &&
                previous.Revision == revision)
            {
                return new AchievementUpdate(AchievementEngine.Evaluate(previous.Progress), []);
            }

            return await RebuildAsync(today, previous, revision, change, token).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Rebuilds a changed snapshot and rejects local writes racing the source read.</summary>
    /// <param name="today">Inclusive evaluation date.</param>
    /// <param name="previous">Last published local baseline.</param>
    /// <param name="revision">Source file metadata before reading.</param>
    /// <param name="change">In-process write generation.</param>
    /// <param name="token">Cancels a superseded read.</param>
    /// <returns>Committed progress and newly earned badges.</returns>
    /// <exception cref="DataStoreException">A source changed before the read finished.</exception>
    private async Task<AchievementUpdate> RebuildAsync(DateOnly today, LocalAchievementSnapshot? previous,
        string revision, int change, CancellationToken token)
    {
        var source = await ReadAsync(token).ConfigureAwait(false);
        if (change != Volatile.Read(ref _changes) || revision != Revision())
        {
            throw new DataStoreException("Local records changed. Refresh achievements again.");
        }

        var current = AchievementEngine.Calculate(source, today);
        var update = AchievementEngine.Changes(previous?.Progress, current, previous?.Version ?? 0);
        await PublishAsync(new LocalAchievementSnapshot(today, AchievementCatalog.Version, revision, current), token)
            .ConfigureAwait(false);
        _published = change;
        return update;
    }

    /// <summary>Checks only metadata of the three locally replaced source documents on repeat visits.</summary>
    /// <returns>Source file timestamps and sizes, including absence and deletion.</returns>
    private string Revision()
    {
        var directory = Path.GetDirectoryName(_path)!;
        string[] names = ["foods.json", "recipe-library.json", "weight-progress.json"];
        var files = names.Select(name => new FileInfo(Path.Combine(directory, name)));
        return string.Join("|", files.Select(file => file.Exists ? $"{file.LastWriteTimeUtc.Ticks}:{file.Length}" : "-"));
    }

    /// <summary>Reads the previous standalone calculation without accessing cloud data.</summary>
    /// <param name="token">Cancellation for the file read.</param>
    /// <returns>The previous baseline or null for a new installation.</returns>
    private async Task<LocalAchievementSnapshot?> ReadSnapshotAsync(CancellationToken token)
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        var json = await File.ReadAllTextAsync(_path, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<LocalAchievementSnapshot>(json) ??
               throw new DataStoreException("Local achievement progress is unreadable.");
    }

    /// <summary>Atomically replaces the local baseline only after the complete document has been written.</summary>
    /// <param name="snapshot">New local progress and revision.</param>
    /// <param name="token">Cancellation before publication.</param>
    /// <returns>Completion of local publication.</returns>
    private async Task PublishAsync(LocalAchievementSnapshot snapshot, CancellationToken token)
    {
        var temporary = _path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(snapshot), token).ConfigureAwait(false);
        File.Move(temporary, _path, true);
    }

    /// <summary>Reads actual local records without inferring diary or session history from downloaded programmes.</summary>
    /// <param name="token">Cancellation for local library access.</param>
    /// <returns>Observations available in standalone mode.</returns>
    private async Task<AchievementSources> ReadAsync(CancellationToken token)
    {
        var foods = await _foods.GetFoodsAsync(token).ConfigureAwait(false);
        var library = await _foods.LibraryAsync(null, token).ConfigureAwait(false);
        var weights = await _weights.ApplyAsync("read", "", "", null).ConfigureAwait(false);
        var goals = weights.Goals;
        var source = new AchievementSources
        {
            Foods = foods.Count, Recipes = library.Recipes.Count, Servings = library.Servings.Count,
            FinalGoal = weights.Profile?.TargetWeight,
            Milestone = goals.Mode == "milestone" ? goals.Milestones?.FirstOrDefault(WeightProgress.Valid) : null
        };
        foreach (var (key, entry) in weights.History)
        {
            if (entry is { Status: "weighed", Weight: { } kg } &&
                DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                source.Weights[date] = kg;
            }
        }

        return source;
    }
}
