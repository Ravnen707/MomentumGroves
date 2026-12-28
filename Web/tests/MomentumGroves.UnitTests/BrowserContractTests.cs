using System.Runtime.Versioning;
using MomentumGroves.Browser;
using NUnit.Framework;

namespace MomentumGroves.UnitTests;

/// <summary>
/// Exercises the managed side of the Browser export contract, including array layout and error sentinels.
/// </summary>
[SupportedOSPlatform("browser")]
public class BrowserContractTests
{
    /// <summary>
    /// Checks field ordering, decimal separators, blank inputs and unrounded serving results.
    /// </summary>
    [Test]
    public void ServingPrecisionSurvivesPresentation()
    {
        var fields = NutritionExports.NutritionInput(["12,34", " ", "2.5", "1", ""]);
        Assert.That(fields, Is.EqualTo(new[] { 12.34, 0, 2.5, 1, 0 }));
        var serving = NutritionExports.Serving(fields, 10, 100);
        Assert.That(serving, Is.EqualTo(new[] { 1.234, 0, .25, .1, 0 }).Within(1e-12));
        Assert.That(NutritionExports.DisplayNutrition(serving[0], false), Is.EqualTo(1.23));
        Assert.That(NutritionExports.DisplayNutrition(serving[0], true), Is.EqualTo(1.2));
        Assert.That(NutritionExports.Portion(serving[0], 3, 1), Is.EqualTo(3.702).Within(1e-12));
        Assert.That(NutritionExports.Scale(1.234, 2, 3, 4, 5, 3), Is.EqualTo(new[] { 3.702, 6, 9, 12, 15 }).Within(1e-12));
    }

    /// <summary>
    /// Rejects an invalid field without returning a partial vector.
    /// </summary>
    /// <param name="field">Invalid fibre input.</param>
    [TestCase("-0.01")]
    [TestCase("NaN")]
    [TestCase("1e400")]
    [TestCase("1,2.3")]
    public void InvalidInputRejectsTheEntireVector(string field)
    {
        Assert.That(NutritionExports.NutritionInput(["1", "2", "3", "4", field]), Is.Empty);
    }

    /// <summary>
    /// Distinguishes malformed payloads and incompatible units from valid conversions.
    /// </summary>
    [Test]
    public void InvalidPayloadsReturnExplicitSentinels()
    {
        Assert.That(NutritionExports.NutritionInput([]), Is.Empty);
        Assert.That(NutritionExports.Serving([1], 1, 100), Is.Empty);
        Assert.That(NutritionExports.Serving([1, 2, 3, 4, 5], 10, 0), Is.Empty);
        Assert.That(NutritionExports.NutritionTotals([1], []), Is.Empty);
        Assert.That(NutritionExports.NutritionTotals([1, 2, 3, 4, 5], [1, 2]), Is.Empty);
        Assert.That(NutritionExports.Portion(1, 2, 0), Is.NaN);
        Assert.That(NutritionExports.WholeServings(1.5), Is.False);
        Assert.That(NutritionExports.WholeServings(3), Is.True);
        Assert.That(NutritionExports.RecipeAmount(200, 100, true), Is.EqualTo(2));
        Assert.That(NutritionExports.RecipeAmount(2, 100, false), Is.EqualTo(200));
        Assert.That(NutritionExports.RecipeFactor(100, "g", 50, "ml", 100, "g"), Is.NaN);
        Assert.That(NutritionExports.RecipeFactor(100, "g", 50, "g", 100, "g"), Is.EqualTo(.5));
    }

    /// <summary>
    /// Preserves nullable historical fibre through flat diary and recipe arrays.
    /// </summary>
    [Test]
    public void AggregationDistinguishesUnknownFromKnownZero()
    {
        double[] first = [100, 10, 20, 1, double.NaN];
        double[] both = [.. first, 20, 2, 4, 2, 3];
        Assert.That(NutritionExports.NutritionTotals(first, [100])[4], Is.NaN);
        Assert.That(NutritionExports.NutritionTotals(both, []), Is.EqualTo(new double[] { 120, 12, 24, 3, 3 }));
        Assert.That(NutritionExports.NutritionTotals(both, [50, 200]), Is.EqualTo(new[] { 90, 9, 18, 4.5, 6 }));
    }

    /// <summary>
    /// Rejects invalid numeric arguments before integer narrowing or target calculation.
    /// </summary>
    /// <param name="age">Age in years.</param>
    /// <param name="days">Training days per week.</param>
    [TestCase(30.5, 2)]
    [TestCase(30, 2.5)]
    [TestCase(double.PositiveInfinity, 2)]
    [TestCase(double.NegativeInfinity, 2)]
    [TestCase(30, double.NegativeInfinity)]
    [TestCase(30, double.PositiveInfinity)]
    [TestCase(-1, 2)]
    public void InvalidCalculatorArgumentsReturnNoTargets(double age, double days)
    {
        Assert.That(NutritionExports.Calculate(85, 75, 180, age, "male", true, days, 500, 20, 2, 30), Is.Empty);
    }
}
