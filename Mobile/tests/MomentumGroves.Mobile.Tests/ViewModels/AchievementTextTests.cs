using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Mobile.Tests.ViewModels;

[TestFixture]
[SetCulture("en-GB")]
public class AchievementTextTests
{
    /// <summary>Shows intended direction even after reversal and refreshes equal-distance goal changes.</summary>
    /// <param name="direction">Sign of the target change.</param>
    /// <param name="unit">Expected directional label.</param>
    [TestCase(-1, "kg lost")]
    [TestCase(1, "kg gained")]
    public void JourneyUsesTheConfiguredDirection(int direction, string unit)
    {
        var today = new DateOnly(2026, 3, 5);
        var source = new AchievementSources { FinalGoal = 80 + direction * 20 };
        source.Weights[today.AddDays(-1)] = 80;
        source.Weights[today] = 80 + direction * 10.4;
        var snapshot = AchievementEngine.Calculate(source, today);
        var summary = AchievementEngine.Evaluate(snapshot);
        var state = summary.Series.Single(item => item.Definition.Id == WeightJourney);
        Assert.That(AchievementText.Detail(state), Is.EqualTo($"10.4 / 15 {unit}"));
        Assert.That(AchievementText.Milestone(state.Definition, state.Active), Is.EqualTo("15 kg"));
        Assert.That(AchievementText.Milestone(state.Definition, state.Active, true), Is.EqualTo($"15 {unit}"));
        Assert.That(AchievementCollectionViewModel.SameProgress(summary, AchievementEngine.Evaluate(snapshot)), Is.True);

        source.Weights[today] = 80;
        var zero = AchievementEngine.Evaluate(AchievementEngine.Calculate(source, today));
        var journey = zero.Series.Single(item => item.Definition.Id == WeightJourney);
        Assert.That(AchievementText.Detail(journey), Is.EqualTo($"0 / 1 {unit}"));
        var changed = new AchievementSources { FinalGoal = 80 - direction * 20 };
        changed.Weights[today.AddDays(-1)] = 80;
        changed.Weights[today] = 80;
        var opposite = AchievementEngine.Evaluate(AchievementEngine.Calculate(changed, today));
        Assert.That(AchievementCollectionViewModel.SameProgress(zero, opposite), Is.False);
    }

    /// <summary>Rounds only the displayed percentage and omits the next milestone on completion.</summary>
    /// <param name="thousandths">Exact percentage in thousandths.</param>
    /// <param name="expected">Expected card text.</param>
    /// <param name="label">Expected badge text.</param>
    [TestCase(1, "<0.01% completed · Next: 20%", "20%")]
    [TestCase(19999, "<20% completed · Next: 20%", "20%")]
    [TestCase(20000, "20% completed · Next: 40%", "40%")]
    [TestCase(28649, "28.65% completed · Next: 40%", "40%")]
    [TestCase(100000, "100% completed", "100%")]
    public void HunterUsesExactThresholds(int thousandths, string expected, string label)
    {
        var series = All.Single(item => item.Id == MilestoneHunter);
        var state = new AchievementState(series, thousandths / 1000m);
        Assert.That(AchievementText.Detail(state), Is.EqualTo(expected));
        Assert.That(AchievementText.Milestone(series, state.Active), Is.EqualTo(label));
        Assert.That(AchievementText.Milestone(series, state.Active, true), Is.EqualTo($"{label} towards final goal"));
        Assert.That(state.Progress * 1000, Is.EqualTo(thousandths));
    }

    /// <summary>Checks unavailable, fractional, ordinary and mastery presentation.</summary>
    [Test]
    public void DisplayPrecisionLeavesPersonalTiersAndOtherUnitsIntact()
    {
        var missing = AchievementEngine.Evaluate(new AchievementProgress(new()));
        var unavailable = missing.Series.Single(item => item.Definition.Id == WeightJourney);
        Assert.That(AchievementText.Detail(unavailable), Is.EqualTo(unavailable.Unavailable));
        var series = Journey(unavailable.Definition, 1.236m);
        Assert.That(AchievementText.Milestone(series, series.Badges[^1]), Is.EqualTo("1.24 kg"));
        Assert.That(series.Badges[^1].Threshold, Is.EqualTo(1.236m));
        var meal = missing.Series.Single(item => item.Definition.Id == MealLogging);
        Assert.That(AchievementText.Detail(meal), Is.EqualTo("0 / 1 registered meals"));
        Assert.That(AchievementText.Milestone(meal.Definition, meal.Active), Is.EqualTo("1"));
        Assert.That(AchievementText.Milestone(meal.Definition, meal.Active, true), Is.EqualTo("1 registered meals"));
        var master = missing.Series.Single(item => item.Definition.Id == LimitBreaker);
        Assert.That(AchievementText.Milestone(master.Definition, master.Active), Is.EqualTo("Master"));
        Assert.That(AchievementText.Milestone(master.Definition, master.Active, true),
            Is.EqualTo("Complete every other Goals achievement."));
    }
}
