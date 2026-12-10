using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.Service;

internal static class DiaryPortions
{
    private static readonly string[] NutrientKeys = ["kcal", "protein", "carbs", "fat", "fiber"];

    /// <summary>
    /// Identifies a standalone manual food or a meal with one manual ingredient.
    /// </summary>
    public static bool IsManualFood(JsonObject entry)
    {
        if (entry["type"]?.ToString() == "drink")
        {
            return false;
        }

        var item = entry;
        if (entry["ingredientItems"] is JsonArray { Count: > 0 } items)
        {
            if (items.Count != 1 || items[0] is not JsonObject ingredient)
            {
                return false;
            }

            item = ingredient;
        }

        return item["servingBasis"] is null && (item["entryMode"]?.ToString() switch
        {
            "manual" => true,
            null => item["source"]?.ToString() is "Manual entry" or "Manuel registrering" ||
                    (item["source"] is null && item["per100g"] is null),
            _ => false
        });
    }

    /// <summary>
    /// Reads a stored numeric value, including legacy numeric strings.
    /// </summary>
    /// <param name="value">The stored JSON value.</param>
    /// <returns>The finite number, or null if unknown.</returns>
    public static double? Number(JsonNode? value)
    {
        if (value is not JsonValue json || json.GetValueKind() is not (JsonValueKind.Number or JsonValueKind.String))
        {
            return null;
        }

        return double.TryParse(json.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
               double.IsFinite(number)
            ? number
            : null;
    }

    /// <summary>
    /// Combines the stored portion totals and tracks completeness of fibre.
    /// </summary>
    /// <param name="day">The confirmed day.</param>
    /// <returns>The intake totals and whether every entry has known fibre.</returns>
    public static (Nutrients Totals, bool CompleteFiber) Summarize(DiaryDay day)
    {
        var entries = day.Entries.Select(item => item.Entry).ToArray();
        var fiber = entries.Select(entry => Number(entry["fiber"])).OfType<double>().ToArray();
        return (new(entries.Sum(entry => Number(entry["kcal"]) ?? 0),
            entries.Sum(entry => Number(entry["protein"]) ?? 0),
            entries.Sum(entry => Number(entry["carbs"]) ?? 0), entries.Sum(entry => Number(entry["fat"]) ?? 0),
            fiber.Length == 0 ? null : fiber.Sum()), fiber.Length > 0 && fiber.Length == entries.Length);
    }

    /// <summary>
    /// Creates a diary template for manual input or a selected library item.
    /// </summary>
    /// <param name="date">The selected calendar date.</param>
    /// <param name="drink">Whether a manual entry represents a drink.</param>
    /// <param name="source">The optional exact food, recipe or serving data.</param>
    /// <returns>A new entry with a stable client-generated ID and its nutrition basis.</returns>
    public static JsonObject Create(DateOnly date, bool drink, object? source)
    {
        var entry = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("D"),
            ["date"] = CalendarDate.ToKey(date),
            ["name"] = "",
            ["type"] = drink ? "drink" : "food",
            ["unit"] = drink ? "ml" : "g",
            ["grams"] = 100,
            ["notes"] = ""
        };

        if (source is NutritionFood food)
        {
            entry["name"] = food.Name;
            entry["unit"] = food.Unit;
            var basis = new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
            if (food.Unit == "ml")
            {
                entry["type"] = "drink";
                entry["ml"] = 100;
                entry["per100ml"] = Encode(basis);
                PutTotals(entry, Encode(basis), 1);
            }
            else
            {
                AddIngredient(entry, "My Foods", "search", 100, food.Unit, basis, Encode(basis));
            }
        }
        else if (source is NutritionRecipe recipe)
        {
            if (recipe.Ingredients is not { Count: > 0 } ingredients)
            {
                throw new DataStoreException("This recipe has no ingredients to register.");
            }

            var homogeneous = ingredients.All(item => item.Unit == ingredients[0].Unit);
            var unit = recipe.MealWeightInGrams is > 0 ? "g" : homogeneous ? ingredients[0].Unit : "pc";
            var size = unit == "pc" ? 1 : recipe.MealWeightInGrams ?? ingredients.Sum(item => item.Amount);
            if (size <= 0 || unit is not ("g" or "ml" or "pc"))
            {
                throw new DataStoreException("This recipe has no usable measurement.");
            }

            entry["name"] = recipe.Name;
            var item = AddIngredient(entry, "Recipes", "recipe", size, unit,
                new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber));
            item["recipeFinishedWeight"] = unit == "pc" ? null : size;
            item["recipeMeasurementUnit"] = unit;
            item["recipeIngredients"] = JsonSerializer.SerializeToNode(ingredients, SupabaseNutritionStore.Json);
        }
        else if (source is NutritionServing serving)
        {
            var basis = serving.Nutrition ??
                        throw new DataStoreException("This serving no longer has a gram-based food or recipe.");
            entry["name"] = serving.Name;
            var item = AddIngredient(entry, "Saved servings", "serving", basis.Weight, "g",
                new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
            item["servingBasis"] = JsonSerializer.SerializeToNode(basis, SupabaseNutritionStore.Json);
            item["servingQuantity"] = 1;
        }
        else
        {
            var emptyNutrition = Encode(new(0, 0, 0, 0, null));
            PutTotals(entry, emptyNutrition, 1);
            if (drink)
            {
                entry["ml"] = 100;
                entry["per100ml"] = emptyNutrition;
            }
        }

        return entry;
    }

