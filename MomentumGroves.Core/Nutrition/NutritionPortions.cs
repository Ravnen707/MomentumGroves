using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

/// <summary>Quantity rules for nutrition measured in a single, consistent unit.</summary>
public static class NutritionPortions
{
    /// <summary>Retains user-entered meal names when adding a source.</summary>
    /// <param name="current">Current meal name.</param>
    /// <param name="source">Suggested source name.</param>
    /// <returns>The current name or the suggestion for a blank field.</returns>
    public static string MealName(string? current, string source)
    {
        return string.IsNullOrWhiteSpace(current) ? source : current;
    }

    /// <summary>Identifies a standalone manual volume with a per-100 ml basis in a meal draft.</summary>
    /// <param name="count">Number of ingredients.</param>
    /// <param name="unit">Common unit or null for mixed measurements.</param>
    /// <param name="source">First ingredient origin.</param>
    /// <param name="mode">First ingredient measurement mode.</param>
    /// <returns>Whether to persist a drink when a density is available.</returns>
    public static bool ManualDrink(int count, string? unit, string? source, string? mode)
    {
        return count == 1 && unit == "ml" && (source is "Manual entry" or "Manuel registrering") && mode == "search";
    }

    /// <summary>Scales the entered nutrition from a fixed manual portion without display rounding.</summary>
    /// <param name="basis">Totals entered at the reference quantity.</param>
    /// <param name="amount">New quantity.</param>
    /// <param name="reference">Original quantity.</param>
    /// <returns>Proportional totals or null for an unusable result.</returns>
    public static Nutrients? ManualTotals(Nutrients basis, double amount, double reference)
    {
        var scaled = new Nutrients(Scale(basis.Kcal, amount, reference), Scale(basis.Protein, amount, reference),
            Scale(basis.Carbs, amount, reference), Scale(basis.Fat, amount, reference), Scale(basis.Fiber, amount, reference));
        return NutrientValue.IsValid(scaled) && (basis.Fiber == null || scaled.Fiber != null) ? scaled : null;
    }

    /// <summary>Formats a diary description without changing the saved quantity.</summary>
    /// <param name="name">Ingredient name.</param>
    /// <param name="amount">Measured quantity.</param>
    /// <param name="unit">Stored unit.</param>
    /// <returns>Invariant ingredient caption.</returns>
    public static string Describe(string name, double? amount, string unit)
    {
        return FormattableString.Invariant($"{name} ({amount:0.###} {unit})");
    }

    /// <summary>Upper bound for top-level grams and nutrients in the Mobile diary save RPC.</summary>
    public const double MaximumDiaryValue = 1e100;

    // Web's servingMealItem requires Number.isSafeInteger for counts shared through diary snapshots.
    private const double MaximumExactCount = 9_007_199_254_740_991d;
    private const double ScaledServingCountTolerance = 1e-9;

    /// <summary>Checks the measured quantity used as a portion or reference size.</summary>
    /// <param name="quantity">The measured quantity.</param>
    /// <returns>True for finite positive quantities.</returns>
    public static bool IsPositive(double quantity)
    {
        return double.IsFinite(quantity) && quantity > 0;
    }

    /// <summary>Scales known nutrients using the serving library's ratio-first arithmetic.</summary>
    /// <param name="source">Nutrition for the reference quantity, including any unavailable measurements.</param>
    /// <param name="quantity">The desired quantity in the same unit.</param>
    /// <param name="referenceQuantity">The measured quantity represented by the source.</param>
    /// <returns>Unrounded nutrition on the requested basis.</returns>
    /// <exception cref="ArgumentException">A quantity, known nutrient or scaled amount is invalid.</exception>
    public static Nutrients FromBasis(Nutrients source, double quantity, double referenceQuantity)
    {
        if (!IsPositive(quantity) || !IsPositive(referenceQuantity))
        {
            throw new ArgumentException("Enter valid positive quantities in the same unit.");
        }

        var ratio = quantity / referenceQuantity;
        return new(ScaleKnown(source.Kcal, ratio, quantity, referenceQuantity),
            ScaleKnown(source.Protein, ratio, quantity, referenceQuantity),
            ScaleKnown(source.Carbs, ratio, quantity, referenceQuantity),
            ScaleKnown(source.Fat, ratio, quantity, referenceQuantity),
            ScaleKnown(source.Fiber, ratio, quantity, referenceQuantity));
    }

    /// <summary>Preserves unknowns and retries an unrepresentable ratio using the original quantities.</summary>
    /// <param name="value">One source measurement.</param>
    /// <param name="ratio">The portion ratio shared by the five nutrients.</param>
    /// <param name="quantity">The validated portion quantity.</param>
    /// <param name="referenceQuantity">The validated source quantity.</param>
    /// <returns>The unrounded contribution or null for an unknown measurement.</returns>
    /// <exception cref="ArgumentException">A known measurement cannot be scaled safely.</exception>
    private static double? ScaleKnown(double? value, double ratio, double quantity, double referenceQuantity)
    {
        if (value is not double amount || amount == 0)
        {
            return value;
        }

        var result = amount * ratio;
        if (double.IsNormal(ratio) && IsPositive(result))
        {
            return result;
        }

        return Scale(amount, quantity, referenceQuantity)
               ?? throw new ArgumentException("The portion produces nutrition values outside the supported range.");
    }

