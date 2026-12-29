using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Core.Training;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Core.Achievements;

public static class NutritionAchievements
{
    private static readonly string[] Metrics = [EnergyBalance, ProteinPower, CarbControl, FatChance, FibreForce];

    /// <summary>Assesses diary dates against the target effective on each date, including today.</summary>
    /// <param name="source">Dated portions, assessment exclusions and settings history.</param>
    /// <param name="today">Inclusive local cutoff.</param>
    /// <param name="values">Snapshot receiving the replacement counters.</param>
    public static void Populate(AchievementSources source, DateOnly today, Dictionary<string, decimal> values)
    {
        var days = source.Intake.Where(pair => pair.Key <= today && pair.Value.Count > 0).ToArray();
        values[MealLogging] = days.Sum(pair => pair.Value.Count(entry => !entry.Drink));
        values[NutritionJournal] = days.Length;
        var green = AssessDays(source, days.Select(pair => pair.Key).Order(), values);
        values[CompleteNutrition] = green.Count;
        var weeks = green.Select(TrainingWeek.Start).Distinct();
        var months = green.Select(date => new DateOnly(date.Year, date.Month, 1)).Distinct();
        values[BalancedWeek] = weeks.Count(start => Balanced(source, green, start, 7));
        values[BalancedMonth] = months.Count(start =>
            Balanced(source, green, start, DateTime.DaysInMonth(start.Year, start.Month)));
    }

    /// <summary>Replaces each nutrient count and identifies fully green dates.</summary>
    /// <param name="source">Nutrition observations and targets.</param>
    /// <param name="days">Chronological registered dates.</param>
    /// <param name="values">Destination metric counters.</param>
    /// <returns>Fully green days for period evaluation.</returns>
    private static HashSet<DateOnly> AssessDays(AchievementSources source, IEnumerable<DateOnly> days,
        Dictionary<string, decimal> values)
    {
        var green = new HashSet<DateOnly>();
        foreach (var metric in Metrics)
        {
            values[metric] = 0;
        }

        foreach (var (date, target) in EligibleDates(source, days))
        {
            if (AssessDay(source, date, target, values))
            {
                green.Add(date);
            }
        }

        return green;
    }

    /// <summary>Walks saved target changes once and skips dates without an active assessment.</summary>
    /// <param name="source">Nutrition observations and target history.</param>
    /// <param name="days">Chronological intake dates.</param>
    /// <returns>Eligible dates paired with effective targets.</returns>
    private static IEnumerable<(DateOnly Date, NutritionTarget Target)> EligibleDates(AchievementSources source,
        IEnumerable<DateOnly> days)
    {
        var target = source.Baseline;
        using var changes = source.Targets.AsEnumerable().GetEnumerator();
        var pending = changes.MoveNext();
        foreach (var date in days)
        {
            while (pending && changes.Current.Key <= date)
            {
                target = changes.Current.Value ?? source.Baseline;
                pending = changes.MoveNext();
            }

            if (target != null && !Excluded(source, date))
            {
                yield return (date, target);
            }
        }
    }

    /// <summary>Counts only in-range bands from the same calculation as the diary overview.</summary>
    /// <param name="source">Dated portions and fibre start.</param>
    /// <param name="date">An eligible day.</param>
    /// <param name="target">Effective historical target.</param>
    /// <param name="values">Destination metric counters.</param>
    /// <returns>Whether all five assessments are green.</returns>
    private static bool AssessDay(AchievementSources source, DateOnly date, NutritionTarget target,
        Dictionary<string, decimal> values)
    {
        var (totals, complete) = NutrientValue.Summarize(source.Intake[date].Select(entry => entry.Values));
        var bands = NutritionCalculator.Bands(target, totals, assessFiber: source.FiberStart <= date && complete);
        for (var index = 0; index < Metrics.Length; index++)
        {
            if (bands[index].Assessment == "In range")
            {
                values[Metrics[index]]++;
            }
        }

        return bands.All(band => band.Assessment == "In range");
    }

    /// <summary>Checks every calendar date in a period containing at least one fully assessed day.</summary>
    /// <param name="source">Saved exclusion settings.</param>
    /// <param name="green">Dates meeting all five assessments.</param>
    /// <param name="start">First calendar date.</param>
    /// <param name="days">Period length.</param>
    /// <returns>Whether every eligible date is green.</returns>
    private static bool Balanced(AchievementSources source, HashSet<DateOnly> green, DateOnly start, int days)
    {
        for (var offset = 0; offset < days; offset++)
        {
            if (offset > DateOnly.MaxValue.DayNumber - start.DayNumber)
            {
                return false;
            }

            var date = start.AddDays(offset);
            if (!green.Contains(date) && !Excluded(source, date))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Combines both diary flags with the shared recurring and dated break rules.</summary>
    /// <param name="source">Saved flags and breaks.</param>
    /// <param name="date">Date being evaluated.</param>
    /// <returns>Whether this date is outside nutritional assessment.</returns>
    private static bool Excluded(AchievementSources source, DateOnly date)
    {
        return source.Paused.Contains(date) || NutritionCalendar.Excluded(CalendarDate.ToKey(date), source.DaysOff);
    }
}
