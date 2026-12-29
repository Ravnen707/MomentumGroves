using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Core.Training;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class SharedNutritionTests
{
    /// <summary>Distinguishes new empty input from historical incomplete and absent fibre.</summary>
    [Test]
    public void EmptyInputAndHistoricalFibreHaveDifferentMeanings()
    {
        var unknown = new Nutrients(null, null, null, null, null);
        var resolved = NutrientValue.ResolveInput(unknown);
        Assert.That(resolved, Is.EqualTo(new Nutrients(0, 0, 0, 0, 0)));
        Assert.That(NutrientValue.Summarize([resolved]).CompleteFiber, Is.True);
        Assert.That(NutrientValue.Summarize([unknown]).Totals.Fiber, Is.Null);
        var partial = NutrientValue.Summarize([unknown, resolved with { Fiber = 1.234 }]);
        Assert.That(partial.CompleteFiber, Is.False);
        Assert.That(partial.Totals.Fiber, Is.EqualTo(1.234));
    }

    /// <summary>Checks invalid nutrient values even when every other field was omitted.</summary>
    /// <param name="value">An invalid numeric input.</param>
    [TestCase(-0.001)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void InvalidInputCannotBecomeZero(double value)
    {
        var input = NutrientValue.ResolveInput(new(null, null, null, null, value));
        Assert.That(NutrientValue.IsValid(input), Is.False);
    }

    /// <summary>Checks measured yield, independent volume and whole mixed recipes.</summary>
    [Test]
    public void MixedUnitsRequireExplicitWeightForGramPortions()
    {
        Assert.That(RecipeNutrition.Measurement([(100, "ml"), (50, "ml")], null), Is.EqualTo((150d, "ml")));
        Assert.That(RecipeNutrition.Measurement([(100, "ml"), (50, "g")], null), Is.EqualTo((1d, "pc")));
        Assert.That(RecipeNutrition.Measurement([(100, "ml"), (50, "g")], 135), Is.EqualTo((135d, "g")));
        Assert.Throws<ArgumentException>(() => RecipeNutrition.Validate("Soup", 135, [2, null, 2]));
        Assert.DoesNotThrow(() => RecipeNutrition.Validate("Soup", 135, [2, null, null]));
    }

    /// <summary>Checks that valid weigh-ins and targets include both endpoints.</summary>
    [Test]
    public void MilestonesUseValidWeightsBelowTheCurrentMeasurement()
    {
        Assert.That(WeightProgress.Valid(20), Is.True);
        Assert.That(WeightProgress.Valid(500), Is.True);
        Assert.That(WeightProgress.Valid(19.99), Is.False);
        Assert.That(WeightProgress.Valid(500.01), Is.False);
        Assert.That(WeightProgress.Valid(double.NaN), Is.False);
        var goals = WeightProgress.Goals(90, 70, true, [91, 90, 80, 85, 19]);
        Assert.That(goals, Is.EqualTo((85d, 80d, 70d, 85d)));
        Assert.That(WeightProgress.Goals(90, 70, false, [85]).Target, Is.EqualTo(70));
        Assert.That(WeightProgress.Trend(90, 80, 2), Is.EqualTo(88.1).Within(1e-12));
    }

    /// <summary>Checks the full Monday to Sunday training interval across New Year.</summary>
    [Test]
    public void TrainingWeekDoesNotResetInTheMiddleOfTheWeek()
    {
        var monday = new DateOnly(2025, 12, 29);
        Assert.That(TrainingWeek.Start(new DateOnly(2026, 1, 4)), Is.EqualTo(monday));
        Assert.That(TrainingWeek.Start(new DateOnly(2026, 1, 5)), Is.EqualTo(monday.AddDays(7)));
    }

    /// <summary>Checks recurring and one-time exclusions separately from the weekly completion calendar.</summary>
    [Test]
    public void NutritionDaysOffRespectTheSavedCalendar()
    {
        Assert.That(NutritionCalendar.Excluded("2027-01-01", null), Is.True);
        Assert.That(NutritionCalendar.Excluded("2027-01-01", []), Is.False);
        Assert.That(NutritionCalendar.Excluded("2028-02-29", ["02-29"]), Is.True);
        Assert.That(NutritionCalendar.Excluded("2027-06-15", ["2026-06-15"]), Is.False);
        Assert.That(NutritionCalendar.Excluded("2026-06-15", ["2026-06-15"]), Is.True);
    }

    /// <summary>Checks recurring dates against a leap calendar and rejects malformed or nonexistent dates.</summary>
    /// <param name="key">Calendar setting supplied by an editor.</param>
    /// <param name="valid">Whether the day can occur.</param>
    [TestCase("02-29", true)]
    [TestCase("2024-02-29", true)]
    [TestCase("2025-02-29", false)]
    [TestCase("02-30", false)]
    [TestCase("1-1", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void CalendarValidationDistinguishesRecurringDatesFromSpecificYears(string? key, bool valid)
    {
        Assert.That(NutritionCalendar.Valid(key!), Is.EqualTo(valid));
    }

    /// <summary>Checks holiday messages independently of opt-out settings and the absence of a general greeting.</summary>
    [Test]
    public void SeasonalMessagesDoNotEnableDisabledExclusions()
    {
        Assert.That(NutritionCalendar.Greeting("2026-12-24"), Does.Contain("Merry Christmas"));
        Assert.That(NutritionCalendar.Greeting("2026-12-31"), Does.Contain("New Year’s Eve"));
        Assert.That(NutritionCalendar.Greeting("2027-01-01"), Does.Contain("Happy New Year!"));
        Assert.That(NutritionCalendar.Greeting("2027-01-02"), Is.Empty);
        Assert.That(NutritionCalendar.Greeting("01-01"), Is.Empty);
        Assert.That(NutritionCalendar.Excluded("01-01", null), Is.False);
        Assert.That(NutritionCalendar.Excluded("2026-12-24", []), Is.False);
    }

    /// <summary>Checks first weigh-in, same-day corrections, missing targets and completed milestones.</summary>
    [Test]
    public void WeightGoalsNeverPointBackToAnAlreadyReachedWeight()
    {
        Assert.That(WeightProgress.Trend(double.NaN, 82.3, 0), Is.EqualTo(82.3));
        Assert.That(WeightProgress.Trend(82, 70, 0), Is.EqualTo(82));
        var pending = WeightProgress.Goals(double.NaN, 65, true, [75, 80]);
        Assert.That(pending.Target, Is.EqualTo(80));
        var reached = WeightProgress.Goals(65, 65, true, [65, 75]);
        Assert.That(reached.Next, Is.NaN);
        Assert.That(reached.Target, Is.NaN);
        var absent = WeightProgress.Goals(65, double.NaN, false, []);
        Assert.That(absent.Lowest, Is.NaN);
        Assert.That(absent.Final, Is.NaN);
        Assert.That(absent.Target, Is.NaN);
    }

    /// <summary>Checks kilojoule conversion and rejects invalid measured energy without substituting zero.</summary>
    [Test]
    public void EnergyConversionPreservesUnknownAndFractionalAmounts()
    {
        Assert.That(NutrientValue.Kilocalories(null), Is.Null);
        Assert.That(NutrientValue.Kilocalories(-1), Is.Null);
        Assert.That(NutrientValue.Kilocalories(double.PositiveInfinity), Is.Null);
        Assert.That(NutrientValue.Kilocalories(0), Is.Zero);
        Assert.That(NutrientValue.Kilocalories(6.276), Is.EqualTo(1.5).Within(1e-14));
        Assert.That(NutrientValue.Summarize([]).CompleteFiber, Is.False);
        var historical = NutrientValue.Summarize([new(2, 0, 0, 0, 1), new(1, 0, 0, 0, 2)]);
        Assert.That(historical.Totals, Is.EqualTo(new Nutrients(3, 0, 0, 0, 3)));
        Assert.That(historical.CompleteFiber, Is.True);
    }

    /// <summary>Checks that a historical portion preserves each missing measurement independently.</summary>
    [Test]
    public void ScalingOnlyKnownFibreLeavesOtherNutrientsUnknown()
    {
        var historical = new Nutrients(null, null, null, null, 2);
        Assert.That(historical.Scale(.5), Is.EqualTo(new Nutrients(null, null, null, null, 1)));
    }

    /// <summary>Rejects invalid saved food references even alongside valid manual ingredients.</summary>
    /// <param name="foodId">Invalid reference to a saved ingredient.</param>
    [TestCase(0)]
    [TestCase(-1)]
    public void RecipeRejectsNonPositiveFoodReference(long foodId)
    {
        Assert.Throws<ArgumentException>(() => RecipeNutrition.Validate("Soup", null, [null, foodId]));
    }

    /// <summary>Checks parsing against the unsigned decimal editor contract.</summary>
    /// <param name="text">Raw editor value.</param>
    /// <param name="accepted">Whether the input represents a supported load.</param>
    [TestCase("0", true)]
    [TestCase(" 12,5 ", true)]
    [TestCase("-1", false)]
    [TestCase("1e2", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    [TestCase("NaN", false)]
    public void ExerciseWeightRejectsMalformedInput(string? text, bool accepted)
    {
        Assert.That(ExerciseWeight.TryParse(text, out var value), Is.EqualTo(accepted));
        if (accepted)
        {
            Assert.That(value, Is.EqualTo(text == "0" ? 0m : 12.5m));
        }
    }

    /// <summary>Checks time windows, goal direction, weekly rate and projected date.</summary>
    [Test]
    public void ForecastUsesRecentMeasuredTrend()
    {
        var start = new DateOnly(2026, 1, 1);
        var points = Enumerable.Range(0, 6).Select(index => (start.AddDays(index * 4), 90d - index)).ToArray();
        var result = WeightProgress.Forecast(points, 80);
        Assert.That(result.Date, Is.EqualTo(new DateOnly(2026, 2, 10)));
        Assert.That(result.WeeklyRate, Is.EqualTo(-1.75));
        Assert.That(WeightProgress.Forecast(points, 85).Status, Is.EqualTo("reached"));
        Assert.That(WeightProgress.Forecast(points, double.NaN).Date, Is.Null);
        var shortSpan = points.Select((point, index) => (start.AddDays(index), point.Item2));
        Assert.That(WeightProgress.Forecast(shortSpan, 80).Status, Is.EqualTo("insufficient"));
        var slow = points.Select((point, index) => (point.Item1, 90 - index * 0.05));
        Assert.That(WeightProgress.Forecast(slow, 70).Status, Is.EqualTo("unavailable"));
        var late = points.Select((point, index) => (DateOnly.MaxValue.AddDays(index * 4 - 20), point.Item2));
        Assert.That(WeightProgress.Forecast(late, 80).Status, Is.EqualTo("unavailable"));
        Assert.That(WeightProgress.Forecast(points.Take(5), 80).Status, Is.EqualTo("insufficient"));
        Assert.That(WeightProgress.Forecast(points.Append((start.AddDays(81), 84d)), 80).Status, Is.EqualTo("insufficient"));
        Assert.That(WeightProgress.Forecast(points.Select(point => (point.Item1, 90d)), 80).Status, Is.EqualTo("stalled"));
    }

    /// <summary>Checks finished yield and preserves the portion for incomparable ingredient units.</summary>
    [Test]
    public void RecipeCustomizationUsesComparableUnitsOnly()
    {
        Assert.That(RecipeNutrition.CustomAmount(150, "g", 100, [(50, "g"), (30, "g")]), Is.EqualTo(120));
        Assert.That(RecipeNutrition.CustomAmount(150, "g", 100, [(50, "g"), (30, "ml")]), Is.EqualTo(150));
        Assert.That(NutritionPortions.Describe("Milk", 1.234567, "ml"), Is.EqualTo("Milk (1.235 ml)"));
    }
}