    /// <summary>Scales a known nutrient while preserving the original diary arithmetic order.</summary>
    /// <param name="value">The nutrient amount on the source basis.</param>
    /// <param name="quantity">The desired quantity in the source unit.</param>
    /// <param name="referenceQuantity">The quantity represented by the source value.</param>
    /// <returns>The unrounded contribution, or null for an unknown or invalid measurement.</returns>
    public static double? Scale(double? value, double quantity, double referenceQuantity)
    {
        if (value is not double amount || !NutrientValue.IsNonNegative(amount) ||
            !IsPositive(quantity) || !IsPositive(referenceQuantity))
        {
            return null;
        }

        if (amount == 0 || quantity == referenceQuantity)
        {
            return amount;
        }

        var result = ScaleContribution(amount, quantity, referenceQuantity);
        return IsPositive(result) ? result : null;
    }

    /// <summary>Preserves the multiply-then-divide order used by recipes and diary contributions.</summary>
    /// <param name="amount">A known nutrient amount.</param>
    /// <param name="quantity">The measured ingredient ╞or portion quantity.</param>
    /// <param name="referenceQuantity">The positive quantity represented by the nutrient amount.</param>
    /// <returns>The unrounded contribution, subject to the caller's final range validation.</returns>
    public static double ScaleContribution(double amount, double quantity, double referenceQuantity)
    {
        var product = amount * quantity;
        if (double.IsNormal(product) || amount == 0 || double.IsFinite(product) && referenceQuantity >= 1)
        {
            return product / referenceQuantity;
        }

        // Divide the larger factor first on overflow and the smaller first on underflow.
        var larger = Math.Max(amount, quantity);
        var smaller = Math.Min(amount, quantity);
        return double.IsInfinity(product)
            ? larger / referenceQuantity * smaller
            : smaller / referenceQuantity * larger;
    }

    /// <summary>Checks a serving count after scaling a meal, allowing only arithmetic noise around whole counts.</summary>
    /// <param name="count">The proposed count before removing floating-point noise.</param>
    /// <param name="scaled">Whether the count came from scaling an existing meal.</param>
    /// <returns>The whole count, or null for a split or unsupported serving.</returns>
    public static double? WholeServings(double count, bool scaled = false)
    {
        var whole = Math.Round(count);
        var tolerance = scaled ? ScaledServingCountTolerance : 0;
        return whole >= 1 && whole <= MaximumExactCount && Math.Abs(count - whole) <= tolerance
            ? whole
            : null;
    }

    /// <summary>Expresses a recipe quantity in whole recipe equivalents or its original measured unit.</summary>
    /// <param name="amount">The quantity before switching units.</param>
    /// <param name="recipeSize">The measured size of one complete recipe.</param>
    /// <param name="toPieces">Whether the destination represents whole recipe equivalents.</param>
    /// <returns>The converted quantity or null when the conversion is undefined.</returns>
    public static double? ConvertRecipeAmount(double amount, double recipeSize, bool toPieces)
    {
        if (!IsPositive(amount) || !IsPositive(recipeSize))
        {
            return null;
        }

        var converted = toPieces ? amount / recipeSize : amount * recipeSize;
        return IsPositive(converted) ? converted : null;
    }

    /// <summary>Compares two portions of the same recipe without inferring a mass-to-volume conversion.</summary>
    /// <param name="originalAmount">The saved portion quantity.</param>
    /// <param name="originalUnit">The saved unit.</param>
    /// <param name="amount">The new portion quantity.</param>
    /// <param name="unit">The requested unit.</param>
    /// <param name="recipeSize">The measured quantity for one recipe.</param>
    /// <param name="recipeUnit">The recipe's original mass or volume unit.</param>
    /// <returns>The multiplier for the saved portion, or null for incompatible or missing measurements.</returns>
    public static double? RecipeMultiplier(double originalAmount, string? originalUnit, double amount, string? unit,
        double? recipeSize, string? recipeUnit)
    {
        if (!IsPositive(originalAmount) || !IsPositive(amount) || originalUnit is not ("g" or "ml" or "pc"))
        {
            return null;
        }

        if (unit == originalUnit)
        {
            var ratio = amount / originalAmount;
            return IsPositive(ratio) ? ratio : null;
        }

        if (recipeSize is not double size || !IsPositive(size) || recipeUnit is not ("g" or "ml") ||
            !(unit == "pc" && originalUnit == recipeUnit || originalUnit == "pc" && unit == recipeUnit))
        {
            return null;
        }

        if (unit == "pc")
        {
            return Scale(amount, size, originalAmount);
        }

        var pieces = amount / size;
        var multiplier = double.IsNormal(pieces) ? pieces / originalAmount : amount / originalAmount / size;
        return IsPositive(multiplier) ? multiplier : null;
    }
}
