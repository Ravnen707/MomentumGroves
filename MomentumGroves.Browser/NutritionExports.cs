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
    /// <summary>Adapts custom recipe ingredient measurements to the shared calculation.</summary>
    /// <param name="amount">Original portion.</param>
    /// <param name="unit">Portion unit.</param>
    /// <param name="raw">Original raw sum.</param>
    /// <param name="amounts">Ingredient quantities.</param>
    /// <param name="units">Ingredient units.</param>
    /// <returns>Adjusted portion size.</returns>
    [JSExport]
    public static double CustomAmount(double amount, string unit, double raw, double[] amounts, string[] units)
    {
        return RecipeNutrition.CustomAmount(amount, unit, raw, amounts.Zip(units));
    }

    /// <summary>Chooses a meal name when a source is added.</summary>
    /// <param name="current">Current heading.</param>
    /// <param name="source">Suggested heading.</param>
    /// <returns>The retained or suggested name.</returns>
    [JSExport]
    public static string MealName(string current, string source)
    {
        return NutritionPortions.MealName(current, source);
    }

    /// <summary>Classifies manual volume ingredients for storage.</summary>
    /// <param name="count">Ingredient count.</param>
    /// <param name="unit">Measurement unit.</param>
    /// <param name="source">Source label.</param>
    /// <param name="mode">Entry mode.</param>
    /// <returns>Whether this is a standalone manual drink.</returns>
    [JSExport]
    public static bool ManualDrink(int count, string unit, string source, string mode)
    {
        return NutritionPortions.ManualDrink(count, unit, source, mode);
    }

    /// <summary>Scales manual food totals in the same order as diary snapshots.</summary>
    /// <param name="values">Energy, protein, carbohydrate, fat and optional fibre.</param>
    /// <param name="amount">Requested amount.</param>
    /// <param name="reference">Quantity for the original totals.</param>
    /// <returns>New totals or an empty array when scaling fails.</returns>
    [JSExport]
    public static double[] ManualTotals(double[] values, double amount, double reference)
    {
        if (values.Length != 5)
        {
            return [];
        }

        var totals = NutritionPortions.ManualTotals(new(values[0], values[1], values[2], values[3],
            double.IsNaN(values[4]) ? null : values[4]), amount, reference);
        return totals == null ? [] : [totals.Kcal!.Value, totals.Protein!.Value, totals.Carbs!.Value,
            totals.Fat!.Value, totals.Fiber ?? double.NaN];
    }

    /// <summary>Validates exercise editor input before submission.</summary>
    /// <param name="text">Unmodified field text.</param>
    /// <returns>Whether the field contains a nonnegative decimal.</returns>
    [JSExport]
    public static bool ValidExerciseWeight(string text)
    {
        return Core.Training.ExerciseWeight.TryParse(text, out _);
    }

    /// <summary>Formats a measured item for diary storage.</summary>
    /// <param name="name">Ingredient name.</param>
    /// <param name="amount">Measured quantity.</param>
    /// <param name="unit">Stored unit.</param>
    /// <returns>Shared caption.</returns>
    [JSExport]
    public static string DescribeIngredient(string name, double amount, string unit)
    {
        return NutritionPortions.Describe(name, amount, unit);
    }

    /// <summary>Projects the active goal using chronological trend points.</summary>
    /// <param name="dates">ISO measurement dates.</param>
    /// <param name="trends">Smoothed weights.</param>
    /// <param name="target">Active goal.</param>
    /// <returns>Status or ISO date followed by the weekly rate.</returns>
    [JSExport]
    public static string Forecast(string[] dates, double[] trends, double target)
    {
        if (dates.Length != trends.Length)
        {
            return "unavailable";
        }

        var points = new (DateOnly Date, double Trend)[dates.Length];
        for (var index = 0; index < dates.Length; index++)
        {
            if (!DateOnly.TryParseExact(dates[index], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date))
            {
                return "unavailable";
            }

            points[index] = (date, trends[index]);
        }

        var result = WeightProgress.Forecast(points, target);
        return result.Date == null ? result.Status :
            FormattableString.Invariant($"{result.Date:yyyy-MM-dd}|{result.WeeklyRate:R}");
    }

    /// <summary>Checks a weight or milestone against the shared supported range.</summary>
    /// <param name="kilograms">Entered weight in kilograms.</param>
    /// <returns>Whether the value can be stored.</returns>
    [JSExport]
    public static bool ValidWeight(double kilograms)
    {
        return WeightProgress.Valid(kilograms);
    }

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

        double? optionalBodyFat = double.IsNaN(bodyFat) ? null : bodyFat;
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

    /// <summary>Validates five input fields in diary order and resolves blanks to zero.</summary>
    /// <param name="fields">Calories, protein, carbohydrates, fat and fibre as entered.</param>
    /// <returns>Resolved values or an empty array for invalid input.</returns>
    [JSExport]
    public static double[] NutritionInput(string[] fields)
    {
        if (fields.Length != 5)
        {
            return [];
        }

        var parsed = new double?[fields.Length];
        for (var index = 0; index < fields.Length; index++)
        {
            if (string.IsNullOrWhiteSpace(fields[index]))
            {
                continue;
            }

            if (!double.TryParse(fields[index].Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
            {
                return [];
            }

            parsed[index] = value;
        }

        var values = NutrientValue.ResolveInput(new(parsed[0], parsed[1], parsed[2], parsed[3], parsed[4]));
        return NutrientValue.IsValid(values)
            ? [values.Kcal!.Value, values.Protein!.Value, values.Carbs!.Value, values.Fat!.Value, values.Fiber!.Value]
            : [];
    }

    /// <summary>Formats a food field or daily overview amount without changing its source.</summary>
    /// <param name="value">The unrounded measurement.</param>
    /// <param name="overview">Whether to use diary overview precision.</param>
    /// <returns>The rounded display value or NaN for an unavailable amount.</returns>
    [JSExport]
    public static double DisplayNutrition(double value, bool overview)
    {
        return (overview ? NutritionPrecision.DisplayAmount(value) : NutritionPrecision.Field(value)) ?? double.NaN;
    }

    /// <summary>Calculates a diary contribution for two quantities in the same unit.</summary>
    /// <param name="value">The source nutrient.</param>
    /// <param name="quantity">The requested quantity.</param>
    /// <param name="referenceQuantity">The source quantity.</param>
    /// <returns>The unrounded contribution or NaN for an invalid amount.</returns>
    [JSExport]
    public static double Portion(double value, double quantity, double referenceQuantity)
    {
        return NutritionPortions.Scale(value, quantity, referenceQuantity) ?? double.NaN;
    }

    /// <summary>Calculates the library preview using the same basis as the serving API.</summary>
    /// <param name="values">Five source measurements in diary order.</param>
    /// <param name="quantity">The desired serving weight or volume.</param>
    /// <param name="referenceQuantity">The source weight or volume.</param>
    /// <returns>Unrounded measurements or an empty array for invalid quantities.</returns>
    [JSExport]
    public static double[] Serving(double[] values, double quantity, double referenceQuantity)
    {
        if (values.Length != 5)
        {
            return [];
        }

        try
        {
            var result = ServingRules.Calculate(new(values[0], values[1], values[2], values[3], values[4]),
                referenceQuantity, quantity);
            return [result.Kcal!.Value, result.Protein!.Value, result.Carbs!.Value, result.Fat!.Value, result.Fiber!.Value];
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Checks an explicitly entered serving count.</summary>
    /// <param name="count">The requested number of servings.</param>
    /// <returns>Whether the count is a supported positive integer.</returns>
    [JSExport]
    public static bool WholeServings(double count)
    {
        return NutritionPortions.WholeServings(count).HasValue;
    }

    /// <summary>Converts a recipe between its measured unit and pieces.</summary>
    /// <param name="amount">The current portion.</param>
    /// <param name="size">The measured size of one recipe.</param>
    /// <param name="toPieces">Whether the destination is pieces.</param>
    /// <returns>The converted amount or NaN for invalid quantities.</returns>
    [JSExport]
    public static double RecipeAmount(double amount, double size, bool toPieces)
    {
        return NutritionPortions.ConvertRecipeAmount(amount, size, toPieces) ?? double.NaN;
    }

    /// <summary>Compares a requested recipe portion with its snapshot.</summary>
    /// <param name="original">The original quantity.</param>
    /// <param name="originalUnit">The original unit.</param>
    /// <param name="amount">The requested quantity.</param>
    /// <param name="unit">The requested unit.</param>
    /// <param name="size">The recipe size when measured.</param>
    /// <param name="recipeUnit">The recipe measurement unit.</param>
    /// <returns>The multiplier or NaN for incompatible measurements.</returns>
    [JSExport]
    public static double RecipeFactor(double original, string originalUnit, double amount, string unit,
        double size, string recipeUnit)
    {
        return NutritionPortions.RecipeMultiplier(original, originalUnit, amount, unit, size, recipeUnit) ?? double.NaN;
    }

    /// <summary>Totals diary snapshots or recipe ingredients while retaining unknown fibre and partial subtotals.</summary>
    /// <param name="measurements">Five consecutive values per entry with NaN for unknown fibre.</param>
    /// <param name="ingredientAmounts">Measured recipe quantities, or an empty array for already scaled portions.</param>
    /// <returns>Five totals with NaN for unknown fibre, or an empty array for mismatched inputs.</returns>
    [JSExport]
    public static double[] NutritionTotals(double[] measurements, double[] ingredientAmounts)
    {
        if (measurements.Length % 5 != 0 ||
            ingredientAmounts.Length != 0 && ingredientAmounts.Length != measurements.Length / 5)
        {
            return [];
        }

        var portions = Enumerable.Range(0, measurements.Length / 5).Select(index =>
        {
            var offset = index * 5;
            var fiber = measurements[offset + 4];
            return new Nutrients(measurements[offset], measurements[offset + 1], measurements[offset + 2],
                measurements[offset + 3], double.IsNaN(fiber) ? null : fiber);
        });
        var totals = ingredientAmounts.Length == 0
            ? NutrientValue.Summarize(portions).Totals
            : RecipeNutrition.Calculate(ingredientAmounts.Zip(portions));
        return [totals.Kcal ?? double.NaN, totals.Protein ?? double.NaN, totals.Carbs ?? double.NaN,
            totals.Fat ?? double.NaN, totals.Fiber ?? double.NaN];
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
