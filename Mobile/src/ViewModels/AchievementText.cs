using MomentumGroves.Core.Models.Achievements;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Mobile.ViewModels;

public static class AchievementText
{
    /// <summary>Formats the current tier without changing the exact progress used to award badges.</summary>
    /// <param name="state">Confirmed progress and applicable thresholds.</param>
    /// <returns>Progress towards the next badge or the reason progress is unavailable.</returns>
    public static string Detail(AchievementState state)
    {
        if (state.Unavailable != null)
        {
            return state.Unavailable;
        }

        var threshold = state.Active.Threshold;
        var amount = Math.Min(state.Progress, threshold);
        var target = Format(threshold);
        var current = Format(amount);
        if (!state.Completed && current == target && !target.StartsWith('<'))
        {
            current = "<" + target;
        }

        if (state.Definition.Id == MilestoneHunter)
        {
            return state.Completed ? $"{current}% completed" : $"{current}% completed · Next: {target}%";
        }

        return $"{current} / {target} {state.Definition.Unit}";
    }

    /// <summary>Labels a milestone for its medal or detailed requirement.</summary>
    /// <param name="series">Series supplying the measurement unit.</param>
    /// <param name="badge">Applicable badge.</param>
    /// <param name="detailed">Whether to include the full requirement for the dialog and accessibility.</param>
    /// <returns>The localized milestone with its applicable unit.</returns>
    public static string Milestone(AchievementDefinition series, AchievementBadge badge, bool detailed = false)
    {
        if (series.Mastery)
        {
            return detailed ? $"Complete every other {series.Category} achievement." : "Master";
        }

        var value = Format(badge.Threshold);
        return series.Id switch
        {
            MilestoneHunter => detailed ? $"{value}% towards final goal" : $"{value}%",
            WeightJourney when !detailed => $"{value} kg",
            _ => detailed ? $"{value} {series.Unit}" : value
        };
    }

    /// <summary>Distinguishes small positive measurements from zero at display precision.</summary>
    /// <param name="value">Exact observation or threshold.</param>
    /// <returns>At most two decimal places in the current culture.</returns>
    private static string Format(decimal value)
    {
        return value is > 0 and < 0.01m ? $"<{0.01m:0.##}" : $"{value:0.##}";
    }
}
