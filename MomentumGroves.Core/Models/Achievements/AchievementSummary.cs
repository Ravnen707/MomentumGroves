namespace MomentumGroves.Core.Models.Achievements;

public record AchievementSummary(IReadOnlyList<AchievementState> Series)
{
    public int Points => Series.Sum(item => item.Points);
    public int Completed => Series.Count(item => item.Completed);
    public IEnumerable<AchievementBadge> Earned => Series.SelectMany(item => item.Earned);
}
