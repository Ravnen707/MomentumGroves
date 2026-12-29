namespace MomentumGroves.Core.Models.Achievements;

public record AchievementUpdate(AchievementSummary Summary, IReadOnlyList<AchievementBadge> NewlyEarned);
