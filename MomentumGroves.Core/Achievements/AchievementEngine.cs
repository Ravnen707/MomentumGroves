using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Training;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Core.Achievements;

public static class AchievementEngine
{
    /// <summary>Rebuilds numeric progress from the current source snapshot without accumulating deltas.</summary>
    /// <param name="source">Confirmed records for one account.</param>
    /// <param name="today">Inclusive local calendar boundary.</param>
    /// <returns>Ordinary progression and the applicable weight journey limit.</returns>
    public static AchievementProgress Calculate(AchievementSources source, DateOnly today)
    {
        var sessions = source.Sessions.Where(s => s.Date <= today && !string.IsNullOrWhiteSpace(s.Programme))
            .OrderBy(s => s.Date).DistinctBy(s => (TrainingWeek.Start(s.Date), s.Programme)).ToArray();
        var values = new Dictionary<string, decimal>
        {
            [FirstRep] = sessions.Length,
            [IronVeteran] = sessions.Select(s => s.Date).Distinct().Count(),
            [FoodCollector] = source.Foods,
            [MasterChef] = source.Recipes,
            [PortionMaster] = source.Servings
        };
        NutritionAchievements.Populate(source, today, values);
        var limit = WeightAchievements.Populate(source, today, values);
        return new AchievementProgress(values, limit);
    }

    /// <summary>Derives all applicable badges and mastery from one numeric snapshot.</summary>
    /// <param name="progress">Current ordinary values, without stored badge or point totals.</param>
    /// <returns>Series in catalogue order, including incomplete and unavailable requirements.</returns>
    public static AchievementSummary Evaluate(AchievementProgress progress)
    {
        var states = All.Where(item => !item.Mastery).Select(item => EvaluateSeries(item, progress))
            .ToDictionary(state => state.Definition.Id);
        foreach (var mastery in All.Where(item => item.Mastery))
        {
            var required = states.Values.Where(s => !s.Definition.Mastery && s.Definition.Category == mastery.Category)
                .ToArray();
            var completed = required.Length > 0 && required.All(item => item.Completed);
            var missing = required.FirstOrDefault(item => item.Unavailable != null);
            var reason = missing == null ? null : $"Requires {missing.Definition.Title}. {missing.Unavailable}";
            states.Add(mastery.Id, new AchievementState(mastery, completed ? 1 : 0, reason));
        }

        return new AchievementSummary(All.Select(item => states[item.Id]).ToArray());
    }

    /// <summary>Compares a committed replacement with its predecessor, ignoring losses.</summary>
    /// <param name="previous">The last committed snapshot or null on initialization.</param>
    /// <param name="current">The successfully published snapshot.</param>
    /// <param name="previousVersion">Catalogue used for the last successful publication.</param>
    /// <returns>The current view and newly earned badge identities.</returns>
    public static AchievementUpdate Changes(AchievementProgress? previous, AchievementProgress current,
        int previousVersion = AchievementCatalog.Version)
    {
        var summary = Evaluate(current);
        HashSet<string> prior = previous == null ? [] : Evaluate(previous).Earned.Select(b => b.Id).ToHashSet();
        if (previousVersion == 1)
        {
            // The first catalogue could never award training mastery, even with both recorded series complete.
            prior.Remove(All.Single(series => series.Id == SwoleMaster).Badges.Single().Id);
        }

        // Earlier catalogues also required the retired manual milestone for Goals mastery.
        if (previousVersion is 1 or 2 && previous?.Values.GetValueOrDefault("a029") is not >= 100)
        {
            prior.Remove(All.Single(series => series.Id == LimitBreaker).Badges.Single().Id);
        }

        return new AchievementUpdate(summary, summary.Earned.Where(b => !prior.Contains(b.Id)).ToArray());
    }

    /// <summary>Restricts journey badges to the applicable goal distance.</summary>
    /// <param name="definition">Ordinary catalogue item.</param>
    /// <param name="progress">Persisted numeric observations.</param>
    /// <returns>A single reversible achievement state.</returns>
    private static AchievementState EvaluateSeries(AchievementDefinition definition, AchievementProgress progress)
    {
        if (definition.Id == WeightJourney)
        {
            if (progress.JourneyLimit is not > 0)
            {
                return new AchievementState(definition, 0, "Requires a starting weigh-in and a different final goal.");
            }

            var gain = progress.Values.GetValueOrDefault(WeightAchievements.JourneyGain) == 1;
            definition = Journey(definition, progress.JourneyLimit.Value) with { Unit = gain ? "kg gained" : "kg lost" };
        }

        return new AchievementState(definition, Math.Max(0, progress.Values.GetValueOrDefault(definition.Id)));
    }
}
