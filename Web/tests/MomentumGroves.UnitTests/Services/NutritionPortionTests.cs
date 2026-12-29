using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public class NutritionPortionTests
{
    /// <summary>Checks representable final answers when the intermediate product or ratio cannot fit in a double.</summary>
    /// <param name="value">Measured nutrient.</param>
    /// <param name="quantity">Portion amount.</param>
    /// <param name="basis">Reference amount.</param>
    /// <param name="expected">Exact mathematical result to double precision.</param>
    [TestCase(1e300, 1e100, 1e200, 1e200)]
    [TestCase(1e-300, 1e-100, 1e-200, 1e-200)]
    [TestCase(1e-300, 1e200, 1e-200, 1e100)]
    [TestCase(1e300, 1e-200, 1e200, 1e-100)]
    [TestCase(1e-200, 1e-110, 1, 1e-310)]
    public void FinalResultSurvivesIntermediateRangeLoss(double value, double quantity, double basis, double expected)
    {
        var tolerance = Math.Max(double.Epsilon, expected * 1e-14);
        Assert.That(NutritionPortions.Scale(value, quantity, basis), Is.EqualTo(expected).Within(tolerance));
        var portion = NutritionPortions.FromBasis(new(value, 0, null, null, null), quantity, basis);
        Assert.That(portion.Kcal, Is.EqualTo(expected).Within(tolerance));
        Assert.That(portion.Protein, Is.Zero);
        Assert.That(portion.Fiber, Is.Null);
    }

    /// <summary>Checks invalid nutrient measurements, impossible ratios and unrepresentable final amounts.</summary>
    /// <param name="value">Input nutrient.</param>
    /// <param name="quantity">Requested amount.</param>
    /// <param name="basis">Reference amount.</param>
    [TestCase(-1, 1, 100)]
    [TestCase(double.NaN, 1, 1)]
    [TestCase(double.PositiveInfinity, 1, 1)]
    [TestCase(1, 0, 100)]
    [TestCase(0, 100, -1)]
    [TestCase(1, double.NaN, 100)]
    [TestCase(1, 100, double.PositiveInfinity)]
    [TestCase(double.MaxValue, 2, 1)]
    [TestCase(double.Epsilon, 1, 2)]
    public void InvalidPortionsAreNeverAcceptedAsZero(double value, double quantity, double basis)
    {
        Assert.That(NutritionPortions.Scale(value, quantity, basis), Is.Null);
        Assert.Throws<ArgumentException>(() => ServingRules.Calculate(new(value, 0, 0, 0, null), basis, quantity));
    }

    /// <summary>Checks unknown, zero and unchanged values and missing mandatory calculated fields.</summary>
    [Test]
    public void OnlyUnknownFibreMayRemainMissingFromAServing()
    {
        var basis = new Nutrients(12.34, 3, 0, 2, null);
        Assert.That(basis.Scale(0.5), Is.EqualTo(new Nutrients(6.17, 1.5, 0, 1, null)));
        Assert.That(NutritionPortions.Scale(null, 50, 100), Is.Null);
        Assert.That(NutritionPortions.Scale(0, 50, 100), Is.Zero);
        Assert.That(NutritionPortions.Scale(1.234, 100, 100), Is.EqualTo(1.234));
        Assert.That(ServingRules.Calculate(basis, 100, 10).Kcal, Is.EqualTo(1.234).Within(1e-12));
        Assert.That(ServingRules.Scale(basis, 100, 10), Is.EqualTo(new Nutrients(1.23, .3, 0, .2, null)));
        Assert.Throws<ArgumentException>(() => ServingRules.Calculate(basis with { Carbs = null }, 100, 10));
        Assert.Throws<ArgumentException>(() => ServingRules.Calculate(basis with { Fat = null }, 100, 10));
    }

    /// <summary>Separates decimal field presentation from one-place diary presentation and retained measurements.</summary>
    [Test]
    public void PresentationPreservesMidpointSemanticsAndUnknownValues()
    {
        Assert.That(ServingRules.Field(1.005), Is.EqualTo(1.01));
        Assert.That(NutritionPrecision.Field(Math.BitDecrement(1.005)), Is.EqualTo(1));
        Assert.That(NutritionPrecision.Field(double.MaxValue), Is.EqualTo(double.MaxValue));
        Assert.That(NutritionPrecision.DisplayAmount(1.25), Is.EqualTo(1.3));
        Assert.That(NutritionPrecision.DisplayAmount(Math.BitDecrement(1.25)), Is.EqualTo(1.2));
        Assert.That(NutritionPrecision.DisplayAmount(double.MaxValue), Is.EqualTo(double.MaxValue));
        Assert.That(NutritionPrecision.DisplayAmount(null), Is.Null);
        Assert.That(NutritionPrecision.DisplayAmount(-1), Is.Null);
        Assert.That(NutritionPrecision.DisplayAmount(double.NaN), Is.Null);
        Assert.That(NutritionPrecision.DisplayAmount(double.PositiveInfinity), Is.Null);
    }

    /// <summary>Checks safe integer bounds and limits tolerance to quantities derived by scaling.</summary>
    [Test]
    public void EnteredServingCountsMustBeExact()
    {
        Assert.That(NutritionPortions.WholeServings(1), Is.EqualTo(1));
        Assert.That(NutritionPortions.WholeServings(9007199254740991d), Is.EqualTo(9007199254740991d));
        Assert.That(NutritionPortions.WholeServings(9007199254740992d), Is.Null);
        Assert.That(NutritionPortions.WholeServings(0), Is.Null);
        Assert.That(NutritionPortions.WholeServings(double.NaN), Is.Null);
        Assert.That(NutritionPortions.WholeServings(double.PositiveInfinity), Is.Null);
        Assert.That(NutritionPortions.WholeServings(Math.BitIncrement(3d)), Is.Null);
        Assert.That(NutritionPortions.WholeServings(Math.BitIncrement(3d), scaled: true), Is.EqualTo(3));
        Assert.That(NutritionPortions.WholeServings(3.000000002, scaled: true), Is.Null);
        Assert.That(NutritionPortions.WholeServings(1.5, scaled: true), Is.Null);
    }

    /// <summary>Checks reversible piece equivalents and rejects unsupported changes between mass and volume.</summary>
    /// <param name="unit">Measured unit of the whole recipe.</param>
    [TestCase("g")]
    [TestCase("ml")]
    public void HalfRecipeAndDoublePortionUseTheDeclaredUnit(string unit)
    {
        var other = unit == "g" ? "ml" : "g";
        Assert.That(NutritionPortions.ConvertRecipeAmount(125, 250, true), Is.EqualTo(.5));
        Assert.That(NutritionPortions.ConvertRecipeAmount(.5, 250, false), Is.EqualTo(125));
        Assert.That(NutritionPortions.RecipeMultiplier(125, unit, 1, "pc", 250, unit), Is.EqualTo(2));
        Assert.That(NutritionPortions.RecipeMultiplier(2, "pc", 250, unit, 250, unit), Is.EqualTo(.5));
        Assert.That(NutritionPortions.RecipeMultiplier(125, unit, 250, unit, null, null), Is.EqualTo(2));
        Assert.That(NutritionPortions.RecipeMultiplier(125, unit, 250, other, 250, unit), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(125, unit, 1, "pc", 250, other), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(1, "pc", 125, other, 250, unit), Is.Null);
    }

    /// <summary>Rejects absent, invalid or ambiguous sizes and units before deriving a multiplier.</summary>
    [Test]
    public void InvalidRecipeMeasurementsCannotCreatePortions()
    {
        Assert.That(NutritionPortions.RecipeMultiplier(0, "g", 1, "pc", 10, "g"), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(10, "g", -1, "g", null, null), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(10, "oz", 1, "oz", null, null), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(10, "g", 1, "pc", null, "g"), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(10, "g", 1, "pc", 0, "g"), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(10, "g", 1, "pc", 100, "pc"), Is.Null);
        Assert.That(NutritionPortions.ConvertRecipeAmount(0, 1, true), Is.Null);
        Assert.That(NutritionPortions.ConvertRecipeAmount(1, double.NaN, false), Is.Null);
        Assert.That(NutritionPortions.ConvertRecipeAmount(double.Epsilon, 2, true), Is.Null);
        Assert.That(NutritionPortions.ConvertRecipeAmount(double.MaxValue, 2, false), Is.Null);
        Assert.That(RecipeNutrition.Measurement([(1, "oz")], 50), Is.Null);
        Assert.That(RecipeNutrition.Measurement([(0, "ml")], 50), Is.Null);
        Assert.That(RecipeNutrition.Measurement([(1, "g")], -1), Is.Null);
        Assert.That(RecipeNutrition.Measurement([(double.MaxValue, "g"), (double.MaxValue, "g")], null), Is.Null);
    }

    /// <summary>Checks range loss in a ratio and in an intermediate piece equivalent.</summary>
    [Test]
    public void RecipeMultiplierRejectsOnlyUnrepresentableFinalRatios()
    {
        Assert.That(NutritionPortions.RecipeMultiplier(double.Epsilon, "g", 1, "g", null, null), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(1, "pc", double.Epsilon, "ml", 2, "ml"), Is.Null);
        Assert.That(NutritionPortions.RecipeMultiplier(1e-300, "pc", 1e-300, "ml", 1e300, "ml"),
            Is.EqualTo(1e-300).Within(1e-314));
    }
}
