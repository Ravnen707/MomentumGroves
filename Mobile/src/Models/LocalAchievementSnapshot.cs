using MomentumGroves.Core.Models.Achievements;

namespace MomentumGroves.Mobile.Models;

public record LocalAchievementSnapshot(DateOnly Date, int Version, string Revision, AchievementProgress Progress);
