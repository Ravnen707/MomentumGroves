namespace MomentumGroves.Core.Models.Achievements;

public record AchievementProgress(Dictionary<string, decimal> Values, decimal? JourneyLimit = null);
