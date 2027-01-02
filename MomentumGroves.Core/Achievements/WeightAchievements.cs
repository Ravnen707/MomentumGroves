using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Nutrition;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Core.Achievements;

public static class WeightAchievements
{
    public const string JourneyGain = "a022.gain";

    /// <summary>Uses the earliest actual measurement as a fixed origin and the latest as current progress.</summary>
    /// <param name="source">Actual measurements and configured goals.</param>
    /// <param name="today">Last eligible date.</param>
    /// <param name="values">New snapshot receiving weight and goal measurements.</param>
    /// <returns>The intended absolute change, or null without a final goal and starting measurement.</returns>
    public static decimal? Populate(AchievementSources source, DateOnly today, Dictionary<string, decimal> values)
    {
        var weights = source.Weights.Where(pair => pair.Key <= today && WeightProgress.Valid(pair.Value))
            .OrderBy(pair => pair.Key).ToArray();
        values[FirstStep] = weights.Length > 0 ? 1 : 0;
        values[ScaleCompanion] = weights.Length;
        values[WeightHistorian] = weights.Select(pair => (pair.Key.Year, pair.Key.Month)).Distinct().Count();
        var history = weights.Select(pair => (decimal)pair.Value).ToArray();
        return Goals(source, history, values);
    }

    /// <summary>Separates goal configuration from achievements that require actual measurements.</summary>
    /// <param name="source">Current goals.</param>
    /// <param name="history">Valid chronological weights.</param>
    /// <param name="values">Snapshot receiving configuration and goal progress.</param>
    /// <returns>Absolute journey distance when a final goal can be evaluated.</returns>
    private static decimal? Goals(AchievementSources source, decimal[] history, Dictionary<string, decimal> values)
    {
        var final = Goal(source.FinalGoal);
        var milestone = Goal(source.Milestone);
        values[ANewBeginning] = final != null || milestone != null ? 1 : 0;
        values[RoadmapReady] = final != null && milestone != null ? 1 : 0;
        if (history.Length == 0)
        {
            return null;
        }

        return final is { } target ? FinalGoal(history, target, milestone, values) : null;
    }

    /// <summary>Evaluates the final goal independently of the manually selected intermediate target.</summary>
    /// <param name="history">Chronological weight registrations.</param>
    /// <param name="target">Valid final goal.</param>
    /// <param name="milestone">Optional manual target for Double Victory.</param>
    /// <param name="values">Destination measurements.</param>
    /// <returns>Maximum applicable weight change in kilograms.</returns>
    private static decimal FinalGoal(decimal[] history, decimal target, decimal? milestone,
        Dictionary<string, decimal> values)
    {
        var start = history[0];
        var current = history[^1];
        var limit = Math.Abs(target - start);
        var direction = Math.Sign(target - start);
        var progress = Percentage(start, current, target);
        values[JourneyGain] = direction > 0 ? 1 : 0;
        values[WeightJourney] = Math.Clamp((current - start) * direction, 0, limit);
        values[MilestoneHunter] = limit == 0 ? 0 : progress;
        values[GoalGetter] = progress == 100 ? 1 : 0;
        values[DoubleVictory] = progress == 100 && milestone is { } goal && Percentage(start, current, goal) == 100 ? 1 : 0;
        values[StayingOnTarget] = history.Count(kg => Percentage(start, kg, target) == 100);
        values[SmallVictories] = history.Count(kg => Math.Abs(kg - target) < limit);
        return limit;
    }

    /// <summary>Applies the shared weight range before doing decimal milestone arithmetic.</summary>
    /// <param name="value">Candidate goal in kilograms.</param>
    /// <returns>A valid configured goal or null.</returns>
    private static decimal? Goal(double? value)
    {
        return value is { } kg && WeightProgress.Valid(kg) ? (decimal)kg : null;
    }

    /// <summary>Clamps direction-aware progress and treats an unchanged target as maintenance.</summary>
    /// <param name="start">Initial actual measurement.</param>
    /// <param name="current">Measurement under evaluation.</param>
    /// <param name="target">Manual or final goal.</param>
    /// <returns>Percentage without a time or overshoot bonus.</returns>
    private static decimal Percentage(decimal start, decimal current, decimal target)
    {
        if (start == target)
        {
            return current == target ? 100 : 0;
        }

        return Math.Clamp((current - start) * 100 / (target - start), 0, 100);
    }
}
