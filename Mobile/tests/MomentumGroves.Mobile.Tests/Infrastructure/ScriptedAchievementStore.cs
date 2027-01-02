using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;

namespace MomentumGroves.Mobile.Tests.Infrastructure;

public class ScriptedAchievementStore : IAchievementStore
{
    private readonly Queue<Func<Task<AchievementUpdate>>> _responses = new();

    public int Reads { get; private set; }

    /// <summary>Schedules one isolated store result or failure.</summary>
    /// <param name="response">Next scripted response.</param>
    public void Add(Func<Task<AchievementUpdate>> response)
    {
        _responses.Enqueue(response);
    }

    /// <summary>Records the next read and supplies the configured outcome.</summary>
    /// <param name="today">Inclusive local assessment date.</param>
    /// <param name="token">Cancels an obsolete foreground read.</param>
    /// <returns>One queued result.</returns>
    public Task<AchievementUpdate> RefreshAsync(DateOnly today, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Reads++;
        return _responses.Dequeue()();
    }
}
