using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Models.Nutrition;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Mobile.Tests.Achievements;

[TestFixture]
public class AchievementSourceTests
{
    private static readonly DateOnly Monday = new(2026, 2, 2);
    private static readonly Nutrients Intake = new(2000, 100, 250, 65, 30);
    private static readonly NutritionProfile Profile = new(80, 75, 180, 35, "male", true, false, 0, 0, null, 1.5, 30);
    private static readonly NutritionTarget Target = new(Profile, Intake);

    /// <summary>A same-day edit revokes and restores the tenth green day without double-counting.</summary>
    [Test]
    public void SameDayChangesRevokeAndRestoreGreenBadges()
    {
        var source = new AchievementSources { Baseline = Target, FiberStart = Monday };
        var today = Monday.AddDays(9);
        for (var day = 0; day < 10; day++)
        {
            source.Intake[Monday.AddDays(day)] = [(false, Intake)];
        }

        var original = AchievementEngine.Calculate(source, today);
        Assert.That(original.Values[EnergyBalance], Is.EqualTo(10));
        Assert.That(original.Values[BalancedWeek], Is.EqualTo(1));
        source.Intake[today].Add((true, new Nutrients(101, 0, 0, 0, 0)));
        var over = AchievementEngine.Calculate(source, today);
        Assert.That(over.Values[EnergyBalance], Is.EqualTo(9));
        Assert.That(over.Values[CompleteNutrition], Is.EqualTo(9));
        Assert.That(over.Values[MealLogging], Is.EqualTo(10));
        Assert.That(over.Values[NutritionJournal], Is.EqualTo(10));
        Assert.That(AchievementEngine.Changes(original, over).NewlyEarned, Is.Empty);
        source.Intake[today].RemoveAt(1);
        var recovered = AchievementEngine.Calculate(source, today);
        Assert.That(recovered.Values, Is.EqualTo(original.Values));
        Assert.That(AchievementEngine.Changes(over, recovered).NewlyEarned.Select(b => b.Id),
            Is.EquivalentTo(new[] { "a007.b1", "a012.b2" }));
        source.Intake.Remove(Monday);
        Assert.That(AchievementEngine.Calculate(source, today).Values[BalancedWeek], Is.Zero);
    }

    /// <summary>Confirms both shared calorie edges, missing fibre and historical settings changes.</summary>
    [Test]
    public void EffectiveTargetsAndFibreCompletenessControlAssessment()
    {
        var source = new AchievementSources { Baseline = Target, FiberStart = Monday };
        source.Intake[Monday.AddDays(-1)] = [(false, Intake)];
        source.Intake[Monday] = [(false, Intake with { Kcal = 1900 })];
        source.Intake[Monday.AddDays(1)] = [(false, Intake with { Kcal = 2100, Fiber = null })];
        source.Intake[Monday.AddDays(2)] = [(false, Intake with { Kcal = 1899 })];
        source.Intake[Monday.AddDays(3)] = [(false, Intake)];
        var today = Monday.AddDays(2);
        var first = AchievementEngine.Calculate(source, today);
        Assert.That(first.Values[EnergyBalance], Is.EqualTo(3));
        Assert.That(first.Values[FibreForce], Is.EqualTo(2));
        Assert.That(first.Values[CompleteNutrition], Is.EqualTo(1));
        source.Targets[Monday] = new NutritionTarget(Profile, Intake with { Kcal = 2600 });
        Assert.That(AchievementEngine.Calculate(source, today).Values[EnergyBalance], Is.EqualTo(1));
        source.Targets[Monday] = null;
        Assert.That(AchievementEngine.Calculate(source, today).Values, Is.EqualTo(first.Values));
    }

    /// <summary>Verifies exclusions, leap dates, missing active days and empty periods.</summary>
    [Test]
    public void BalancedPeriodsRequireEveryActiveDayAndAtLeastOne()
    {
        var start = new DateOnly(2024, 2, 1);
        var source = new AchievementSources { Baseline = Target, FiberStart = start, DaysOff = ["02-01", "2024-02-02"] };
        for (var index = 0; index < 29; index++)
        {
            source.Intake[start.AddDays(index)] = [(false, Intake)];
        }

        source.Paused.Add(start.AddDays(2));
        var end = start.AddDays(28);
        var full = AchievementEngine.Calculate(source, end);
        Assert.That(full.Values[CompleteNutrition], Is.EqualTo(26));
        Assert.That(full.Values[BalancedMonth], Is.EqualTo(1));
        Assert.That(full.Values[BalancedWeek], Is.EqualTo(3));
        Assert.That(full.Values[NutritionJournal], Is.EqualTo(29));
        source.Intake.Remove(end);
        Assert.That(AchievementEngine.Calculate(source, end).Values[BalancedMonth], Is.Zero);
        source.Paused.UnionWith(source.Intake.Keys);
        source.Paused.Add(end);
        var excluded = AchievementEngine.Calculate(source, end);
        Assert.That(excluded.Values[BalancedMonth], Is.Zero);
        Assert.That(excluded.Values[BalancedWeek], Is.Zero);
        Assert.That(excluded.Values[EnergyBalance], Is.Zero);
    }