    /// <summary>
    /// Rebuilds the selected portion while preserving fields the mobile editor does not own.
    /// </summary>
    /// <param name="original">The full original entry or new template.</param>
    /// <param name="name">The entry name.</param>
    /// <param name="notes">The notes to store.</param>
    /// <param name="amount">The quantity, serving count, or mixed-meal multiplier.</param>
    /// <param name="unit">The selected measurement unit.</param>
    /// <param name="nutrition">Optional entered totals for manual food or per-100 values for other editable sources.</param>
    /// <returns>A full entry suitable for the single-entry RPC.</returns>
    public static JsonObject Edit(JsonObject original, string name, string notes, double amount, string? unit,
        Nutrients? nutrition)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 200 || !double.IsFinite(amount) || amount <= 0 || amount > 1e100)
        {
            throw new DataStoreException("Enter a name and a valid positive quantity.");
        }

        var entry = (JsonObject)original.DeepClone();
        if (name != original["name"]?.ToString())
        {
            entry["name"] = name;
        }

        if (notes != (original["notes"]?.ToString() ?? ""))
        {
            entry["notes"] = notes;
        }

        var originalAmount = Number(original["grams"]) ?? 0;
        var drink = original["type"]?.ToString() == "drink";
        var hasIngredients = entry["ingredientItems"] is JsonArray { Count: > 0 };
        var item = (entry["ingredientItems"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var serving = entry["ingredientItems"] is JsonArray { Count: 1 } ? item?["servingBasis"] as JsonObject : null;
        var originalUnit = original["unit"]?.ToString();
        var mixed = hasIngredients && originalUnit is null;
        if (nutrition is null &&
            amount == (serving is not null ? Number(item?["servingQuantity"]) ?? 1 : mixed ? 1 : originalAmount) &&
            (drink ? Number(entry["ml"]) == originalAmount && entry["per100ml"] is JsonObject : unit == originalUnit) &&
            Number(entry["grams"]) is double storedAmount &&
            (storedAmount > 0 || mixed) &&
            NutrientKeys.Take(4).All(key => entry[key]?.GetValueKind() == JsonValueKind.Number))
        {
            return entry;
        }

        if (drink)
        {
            var basis = nutrition is not null
                ? Encode(nutrition)
                : entry["per100ml"] as JsonObject ?? BasisFromTotals(original, originalAmount);
            entry["grams"] = amount;
            entry["ml"] = amount;
            entry["per100ml"] = basis.DeepClone();
            PutTotals(entry, basis, amount / 100);
        }
        else if (IsManualFood(original))
        {
            var totals = nutrition is not null ? Encode(nutrition) : original;
            var measurement = unit ?? originalUnit ?? item?["unit"]?.ToString() ?? "g";
            if (item is null)
            {
                item = new JsonObject { ["source"] = "Manual entry" };
                entry["ingredientItems"] = new JsonArray(item);
            }

            item["entryMode"] = "manual";
            item["name"] = name;
            item["unit"] = measurement;
            item["grams"] = amount;
            item.Remove("per100g");
            PutTotals(item, totals, 1, round: false);
            PutTotals(entry, totals, 1, round: false);
            entry["unit"] = measurement;
            entry["grams"] = amount;
            entry["ingredients"] = DescribeIngredients((JsonArray)entry["ingredientItems"]!);
            if (measurement == "pc")
            {
                entry.Remove("per100g");
            }
            else
            {
                entry["per100g"] = BasisFromTotals(entry, amount, round: false);
            }
        }
        else if (hasIngredients && entry["ingredientItems"] is JsonArray items)
        {
            var factor = mixed ? amount : originalAmount > 0 ? amount / originalAmount : 1;
            var recipeSize = items.Count == 1 ? Number(item?["recipeFinishedWeight"]) : null;
            var recipeUnit = item?["recipeMeasurementUnit"]?.ToString();
            if (recipeSize is > 0 && unit != originalUnit && (unit == "pc" || unit == recipeUnit))
            {
                var oldPortions = originalUnit == "pc" ? originalAmount : originalAmount / recipeSize.Value;
                var newPortions = unit == "pc" ? amount : amount / recipeSize.Value;
                factor = oldPortions > 0 ? newPortions / oldPortions : 1;
                entry["unit"] = unit;
            }

            if (serving is not null && item is not null)
            {
                if (amount != Math.Truncate(amount))
                {
                    throw new DataStoreException("Enter a whole number of servings.");
                }

                factor = amount / (Number(item["servingQuantity"]) ?? 1);
            }

            foreach (var ingredient in items.OfType<JsonObject>())
            {
                ScaleIngredient(ingredient, factor);
            }

            if (recipeSize is > 0 && item is not null && unit != originalUnit && (unit == "pc" || unit == recipeUnit))
            {
                item["unit"] = unit;
                item["grams"] = amount;
            }

            entry["grams"] = mixed ? items.OfType<JsonObject>().Where(value => value["unit"]?.ToString() == "g")
                    .Sum(value => Number(value["grams"]) ?? 0) :
                serving is not null ? (Number(serving["weight"]) ?? 0) * amount : amount;
            entry["ingredients"] = DescribeIngredients(items);
            foreach (var key in NutrientKeys)
            {
                var values = items.OfType<JsonObject>().Select(value => Number(value[key])).OfType<double>().ToArray();
                entry[key] = key == "fiber" && values.Length == 0 ? null : RoundPortion(values.Sum());
            }

            if (!mixed && unit != "pc")
            {
                entry["per100g"] = BasisFromTotals(entry, Number(entry["grams"]) ?? 0);
            }
            else
            {
                entry.Remove("per100g");
            }
        }
        else
        {
            var basis = nutrition is not null
                ? Encode(nutrition)
                : entry["per100g"] as JsonObject ?? BasisFromTotals(original, originalAmount);
            entry["unit"] = unit ?? "g";
            entry["grams"] = amount;
            PutTotals(entry, basis, amount / 100);
            if (entry["unit"]?.ToString() == "pc")
            {
                entry.Remove("per100g");
            }
            else
            {
                entry["per100g"] = basis.DeepClone();
            }
        }

        foreach (var key in NutrientKeys.Append("grams"))
        {
            if (Number(entry[key]) is double value && (value < 0 || value > 1e100) ||
                key != "fiber" && Number(entry[key]) is null)
            {
                throw new DataStoreException("Nutrition values must be finite, nonnegative numbers.");
            }
        }

        return entry;
    }

    /// <summary>
    /// Formats ingredient quantities separately, including mixed meals.
    /// </summary>
    /// <param name="items">The stored ingredient array.</param>
    /// <returns>The ingredient names and amounts.</returns>
    public static string DescribeIngredients(JsonArray items)
    {
        return string.Join(", ", items.OfType<JsonObject>().Select(item =>
            $"{item["name"]} ({Number(item["grams"]):0.###} {item["unit"]})"));
    }

    /// <summary>
    /// Stores one ingredient and the meal totals for a new single-source entry.
    /// </summary>
    /// <param name="entry">The meal to populate.</param>
    /// <param name="source">The source label.</param>
    /// <param name="mode">The web ingredient mode.</param>
    /// <param name="amount">The initial amount.</param>
    /// <param name="unit">The measured unit.</param>
    /// <param name="totals">The initial portion nutrition.</param>
    /// <param name="basis">An optional per-100 basis.</param>
    /// <returns>The stored ingredient object.</returns>
    private static JsonObject AddIngredient(JsonObject entry, string source, string mode, double amount, string unit,
        Nutrients totals, JsonObject? basis = null)
    {
        entry["grams"] = amount;
        entry["unit"] = unit;
        var item = Encode(totals);
        item["name"] = entry["name"]?.DeepClone();
        item["grams"] = amount;
        item["unit"] = unit;
        item["source"] = source;
        item["entryMode"] = mode;
        if (basis is not null)
        {
            item["per100g"] = basis.DeepClone();
        }

        var items = new JsonArray(item);
        entry["ingredientItems"] = items;
        entry["ingredients"] = DescribeIngredients(items);
        PutTotals(entry, item, 1);
        if (unit != "pc")
        {
            entry["per100g"] = basis?.DeepClone() ?? BasisFromTotals(entry, amount);
        }

        return item;
    }

    /// <summary>
    /// Scales an ingredient and its editable nested quantities.
    /// </summary>
    /// <param name="item">The ingredient snapshot to update.</param>
    /// <param name="factor">The ratio of new to old quantity.</param>
    private static void ScaleIngredient(JsonObject item, double factor)
    {
        var amount = (Number(item["grams"]) ?? 0) * factor;
        item["grams"] = amount;
        if (item["servingBasis"] is JsonObject serving)
        {
            var count = (Number(item["servingQuantity"]) ?? 1) * factor;
            if (count < 1 || Math.Abs(count - Math.Round(count)) > 1e-9)
            {
                throw new DataStoreException("This amount would split an ingredient that requires whole servings.");
            }

            count = Math.Round(count);
            item["servingQuantity"] = count;
            item["grams"] = (Number(serving["weight"]) ?? 0) * count;
            PutTotals(item, serving, count, round: false);
        }
        else if (item["per100g"] is JsonObject basis)
        {
            PutTotals(item, basis, amount / 100, round: false);
        }
        else
        {
            PutTotals(item, (JsonObject)item.DeepClone(), factor, round: false);
        }

        if (item["ingredientItems"] is JsonArray children)
        {
            foreach (var child in children.OfType<JsonObject>())
            {
                ScaleIngredient(child, factor);
            }
        }
    }

    /// <summary>
    /// Converts the portion's stored totals to a per-100 basis.
    /// </summary>
    /// <param name="entry">The portion with totals.</param>
    /// <param name="amount">Its consumed quantity.</param>
    /// <param name="round">Whether to round the derived values.</param>
    /// <returns>The original-unit basis.</returns>
    private static JsonObject BasisFromTotals(JsonObject entry, double amount, bool round = true)
    {
        var result = new JsonObject();
        PutTotals(result, entry, amount > 0 ? 100 / amount : 0, round);
        return result;
    }

    /// <summary>
    /// Encodes nutrients explicitly, including unknown fibre.
    /// </summary>
    /// <param name="nutrients">The nutrition values.</param>
    /// <returns>A web-compatible nutrition object.</returns>
    private static JsonObject Encode(Nutrients nutrients)
    {
        return (JsonObject)JsonSerializer.SerializeToNode(nutrients, SupabaseNutritionStore.Json)!;
    }

    /// <summary>
    /// Writes scaled values and preserves unknown fibre.
    /// </summary>
    /// <param name="destination">The entry or ingredient receiving values.</param>
    /// <param name="basis">The source values.</param>
    /// <param name="factor">The scale factor.</param>
    /// <param name="round">Whether to round stored totals.</param>
    private static void PutTotals(JsonObject destination, JsonObject basis, double factor, bool round = true)
    {
        var nutrients = new Nutrients(Number(basis["kcal"]) ?? 0, Number(basis["protein"]) ?? 0,
            Number(basis["carbs"]) ?? 0,
            Number(basis["fat"]) ?? 0, Number(basis["fiber"])).Scale(factor);
        double?[] values = [nutrients.Kcal, nutrients.Protein, nutrients.Carbs, nutrients.Fat, nutrients.Fiber];
        for (var index = 0; index < NutrientKeys.Length; index++)
        {
            var key = NutrientKeys[index];
            if (values[index] is not double scaled)
            {
                destination[key] = null;
                continue;
            }

            if (!NutrientValue.IsNonNegative(scaled) || scaled > 1e100)
            {
                throw new DataStoreException("Nutrition values must be finite, nonnegative numbers.");
            }

            destination[key] = round ? RoundPortion(scaled) : scaled;
        }
    }

    /// <summary>
    /// Rounds a portion total to three decimal places.
    /// </summary>
    /// <param name="value">The unrounded total.</param>
    /// <returns>The stored portion total.</returns>
    private static double RoundPortion(double value)
    {
        if (value >= 1e13)
        {
            return value;
        }

        const int precision = 1000;
        var floor = Math.Floor(value * precision);
        var fractional = Math.FusedMultiplyAdd(value, precision, -floor);
        return (fractional >= .5 ? floor + 1 : floor) / precision;
    }
}