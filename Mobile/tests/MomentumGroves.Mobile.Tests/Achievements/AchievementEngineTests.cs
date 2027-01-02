using MomentumGroves.Core.Achievements;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Core.Achievements.AchievementCatalog;

namespace MomentumGroves.Mobile.Tests.Achievements;

[TestFixture]
public class AchievementEngineTests
{
    /// <summary>Checks category membership, permanent identities, increasing tiers and allowed rewards.</summary>
    [Test]
    public void CatalogueHasUniqueSeriesAndBadgeIds()
    {
        Assert.That(All, Has.Count.EqualTo(30));
        Assert.That(All.SelectMany(series => series.Badges).Sum(badge => badge.Points), Is.EqualTo(40650));
        Assert.That(All.Select(series => series.Id), Does.Not.Contain("a029"));
        Assert.That(All.Select(s => s.Id), Is.Unique);
        Assert.That(All.SelectMany(s => s.Badges).Select(b => b.Id), Is.Unique);
        Assert.That(All.GroupBy(s => s.Category).ToDictionary(g => g.Key, g => g.Count()),
            Is.EqualTo(new Dictionary<string, int> { ["Training"] = 3, ["Nutrition"] = 14, ["Weight"] = 5, ["Goals"] = 8 }));
        foreach (var item in All)
        {
            var marks = item.Badges.Select(b => b.Threshold).ToArray();
            Assert.That(marks, Is.Ordered);
            Assert.That(marks, Is.Unique);
            Assert.That(marks[0], Is.Positive);
            Assert.That(item.Badges.All(b => b.Points is >= 10 and <= 250 or 500 or 1000 or 1500), Is.True);
        }

        var masteryPoints = All.Where(s => s.Mastery).Select(s => s.Badges.Single().Points);
        Assert.That(masteryPoints, Is.EqualTo(new[] { 1000, 1000, 1000, 1000 }));
        Assert.That(All.Single(s => s.Id == GoalGetter).Badges.Single().Points, Is.EqualTo(1500));
    }

    /// <summary>Verifies exact tier transitions, accumulated points and reversible category membership.</summary>
    [Test]
    public void MealBadgesMoveOneCardBetweenViewsAndOnlyAnnounceNewEarnings()
    {
        var before = new AchievementProgress(new() { [MealLogging] = 999 });
        var after = new AchievementProgress(new() { [MealLogging] = 1000 });
        var update = AchievementEngine.Changes(before, after);
        Assert.That(update.Summary.Points, Is.EqualTo(485));
        Assert.That(update.NewlyEarned.Single().Id, Is.EqualTo("a006.b5"));
        Assert.That(AchievementEngine.Changes(after, after).NewlyEarned, Is.Empty);

        var model = new AchievementCollectionViewModel(false) { Summary = update.Summary, UnlockedOnly = true };
        model.SelectCategory("Nutrition");
        Assert.That(model.Visible.Single().Definition.Title, Is.EqualTo("Meal Logging"));
        Assert.That(model.Visible.Single().Active.Threshold, Is.EqualTo(1000));
        var decreased = AchievementEngine.Changes(after, before);
        Assert.That(decreased.NewlyEarned, Is.Empty);
        Assert.That(decreased.Summary.Points, Is.EqualTo(235));
        model.Summary = decreased.Summary;
        Assert.That(model.Visible, Is.Empty);
        model.UnlockedOnly = false;
        Assert.That(model.Visible.Single(s => s.Definition.Id == MealLogging).Earned.Count(), Is.EqualTo(4));
        Assert.That(AchievementEngine.Changes(before, after).NewlyEarned, Has.Count.EqualTo(1));
    }

    /// <summary>Checks all applicable badge thresholds just below and exactly at each tier.</summary>
    [Test]
    public void EachSupportedTierAdvancesOnlyAtItsThreshold()
    {
        foreach (var series in All.Where(s => !s.Mastery))
        {
            var earned = 0;
            foreach (var badge in series.Badges)
            {
                var before = new AchievementProgress(new() { [series.Id] = badge.Threshold - 0.001m }, 20);
                var after = new AchievementProgress(new() { [series.Id] = badge.Threshold }, 20);
                var prior = AchievementEngine.Evaluate(before).Series.Single(s => s.Definition.Id == series.Id);
                Assert.That(prior.Active, Is.EqualTo(badge));
                Assert.That(prior.Points, Is.EqualTo(earned));
                var current = AchievementEngine.Changes(before, after);
                earned += badge.Points;
                Assert.That(current.NewlyEarned.Single(), Is.EqualTo(badge));
                Assert.That(current.Summary.Points, Is.EqualTo(earned));
            }
        }
    }

    /// <summary>Ensures mastery cannot self-award or survive a lost ordinary requirement.</summary>
    /// <param name="category">Category to complete.</param>
    /// <param name="mastery">Expected special series.</param>
    [TestCase("Training", SwoleMaster)]
    [TestCase("Nutrition", MasterNutritionist)]
    [TestCase("Weight", MasterOfBalance)]
    [TestCase("Goals", LimitBreaker)]
    public void MasteryRequiresEveryOrdinarySeries(string category, string mastery)
    {
        var ordinary = All.Where(s => s.Category == category && !s.Mastery).ToArray();
        var values = ordinary.ToDictionary(s => s.Id, s => s.Badges[^1].Threshold);
        values[WeightJourney] = 0.5m;
        values[mastery] = 0;
        var full = new AchievementProgress(values, 0.5m);
        var summary = AchievementEngine.Evaluate(full);
        Assert.That(summary.Series.Single(s => s.Definition.Id == mastery).Completed, Is.True);
        foreach (var series in ordinary)
        {
            var reduced = new AchievementProgress(new(values) { [mastery] = 1, [series.Id] = 0 }, 0.5m);
            var loss = AchievementEngine.Changes(full, reduced);
            Assert.That(loss.Summary.Series.Single(s => s.Definition.Id == mastery).Completed, Is.False);
            Assert.That(loss.NewlyEarned, Is.Empty);
            Assert.That(summary.Points - loss.Summary.Points, Is.GreaterThan(1000));
            Assert.That(AchievementEngine.Changes(reduced, full).NewlyEarned.Any(b => b.Id == mastery + ".b1"), Is.True);
        }
    }

