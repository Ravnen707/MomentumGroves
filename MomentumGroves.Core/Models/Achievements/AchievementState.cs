namespace MomentumGroves.Core.Models.Achievements;

public record AchievementState(AchievementDefinition Definition, decimal Progress, string? Unavailable = null)
{
    public IEnumerable<AchievementBadge> Earned => Unavailable == null
        ? Definition.Badges.Where(b => Progress >= b.Threshold) : [];
    public bool Completed => Unavailable == null && Progress >= Definition.Badges[^1].Threshold;
    public AchievementBadge Active => Definition.Badges.FirstOrDefault(b => Progress < b.Threshold) ?? Definition.Badges[^1];
    public int Points => Earned.Sum(b => b.Points);
}
