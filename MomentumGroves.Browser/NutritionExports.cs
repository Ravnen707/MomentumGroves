using System;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Browser;

[SupportedOSPlatform("browser")]
public static partial class NutritionExports
{
    /// <summary>Matches the selected day against the same rules as Mobile.</summary>
    /// <param name="date">ISO day.</param>
    /// <param name="dates">Comma-separated keys, or a marker for an absent document.</param>
    /// <returns>Whether assessment is paused.</returns>
    [JSExport]
    public static bool NutritionExcluded(string date, string dates)
    {
        return NutritionCalendar.Excluded(date, dates == "default" ? null : dates.Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Gets seasonal wording for a local calendar day.</summary>
    /// <param name="date">ISO day.</param>
    /// <returns>Holiday greeting if applicable.</returns>
    [JSExport]
    public static string NutritionGreeting(string date)
    {
        return NutritionCalendar.Greeting(date);
    }

    /// <summary>Advances the shared estimate for one measurement.</summary>
    /// <param name="previous">Previous estimate or NaN.</param>
    /// <param name="weight">Recorded kilograms.</param>
    /// <param name="days">Elapsed calendar days.</param>
    /// <returns>The new estimate.</returns>
    [JSExport]
    public static double WeightTrend(double previous, double weight, int days)
    {
        return WeightProgress.Trend(previous, weight, days);
    }

    /// <summary>Exposes goal selection to the weight chart and overview.</summary>
    /// <param name="current">Latest measurement or NaN.</param>
    /// <param name="final">Calculator target.</param>
    /// <param name="enabled">Whether to track milestones.</param>
    /// <param name="values">Saved milestones.</param>
    /// <returns>Next, lowest, final and active weights.</returns>
    [JSExport]
    public static double[] WeightGoals(double current, double final, bool enabled, double[] values)
    {
        var goals = WeightProgress.Goals(current, final, enabled, values);
        return [goals.Next, goals.Lowest, goals.Final, goals.Target];
    }

    /// <summary>
    /// Adapts the browser form's numeric inputs to the shared calculator.
    /// </summary>
    /// <param name="weight">Current weight in kilograms.</param>
    /// <param name="targetWeight">Planning weight in kilograms.</param>
    /// <param name="height">Height in centimetres.</param>
    /// <param name="age">Age in whole years.</param>
    /// <param name="sex">The selected sex used for the basal rate.</param>
    /// <param name="includeTraining">Whether to include the training adjustment.</param>
    /// <param name="trainingDays">Training sessions per week.</param>
    /// <param name="deficit">The desired daily calorie deficit.</param>
    /// <param name="bodyFat">Optional body-fat percentage, or NaN when absent.</param>
    /// <param name="proteinFactor">Grams of protein per kilogram of planning weight.</param>
    /// <param name="fatPercent">The percentage of target energy from fat.</param>
    /// <returns>Calculator results in display order, or an empty array for invalid input.</returns>
    [JSExport]
    public static double[] Calculate(double weight, double targetWeight, double height, double age, string sex,
        bool includeTraining, double trainingDays, double deficit, double bodyFat, double proteinFactor, double fatPercent)
    {
        if (age != Math.Truncate(age) || age < int.MinValue || age > int.MaxValue ||
            trainingDays != Math.Truncate(trainingDays) || trainingDays < int.MinValue || trainingDays > int.MaxValue)
        {
            return [];
        }

        // The browser has always calculated targets even when optional body fat is out of range.
        double? optionalBodyFat = bodyFat is >= .1 and <= 99.9 ? bodyFat : null;
        var profile = new NutritionProfile(weight, targetWeight, height, (int)age, sex, false, includeTraining,
            (int)trainingDays, deficit, optionalBodyFat, proteinFactor, fatPercent);
        try
        {
            var result = NutritionCalculator.Calculate(profile);
            var goals = result.Target.Goals;
            return [result.Bmr, NutritionCalculator.ActivityFactor(profile), result.Maintenance,
                goals.Kcal!.Value, goals.Protein!.Value, goals.Carbs!.Value, goals.Fat!.Value,
                result.Maintenance - goals.Kcal.Value, result.WeeklyLoss ?? double.NaN, goals.Fiber!.Value];
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    /// <summary>
    /// Returns browser range limits from a saved nutrition target.
    /// </summary>
    /// <param name="targetWeight">Planning weight in kilograms.</param>
    /// <param name="kcal">Calorie goal.</param>
    /// <param name="protein">Protein goal.</param>
    /// <param name="carbs">Carbohydrate goal.</param>
    /// <param name="fat">Fat goal.</param>
    /// <param name="fiber">Fibre goal.</param>
    /// <returns>Low, good, and high limits for each nutrient in argument order.</returns>
    [JSExport]
    public static double[] Ranges(double targetWeight, double kcal, double protein, double carbs, double fat, double fiber)
    {
        return NutritionCalculator.BandsForGoals(targetWeight, new(kcal, protein, carbs, fat, fiber))
            .SelectMany(band => new[] { band.Low ?? double.NaN, band.Good ?? double.PositiveInfinity, band.High ?? double.PositiveInfinity })
            .ToArray();
    }

    /// <summary>
    /// Scales the browser's five nutrient fields in their existing order.
    /// </summary>
    /// <param name="kcal">Reference calories.</param>
    /// <param name="protein">Reference protein.</param>
    /// <param name="carbs">Reference carbohydrates.</param>
    /// <param name="fat">Reference fat.</param>
    /// <param name="fiber">Reference fibre.</param>
    /// <param name="ratio">The portion size divided by the reference size.</param>
    /// <returns>The five scaled numeric values before presentation rounding.</returns>
    [JSExport]
    public static double[] Scale(double kcal, double protein, double carbs, double fat, double fiber, double ratio)
    {
        var scaled = new Nutrients(kcal, protein, carbs, fat, fiber).Scale(ratio);
        return [scaled.Kcal!.Value, scaled.Protein!.Value, scaled.Carbs!.Value, scaled.Fat!.Value, scaled.Fiber!.Value];
    }

    /// <summary>
    /// Computes the value used by the browser's adult BMI gauge.
    /// </summary>
    /// <param name="weight">Weight in kilograms.</param>
    /// <param name="height">Height in centimetres.</param>
    /// <returns>Unrounded body mass index.</returns>
    [JSExport]
    public static double BodyMassIndex(double weight, double height)
    {
        return NutritionCalculator.BodyMassIndex(weight, height);
    }
}