    /// <summary>Deferred IDs cannot create cards or points, even when present in an older snapshot.</summary>
    [Test]
    public void TrainingContainsOnlyActiveSeriesAndUsesBothCompletionRequirements()
    {
        var progress = new AchievementProgress(new()
        {
            [WeeklyWarrior] = 52, [IronRoutine] = 24, [FirstRep] = 1000, [IronVeteran] = 999
        });
        var before = AchievementEngine.Evaluate(progress);
        var training = new AchievementCollectionViewModel(false) { Summary = before };
        Assert.That(training.Visible.Select(item => item.Definition.Id), Is.EqualTo(new[] { IronVeteran, SwoleMaster }));
        Assert.That(before.Completed, Is.EqualTo(1));
        Assert.That(before.Series.Count, Is.EqualTo(30));
        Assert.That(before.Points, Is.EqualTo(2770));
        Assert.That(All.SelectMany(item => item.Badges).Count(), Is.EqualTo(121));

        var full = new AchievementProgress(new(progress.Values) { [IronVeteran] = 1000 });
        var update = AchievementEngine.Changes(progress, full);
        Assert.That(update.NewlyEarned.Select(b => b.Id), Is.EquivalentTo(new[] { "a004.b5", "a005.b1" }));
        Assert.That(update.Summary.Points, Is.EqualTo(4770));
        Assert.That(update.Summary.Completed, Is.EqualTo(3));
        training.Summary = update.Summary;
        training.UnlockedOnly = true;
        var unlocked = training.Visible.Select(item => item.Definition.Id);
        Assert.That(unlocked, Is.EqualTo(new[] { FirstRep, IronVeteran, SwoleMaster }));
    }

    /// <summary>On catalogue upgrade a previously blocked master can earn only the new mastery badge once.</summary>
    [Test]
    public void UpgradingEligibleTrainingHistoryAnnouncesMasteryOnce()
    {
        var complete = new AchievementProgress(new() { [FirstRep] = 1000, [IronVeteran] = 1000 });
        var upgraded = AchievementEngine.Changes(complete, complete, 1);
        Assert.That(upgraded.NewlyEarned.Single().Id, Is.EqualTo("a005.b1"));
        Assert.That(upgraded.NewlyEarned.Single().Points, Is.EqualTo(1000));
        Assert.That(AchievementEngine.Changes(complete, complete).NewlyEarned, Is.Empty);
    }

    /// <summary>Retires old rewards and announces only mastery newly available on upgrade.</summary>
    /// <param name="version">Previous catalogue version.</param>
    /// <param name="manual">Previously stored manual percentage.</param>
    /// <param name="announcements">Expected newly earned mastery count.</param>
    [TestCase(1, 25, 1)]
    [TestCase(2, 75, 1)]
    [TestCase(2, 100, 0)]
    public void UpgradeReconcilesGoalRewardsOnce(int version, int manual, int announcements)
    {
        var current = new AchievementProgress(new()
        {
            [ANewBeginning] = 1, [MilestoneHunter] = 100, [GoalGetter] = 1, [RoadmapReady] = 1,
            [StayingOnTarget] = 365, [SmallVictories] = 365, [DoubleVictory] = 1
        });
        var previous = new AchievementProgress(new(current.Values) { ["a029"] = manual });
        var update = AchievementEngine.Changes(previous, current, version);
        Assert.That(update.Summary.Points, Is.EqualTo(10 + 1900 + 1500 + 50 + 2050 + 1910 + 500 + 1000));
        Assert.That(AchievementEngine.Evaluate(previous).Points, Is.EqualTo(update.Summary.Points));
        Assert.That(update.NewlyEarned, Has.Count.EqualTo(announcements));
        Assert.That(update.NewlyEarned.Select(badge => badge.Id), Is.All.EqualTo("a033.b1"));
        Assert.That(AchievementEngine.Changes(current, current).NewlyEarned, Is.Empty);
    }

    /// <summary>Checks Monday boundaries, unique dates and historical deletion.</summary>
    [Test]
    public void SessionsUseProgrammeWeeksWithoutInventingPlans()
    {
        var monday = new DateOnly(2026, 1, 5);
        var source = new AchievementSources();
        source.Sessions.AddRange([(monday.AddDays(-1), "A"), (monday, "A"), (monday, "B"),
            (monday.AddDays(1), "A"), (monday.AddDays(2), "C"), (monday, "")]);
        var snapshot = AchievementEngine.Calculate(source, monday.AddDays(1));
        Assert.That(snapshot.Values[FirstRep], Is.EqualTo(3));
        Assert.That(snapshot.Values[IronVeteran], Is.EqualTo(2));
        source.Sessions.RemoveAt(0);
        Assert.That(AchievementEngine.Calculate(source, monday).Values[FirstRep], Is.EqualTo(2));
    }
}
