using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class NutritionCalculatorTests
{
    private static readonly NutritionProfile Profile = new(80, 75, 180, 40, "male", true, false, 4, 0, null, 1.6, 30);

    /// <summary>Checks an independently calculated Mifflin baseline and the rounded energy allocation.</summary>
    [Test]
    public void MaintenanceUsesCurrentWeightAndProteinUsesTargetWeight()
    {
        var result = NutritionCalculator.Calculate(Profile);
        Assert.That(result.Bmr, Is.EqualTo(1730));
        Assert.That(result.Maintenance, Is.EqualTo(2076));
        Assert.That(result.Target.Goals, Is.EqualTo(new Nutrients(2076, 120, 244, 69, 30)));
        Assert.That(result.MacroShares, Is.EqualTo(new[] { 23d, 47d, 30d }));
        Assert.That(result.Bmi, Is.EqualTo(24.69135802469).Within(1e-10));
        Assert.That(result.BmiCategory, Is.EqualTo("Healthy weight"));
        Assert.That(result.WeeklyLoss, Is.Null);
    }

    /// <summary>Checks activity, optional BMI, body composition and a measured deficit for a female profile.</summary>
    [Test]
    public void TrainingAndBodyCompositionChangeEnergyAndLossEstimate()
    {
        var profile = Profile with { Sex = "female", IncludeTraining = true, IncludeBmi = false, BodyFatPercent = 13, Deficit = 300 };
        var result = NutritionCalculator.Calculate(profile);
        Assert.That(result.Bmr, Is.EqualTo(1564));
        Assert.That(result.Maintenance, Is.EqualTo(2190));
        Assert.That(result.Target.Goals, Is.EqualTo(new Nutrients(1890, 120, 211, 63, 30)));
        Assert.That(result.Bmi, Is.Null);
        Assert.That(result.BmiCategory, Is.Null);
        // 10.4 kg fat mass gives equal shares of the two tissue energy densities.
        Assert.That(result.WeeklyLoss, Is.EqualTo(8.7864 / 23.55).Within(1e-12));
    }

    /// <summary>Checks the calorie floor independently of whether carbohydrate energy is sufficient.</summary>
    [Test]
    public void MinimumEnergyIsInclusiveButCannotFundNegativeCarbohydrates()
    {
        var minimum = Profile with { Deficit = 876 };
        Assert.That(NutritionCalculator.Calculate(minimum).Target.Goals, Is.EqualTo(new Nutrients(1200, 120, 90, 40, 30)));
        Assert.Throws<ArgumentException>(() => NutritionCalculator.Calculate(minimum with { Deficit = 876.01 }));
        Assert.Throws<ArgumentException>(() => NutritionCalculator.Calculate(minimum with { TargetWeight = 200 }));
    }

    /// <summary>Provides independently invalid measurements and settings for an otherwise valid profile.</summary>
    /// <returns>One rejected profile per input constraint.</returns>
    private static IEnumerable<NutritionProfile> InvalidProfiles()
    {
        yield return Profile with { Weight = 19.99 };
        yield return Profile with { Weight = 500.01 };
        yield return Profile with { Weight = double.NaN };
        yield return Profile with { TargetWeight = 19.99 };
        yield return Profile with { TargetWeight = 500.01 };
        yield return Profile with { Height = 99 };
        yield return Profile with { Height = 251 };
        yield return Profile with { Age = 17 };
        yield return Profile with { Age = 111 };
        yield return Profile with { Sex = "" };
        yield return Profile with { Sex = "other" };
        yield return Profile with { TrainingDays = -1 };
        yield return Profile with { TrainingDays = 8 };
        yield return Profile with { Deficit = double.PositiveInfinity };
        yield return Profile with { Deficit = -1 };
        yield return Profile with { ProteinFactor = 0.79 };
        yield return Profile with { ProteinFactor = 2.51 };
        yield return Profile with { FatPercent = 14 };
        yield return Profile with { FatPercent = 46 };
        yield return Profile with { BodyFatPercent = 0 };
        yield return Profile with { BodyFatPercent = 100 };
        yield return Profile with { BodyFatPercent = double.NaN };
    }

    /// <summary>Rejects invalid profiles before generating any daily targets.</summary>
    /// <param name="profile">Profile with one invalid field.</param>
    [TestCaseSource(nameof(InvalidProfiles))]
    public void InvalidProfileCannotGenerateTargets(NutritionProfile profile)
    {
        Assert.Throws<ArgumentException>(() => NutritionCalculator.Calculate(profile));
    }

    /// <summary>Checks the lower inclusive boundary of each BMI category.</summary>
    /// <param name="bmi">Body mass index.</param>
    /// <param name="category">Expected category at this boundary.</param>
    [TestCase(18.49, "Underweight")]
    [TestCase(18.5, "Healthy weight")]
    [TestCase(25, "Overweight")]
    [TestCase(30, "Obesity class I")]
    [TestCase(35, "Obesity class II")]
    [TestCase(40, "Obesity class III")]
    public void BmiBoundaries(double bmi, string category)
    {
        Assert.That(NutritionCalculator.BmiCategory(bmi), Is.EqualTo(category));
    }

    /// <summary>Checks historical snapshots with incomplete targets without manufacturing a loss estimate.</summary>
    [Test]
    public void HistoricalTargetsArePreservedWithoutRecalculation()
    {
        var target = new NutritionTarget(Profile with { BodyFatPercent = 15 }, new(null, null, null, null, null));
        var result = NutritionCalculator.Describe(target);
        Assert.That(result.Target, Is.EqualTo(target));
        Assert.That(result.MacroShares, Is.EqualTo(new double[3]));
        Assert.That(result.WeeklyLoss, Is.Null);
        var invalid = new NutritionTarget(Profile with { BodyFatPercent = 100 }, new(1800, 90, 210, 60, 25));
        Assert.That(NutritionCalculator.Describe(invalid).WeeklyLoss, Is.Null);
        Assert.That(NutritionCalculator.Bands(null, null).Select(band => band.Assessment), Is.All.Null);
    }

    /// <summary>Checks exact calorie tolerance endpoints and the first value past each endpoint.</summary>
    /// <param name="calories">Recorded daily intake.</param>
    /// <param name="assessment">Expected label for a 2000 kcal target.</param>
    [TestCase(1899, "Low")]
    [TestCase(1900, "In range")]
    [TestCase(2100, "In range")]
    [TestCase(2101, "High")]
    [TestCase(2200, "High")]
    [TestCase(2201, "Above target")]
    public void CalorieBandsRespectInclusiveUpperBounds(double calories, string assessment)
    {
        var target = new NutritionTarget(Profile, new(2000, 100, 250, 70, 30));
        var bands = NutritionCalculator.Bands(target, new(calories, 100, 250, 70, 26));
        Assert.That(bands[0], Is.EqualTo(new NutrientBand("Calories", calories, 2000, 1900, 2100, 2200, assessment)));
        Assert.That(bands[1].Good, Is.EqualTo(100));
        Assert.That(bands[4], Is.EqualTo(new NutrientBand("Fibre", 26, 30, 26, null, null, "In range")));
    }

    /// <summary>Distinguishes incomplete fibre, measured zero, missing intake and a paused assessment.</summary>
    [Test]
    public void PausedDaysAndPartialFibreRetainIntakeWithoutMisleadingAssessments()
    {
        var target = new NutritionTarget(Profile, new(2000, 140, 180, 100, 30));
        var actual = new Nutrients(1700, 60, 100, 40, 0);
        var partial = NutritionCalculator.Bands(target, actual, assessFiber: false);
        Assert.That(partial[4].Actual, Is.Zero);
        Assert.That(partial[4].Assessment, Is.Null);
        Assert.That(partial[0].Assessment, Is.EqualTo("Low"));
        Assert.That(NutritionCalculator.Bands(target, actual)[4].Assessment, Is.EqualTo("Low"));
        Assert.That(NutritionCalculator.Bands(target, actual, paused: true).Select(band => band.Assessment), Is.All.Null);
        Assert.That(NutritionCalculator.Bands(target, null).Select(band => band.Assessment), Is.All.Null);
        var legacy = NutritionCalculator.BandsForGoals(null, new(null, 100, 50, 20, 30), actual);
        Assert.That(legacy[4].Assessment, Is.Null);
        Assert.That(legacy[1].Low, Is.EqualTo(90));
    }

    /// <summary>Checks that daily goals stay paired with the right labels even before intake is logged.</summary>
    [Test]
    public void EmptyDayPreservesOrderedGoalsAndOpenEndedFibreRange()
    {
        var bands = NutritionCalculator.Bands(new NutritionTarget(Profile, new(2000, 100, 250, 70, 30)), null);
        Assert.That(bands.Select(band => band.Name), Is.EqualTo(new[] { "Calories", "Protein", "Carbohydrates", "Fat", "Fibre" }));
        Assert.That(bands.Select(band => band.Target), Is.EqualTo(new double?[] { 2000, 100, 250, 70, 30 }));
        Assert.That(bands[0].High, Is.EqualTo(2200));
        Assert.That(bands[4].High, Is.Null);
    }
}