    /// <summary>Checks final goal percentages, fractional final tiers and reversal in both directions.</summary>
    /// <param name="direction">Sign of the intended change.</param>
    [TestCase(-1)]
    [TestCase(1)]
    public void ActualMeasurementsDriveBothDirections(int direction)
    {
        var source = new AchievementSources { FinalGoal = 80 + direction * 3.75, Milestone = 80 + direction * 2 };
        source.Weights[Monday] = 80;
        source.Weights[Monday.AddDays(1)] = 80 + direction * 1.5;
        source.Weights[Monday.AddDays(2)] = 80 + direction * 3.75;
        var midway = AchievementEngine.Calculate(source, Monday.AddDays(1));
        Assert.That(midway.Values[MilestoneHunter], Is.EqualTo(40));
        Assert.That(midway.Values.ContainsKey("a029"), Is.False);
        Assert.That(midway.Values[DoubleVictory], Is.Zero);
        Assert.That(midway.Values[WeightJourney], Is.EqualTo(1.5m));
        Assert.That(midway.Values[RoadmapReady], Is.EqualTo(1));
        var reached = AchievementEngine.Calculate(source, Monday.AddDays(2));
        var journey = AchievementEngine.Evaluate(reached).Series.Single(s => s.Definition.Id == WeightJourney);
        Assert.That(journey.Earned.Select(b => b.Threshold), Is.EqualTo(new[] { 1m, 2m, 3.75m }));
        Assert.That(journey.Completed, Is.True);
        Assert.That(reached.Values[DoubleVictory], Is.EqualTo(1));
        Assert.That(reached.Values[SmallVictories], Is.EqualTo(2));
        Assert.That(reached.Values[StayingOnTarget], Is.EqualTo(1));
        source.Weights[Monday.AddMonths(1)] = 80 - direction;
        var reversed = AchievementEngine.Calculate(source, Monday.AddMonths(1));
        Assert.That(reversed.Values[WeightJourney], Is.Zero);
        Assert.That(reversed.Values[GoalGetter], Is.Zero);
        Assert.That(reversed.Values[WeightHistorian], Is.EqualTo(2));
        Assert.That(reversed.Values[ScaleCompanion], Is.EqualTo(4));
        source.Weights.Remove(Monday.AddDays(2));
        Assert.That(AchievementEngine.Calculate(source, Monday.AddMonths(1)).Values[StayingOnTarget], Is.Zero);
    }

    /// <summary>Tests the five fixed percentage bands without a manual milestone.</summary>
    /// <param name="weight">An actual chronological reading.</param>
    /// <param name="badges">Expected number of automatic badges.</param>
    [TestCase(78.01, 0)]
    [TestCase(78, 1)]
    [TestCase(76, 2)]
    [TestCase(74, 3)]
    [TestCase(72, 4)]
    [TestCase(70, 5)]
    [TestCase(69, 5)]
    public void AutomaticMilestonesStayFixedAtTheStartingMeasurement(double weight, int badges)
    {
        var source = new AchievementSources { FinalGoal = 70 };
        source.Weights[Monday] = 80;
        source.Weights[Monday.AddDays(1)] = 77;
        source.Weights[Monday.AddDays(2)] = weight;
        var snapshot = AchievementEngine.Calculate(source, Monday.AddDays(2));
        var summary = AchievementEngine.Evaluate(snapshot);
        var hunter = summary.Series.Single(s => s.Definition.Id == MilestoneHunter);
        Assert.That(hunter.Earned.Count(), Is.EqualTo(badges));
        Assert.That(snapshot.Values.ContainsKey("a029"), Is.False);
        Assert.That(snapshot.Values[DoubleVictory], Is.Zero);
        Assert.That(snapshot.Values[RoadmapReady], Is.Zero);
        Assert.That(snapshot.Values[WeightJourney], Is.LessThanOrEqualTo(10));
        Assert.That(source.Weights, Has.Count.EqualTo(3));
    }

    /// <summary>Correcting the first actual measurement replaces the origin and applicable tier list.</summary>
    [Test]
    public void CorrectedOriginRetainsTierIdentityAndReversesCompletion()
    {
        var source = new AchievementSources { FinalGoal = 80 };
        source.Weights[Monday] = 80.125;
        source.Weights[Monday.AddDays(1)] = 80;
        var before = AchievementEngine.Calculate(source, Monday.AddDays(1));
        var journey = AchievementEngine.Evaluate(before).Series.Single(s => s.Definition.Id == WeightJourney);
        Assert.That(journey.Completed, Is.True);
        Assert.That(journey.Active.Threshold, Is.EqualTo(0.125m));
        Assert.That(journey.Active.Id, Is.EqualTo("a022.b1"));
        source.Weights[Monday] = 82;
        source.Weights[Monday.AddDays(1)] = 81;
        var after = AchievementEngine.Calculate(source, Monday.AddDays(1));
        var update = AchievementEngine.Changes(before, after);
        var corrected = update.Summary.Series.Single(s => s.Definition.Id == WeightJourney);
        Assert.That(corrected.Completed, Is.False);
        Assert.That(corrected.Active.Threshold, Is.EqualTo(2));
        Assert.That(corrected.Earned.Single().Id, Is.EqualTo("a022.b1"));
        Assert.That(update.NewlyEarned, Is.Empty);
    }

    /// <summary>Invalid readings and maintenance goals cannot manufacture percentage tiers.</summary>
    [Test]
    public void InvalidAndMaintenanceMeasurementsDoNotInventProgress()
    {
        var source = new AchievementSources { FinalGoal = 75 };
        source.Weights[Monday] = double.NaN;
        source.Weights[Monday.AddDays(-1)] = 501;
        var empty = AchievementEngine.Calculate(source, Monday);
        Assert.That(empty.Values[FirstStep], Is.Zero);
        Assert.That(empty.Values[ANewBeginning], Is.EqualTo(1));
        Assert.That(empty.JourneyLimit, Is.Null);
        source.Weights[Monday] = 75;
        var same = AchievementEngine.Calculate(source, Monday);
        Assert.That(same.Values[MilestoneHunter], Is.Zero);
        Assert.That(same.Values[StayingOnTarget], Is.EqualTo(1));
        Assert.That(same.Values[WeightJourney], Is.Zero);
        Assert.That(same.Values[DoubleVictory], Is.Zero);
    }
}
