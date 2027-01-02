namespace MomentumGroves.Core.Models.Achievements;

public record AchievementDefinition(string Id, string Category, string Title, string Unit,
    IReadOnlyList<AchievementBadge> Badges, bool Mastery = false);
