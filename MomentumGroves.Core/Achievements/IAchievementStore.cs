using MomentumGroves.Core.Models.Achievements;

namespace MomentumGroves.Core.Achievements;

public interface IAchievementStore
{
    /// <summary>Reads or reconciles one provider's progress and claims any new congratulations.</summary>
    /// <param name="today">Inclusive local assessment date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>Committed progress and badges earned since the preceding snapshot.</returns>
    Task<AchievementUpdate> RefreshAsync(DateOnly today, CancellationToken token);
}
