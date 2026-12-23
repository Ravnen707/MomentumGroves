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
    private const string FiberKey = "fiber";
    private const string IngredientsKey = "ingredientItems";
    private const string ServingBasisKey = "servingBasis";
    private const string GramsKey = "grams";
    private const string FoodBasisKey = "per100g";
    private const string DrinkBasisKey = "per100ml";
    private const string ServingQuantityKey = "servingQuantity";

    private static readonly string[] NutrientKeys = ["kcal", "protein", "carbs", "fat", FiberKey];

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
        if (entry[IngredientsKey] is JsonArray { Count: > 0 } items)
        {
            if (items.Count != 1 || items[0] is not JsonObject ingredient)
            {
                return false;
            }

            item = ingredient;
        }

        return item[ServingBasisKey] is null && (item["entryMode"]?.ToString() switch
        {
            "manual" => true,
            null => item["source"]?.ToString() is "Manual entry" or "Manuel registrering" ||
                    (item["source"] is null && item[FoodBasisKey] is null),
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
        var fiber = entries.Select(entry => Number(entry[FiberKey])).OfType<double>().ToArray();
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
            [GramsKey] = 100,
            ["notes"] = ""
        };

        if (source is NutritionFood food)
        {
            entry["type"] = drink && food.Unit == "ml" ? "drink" : "food";
            entry["name"] = food.Name;
            entry["unit"] = food.Unit;
            var basis = new Nutrients(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber);
            if (food.Unit == "ml" && drink)
            {
                entry["ml"] = 100;
                entry[DrinkBasisKey] = Encode(basis);
                PutTotals(entry, Encode(basis), 1);
            }
            else
            {
                var item = AddIngredient(entry, "My Foods", "search", 100, food.Unit, basis, Encode(basis));
                item["measurementUnit"] = food.Unit;
            }
        }
        else if (source is NutritionRecipe recipe)
        {
            AddRecipe(entry, recipe);
        }
        else if (source is NutritionServing serving)
        {
            if (serving.Weight <= 0 || !double.IsFinite(serving.Weight))
            {
                throw new DataStoreException("This serving has no valid weight.");
            }
            var basis = serving.Nutrition ??
                        throw new DataStoreException("This serving no longer has a gram-based food or recipe.");
            entry["name"] = serving.Name;
            var item = AddIngredient(entry, "Saved servings", "serving", basis.Weight, "g",
                new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
            item[ServingBasisKey] = JsonSerializer.SerializeToNode(basis, SupabaseNutritionStore.Json);
            item[ServingQuantityKey] = 1;
        }
        else
        {
            var emptyNutrition = Encode(new(0, 0, 0, 0, null));
            PutTotals(entry, emptyNutrition, 1);
            if (drink)
            {
                entry["ml"] = 100;
                entry[DrinkBasisKey] = emptyNutrition;
            }
        }

        ValidateTotals(entry);
        return entry;
    }

    /// <summary>Creates a reviewable Web catalogue portion without filling missing values.</summary>
    /// <param name="date">The selected diary date.</param>
    /// <param name="name">The product name.</param>
    /// <param name="source">The provider attribution.</param>
    /// <param name="drink">Whether the provider reports drink volumes.</param>
    /// <param name="values">Nutrition per 100 g or 100 ml.</param>
    /// <returns>The initial registration snapshot.</returns>
    public static JsonObject CreateCatalogue(DateOnly date, string name, string source, bool drink, Nutrients values)
    {
        var entry = Create(date, drink, null);
        entry["name"] = name;
        entry["source"] = source;
        var basis = Encode(values);
        foreach (var key in NutrientKeys)
        {
            entry.Remove(key);
        }
        if (drink)
        {
            RoundInput(basis);
            entry["ml"] = 500;
            entry[GramsKey] = 500;
            entry[DrinkBasisKey] = basis;
        }
        else
        {
            AddIngredient(entry, source, "search", 100, "g", values, basis);
            ValidateTotals(entry);
        }
        return entry;
    }

    /// <summary>Matches Web's two-decimal nutrition input formatting before saving a portion.</summary>
    /// <param name="values">The recipe portion or drink basis shown in Web's fields.</param>
    private static void RoundInput(JsonObject values)
    {
        foreach (var key in NutrientKeys)
        {
            if (Number(values[key]) is double value && decimal.TryParse(value.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                values[key] = (double)Math.Round(number, 2, MidpointRounding.AwayFromZero);
            }
        }
    }

    /// <summary>
    /// Adds the recipe measurement and its original ingredient snapshot to a new entry.
    /// </summary>
    /// <param name="entry">The new diary entry.</param>
    /// <param name="recipe">The selected recipe and finished weight.</param>
    private static void AddRecipe(JsonObject entry, NutritionRecipe recipe)
    {
        if (recipe.Ingredients is not { Count: > 0 } ingredients)
        {
            throw new DataStoreException("This recipe has no ingredients to register.");
        }

        var homogeneous = ingredients.All(item => item.Unit == ingredients[0].Unit);
        var ingredientUnit = homogeneous ? ingredients[0].Unit : "pc";
        var unit = recipe.MealWeightInGrams is > 0 ? "g" : ingredientUnit;
        var size = unit == "pc" ? 1 : recipe.MealWeightInGrams is > 0 ? recipe.MealWeightInGrams.Value : ingredients.Sum(item => item.Amount);
        if (size <= 0 || unit is not ("g" or "ml" or "pc"))
        {
            throw new DataStoreException("This recipe has no usable measurement.");
        }

        entry["name"] = recipe.Name;
        var item = AddIngredient(entry, "My Recipes", "recipe", size, unit,
            new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber));
        item["recipeFinishedWeight"] = unit == "pc" ? null : size;
        item["recipeMeasurementUnit"] = unit;
        item["recipeIngredients"] = JsonSerializer.SerializeToNode(ingredients, SupabaseNutritionStore.Json);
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
    /// <param name="registration">Applies Web input precision only to new registrations.</param>
    /// <param name="pieceSize">Measured amount represented by one piece of a selected food.</param>
    /// <returns>A full entry suitable for the single-entry RPC.</returns>
    public static JsonObject Edit(JsonObject original, string name, string notes, double amount, string? unit,
        Nutrients? nutrition, bool registration = false, double? pieceSize = null)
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

        var originalAmount = Number(original[GramsKey]) ?? 0;
        var drink = original["type"]?.ToString() == "drink";
        var item = (entry[IngredientsKey] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var serving = entry[IngredientsKey] is JsonArray { Count: 1 } ? item?[ServingBasisKey] as JsonObject : null;
        if (!registration && nutrition is null && CanReuseTotals(entry, amount, unit, originalAmount, drink, serving, item))
        {
            return entry;
        }

        if (drink)
        {
            var basis = nutrition is not null
                ? Encode(nutrition)
                : entry[DrinkBasisKey] as JsonObject ?? BasisFromTotals(original, originalAmount);
            entry[GramsKey] = amount;
            entry["ml"] = amount;
            entry[DrinkBasisKey] = basis.DeepClone();
            PutTotals(entry, basis, amount, perHundred: true);
        }
        else if (IsManualFood(original))
        {
            ApplyManualFood(entry, original, item, name, amount, unit, nutrition);
        }
        else if (entry[IngredientsKey] is JsonArray { Count: > 0 } items)
        {
            if (pieceSize != null && item != null)
            {
                UsePieces(entry, item, pieceSize.Value);
            }
            ScaleMeal(entry, items, item, serving, amount, unit, originalAmount, registration);
        }
        else
        {
            ApplyMeasuredFood(entry, original, amount, unit, nutrition, originalAmount);
        }

        ValidateTotals(entry);
        return entry;
    }

    /// <summary>
    /// Checks whether the stored portion and nutrient totals can be kept for a metadata-only edit.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    /// <param name="amount">The requested quantity or multiplier.</param>
    /// <param name="unit">The requested measurement unit.</param>
    /// <param name="originalAmount">The stored weight or volume.</param>
    /// <param name="drink">Whether the entry represents a drink.</param>
    /// <param name="serving">The saved serving basis, if present.</param>
    /// <param name="item">The first ingredient, if present.</param>
    /// <returns>True when the quantity, measurement basis and stored totals remain valid.</returns>
    private static bool CanReuseTotals(JsonObject entry, double amount, string? unit, double originalAmount, bool drink,
        JsonObject? serving, JsonObject? item)
    {
        var originalUnit = entry["unit"]?.ToString();
        var mixed = entry[IngredientsKey] is JsonArray { Count: > 0 } && originalUnit is null;
        var unchangedAmount = mixed ? 1 : originalAmount;
        if (serving is not null)
        {
            unchangedAmount = Number(item?[ServingQuantityKey]) ?? 1;
        }

        return amount == unchangedAmount &&
            (drink ? Number(entry["ml"]) == originalAmount && entry[DrinkBasisKey] is JsonObject
                : unit == originalUnit) &&
            Number(entry[GramsKey]) is double storedAmount &&
            (storedAmount > 0 || mixed) &&
            NutrientKeys.Take(4).All(key => entry[key]?.GetValueKind() == JsonValueKind.Number);
    }

    /// <summary>
    /// Updates manual food totals without rounding the entered values.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    /// <param name="original">The unchanged diary entry.</param>
    /// <param name="item">The first ingredient, if present.</param>
    /// <param name="name">The trimmed food name.</param>
    /// <param name="amount">The requested quantity or multiplier.</param>
    /// <param name="unit">The selected unit.</param>
    /// <param name="nutrition">The optional nutrition override.</param>
    private static void ApplyManualFood(JsonObject entry, JsonObject original, JsonObject? item, string name,
        double amount, string? unit, Nutrients? nutrition)
    {
        var totals = nutrition is not null ? Encode(nutrition) : original;
        var measurement = unit ?? original["unit"]?.ToString() ?? item?["unit"]?.ToString() ?? "g";
        if (item is null)
        {
            item = new JsonObject { ["source"] = "Manual entry" };
            entry[IngredientsKey] = new JsonArray(item);
        }

        item["entryMode"] = "manual";
        item["name"] = name;
        item["unit"] = measurement;
        item[GramsKey] = amount;
        item.Remove(FoodBasisKey);
        PutTotals(item, totals, 1, round: false);
        PutTotals(entry, totals, 1, round: false);
        entry["unit"] = measurement;
        entry[GramsKey] = amount;
        entry["ingredients"] = DescribeIngredients((JsonArray)entry[IngredientsKey]!);
        if (measurement == "pc")
        {
            entry.Remove(FoodBasisKey);
        }
        else
        {
            entry[FoodBasisKey] = BasisFromTotals(entry, amount, round: false);
        }
    }

    /// <summary>Uses the measured food quantity as one piece, preserving the original unit for Web.</summary>
    /// <param name="entry">The new food snapshot.</param>
    /// <param name="item">The selected measured food.</param>
    /// <param name="size">The user-selected amount per piece.</param>
    private static void UsePieces(JsonObject entry, JsonObject item, double size)
    {
        if (!double.IsFinite(size) || size <= 0 || item[FoodBasisKey] is not JsonObject basis)
        {
            throw new DataStoreException("Enter a positive amount per piece.");
        }
        item["measurementUnit"] = item["unit"]?.DeepClone();
        item["pieceAmount"] = size;
        item["unit"] = "pc";
        entry["unit"] = "pc";
        var converted = new JsonObject();
        PutTotals(converted, basis, size, round: false);
        item[FoodBasisKey] = converted;
    }

    /// <summary>
    /// Scales ingredient quantities and converts recipe measurements before rebuilding totals.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    /// <param name="items">The ingredient array owned by the entry.</param>
    /// <param name="item">The first ingredient, if present.</param>
    /// <param name="serving">The single serving basis, if present.</param>
    /// <param name="amount">The requested quantity or multiplier.</param>
    /// <param name="unit">The selected unit.</param>
    /// <param name="originalAmount">The original amount in the stored unit.</param>
    /// <param name="registration">Whether Web input formatting applies to the new portion.</param>
    private static void ScaleMeal(JsonObject entry, JsonArray items, JsonObject? item, JsonObject? serving,
        double amount, string? unit, double originalAmount, bool registration)
    {
        var originalUnit = entry["unit"]?.ToString();
        var mixed = originalUnit is null;
        var factor = originalAmount > 0 ? amount / originalAmount : 1;
        if (mixed)
        {
            factor = amount;
        }

        var recipeSize = items.Count == 1 ? Number(item?["recipeFinishedWeight"]) : null;
        var recipeUnit = item?["recipeMeasurementUnit"]?.ToString();
        var convertRecipe = recipeSize is > 0 && unit != originalUnit && (unit == "pc" || unit == recipeUnit);
        if (convertRecipe)
        {
            factor = RecipeScaleFactor(originalAmount, originalUnit, amount, unit, recipeSize.GetValueOrDefault());
            entry["unit"] = unit;
        }

        if (serving is not null && item is not null)
        {
            if (amount != Math.Truncate(amount) || amount > 9007199254740991d)
            {
                throw new DataStoreException("Enter a whole number of servings.");
            }

            factor = amount / (Number(item[ServingQuantityKey]) ?? 1);
        }

        foreach (var ingredient in items.OfType<JsonObject>())
        {
            ScaleIngredient(ingredient, factor, items.Count == 1 && !mixed ? amount : null);
            if (registration && ingredient["entryMode"]?.ToString() == "recipe")
            {
                RoundInput(ingredient);
            }
        }

        if (convertRecipe && item is not null)
        {
            item["unit"] = unit;
            item[GramsKey] = amount;
        }

        RebuildMealTotals(entry, items, serving, amount, unit, mixed);
    }

    /// <summary>
    /// Compares the original and requested recipe quantities in equivalent portions.
    /// </summary>
    /// <param name="originalAmount">The stored quantity.</param>
    /// <param name="originalUnit">The stored measurement unit.</param>
    /// <param name="amount">The requested quantity.</param>
    /// <param name="unit">The requested measurement unit.</param>
    /// <param name="recipeSize">The positive finished weight or volume per recipe.</param>
    /// <returns>The ingredient multiplier, or one when the original portion count is nonpositive.</returns>
    private static double RecipeScaleFactor(double originalAmount, string? originalUnit, double amount, string? unit, double recipeSize)
    {
        var oldPortions = originalUnit == "pc" ? originalAmount : originalAmount / recipeSize;
        var newPortions = unit == "pc" ? amount : amount / recipeSize;
        return oldPortions > 0 ? newPortions / oldPortions : 1;
    }

    /// <summary>
    /// Recomputes the meal weight and nutrient totals from scaled ingredients.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    /// <param name="items">The ingredient array owned by the entry.</param>
    /// <param name="serving">The single serving basis, if present.</param>
    /// <param name="amount">The requested quantity or multiplier.</param>
    /// <param name="unit">The selected unit.</param>
    /// <param name="mixed">Whether the amount is a mixed meal multiplier.</param>
    private static void RebuildMealTotals(JsonObject entry, JsonArray items, JsonObject? serving, double amount,
        string? unit, bool mixed)
    {
        if (mixed)
        {
            entry[GramsKey] = items.OfType<JsonObject>().Where(value => value["unit"]?.ToString() == "g")
                .Sum(value => Number(value[GramsKey]) ?? 0);
        }
        else
        {
            entry[GramsKey] = serving is not null ? (Number(serving["weight"]) ?? 0) * amount : amount;
        }

        entry["ingredients"] = DescribeIngredients(items);
        var basis = new JsonObject();
        var weight = Number(entry[GramsKey]) ?? 0;
        foreach (var key in NutrientKeys)
        {
            var values = items.OfType<JsonObject>().Select(value => Number(value[key])).OfType<double>().ToArray();
            var total = values.Sum();
            var unknown = values.Length == 0 || key != FiberKey && values.Length != items.Count;
            entry[key] = unknown ? null : RoundPortion(total);
            basis[key] = unknown || weight <= 0 ? null : total * 100 / weight;
        }

        if (!mixed && unit != "pc")
        {
            entry[FoodBasisKey] = basis;
        }
        else
        {
            entry.Remove(FoodBasisKey);
        }
    }

    /// <summary>
    /// Updates a measured food using its per-unit basis.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    /// <param name="original">The unchanged diary entry.</param>
    /// <param name="amount">The requested quantity or multiplier.</param>
    /// <param name="unit">The selected unit.</param>
    /// <param name="nutrition">The optional nutrition override.</param>
    /// <param name="originalAmount">The original amount in the stored unit.</param>
    private static void ApplyMeasuredFood(JsonObject entry, JsonObject original, double amount, string? unit,
        Nutrients? nutrition, double originalAmount)
    {
        var basis = nutrition is not null
            ? Encode(nutrition)
            : entry[FoodBasisKey] as JsonObject ?? BasisFromTotals(original, originalAmount);
        entry["unit"] = unit ?? "g";
        entry[GramsKey] = amount;
        PutTotals(entry, basis, amount, perHundred: true);
        if (entry["unit"]?.ToString() == "pc")
        {
            entry.Remove(FoodBasisKey);
        }
        else
        {
            entry[FoodBasisKey] = basis.DeepClone();
        }
    }

    /// <summary>
    /// Checks the rebuilt quantity and required nutrient totals before saving.
    /// </summary>
    /// <param name="entry">The editable copy of the diary entry.</param>
    private static void ValidateTotals(JsonObject entry)
    {
        foreach (var key in NutrientKeys.Append(GramsKey))
        {
            if (Number(entry[key]) is double value && (value < 0 || value > 1e100) ||
                key != FiberKey && Number(entry[key]) is null)
            {
                throw new DataStoreException("Nutrition values must be finite, nonnegative numbers.");
            }
        }
    }

    /// <summary>
    /// Formats ingredient quantities separately, including mixed meals.
    /// </summary>
    /// <param name="items">The stored ingredient array.</param>
    /// <returns>The ingredient names and amounts.</returns>
    public static string DescribeIngredients(JsonArray items)
    {
        return string.Join(", ", items.OfType<JsonObject>().Select(item =>
            $"{item["name"]} ({Number(item[GramsKey]):0.###} {item["unit"]})"));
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
        entry[GramsKey] = amount;
        entry["unit"] = unit;
        var item = Encode(totals);
        item["name"] = entry["name"]?.DeepClone();
        item[GramsKey] = amount;
        item["unit"] = unit;
        item["source"] = source;
        item["entryMode"] = mode;
        if (basis is not null)
        {
            item[FoodBasisKey] = basis.DeepClone();
        }

        var items = new JsonArray(item);
        entry[IngredientsKey] = items;
        entry["ingredients"] = DescribeIngredients(items);
        PutTotals(entry, item, 1);
        if (unit != "pc")
        {
            entry[FoodBasisKey] = basis?.DeepClone() ?? BasisFromTotals(entry, amount);
        }

        return item;
    }

    /// <summary>
    /// Scales an ingredient and its editable nested quantities.
    /// </summary>
    /// <param name="item">The ingredient snapshot to update.</param>
    /// <param name="factor">The ratio of new to old quantity.</param>
    /// <param name="requested">Exact single-item quantity before scaling nested ingredients.</param>
    private static void ScaleIngredient(JsonObject item, double factor, double? requested = null)
    {
        var amount = requested ?? (Number(item[GramsKey]) ?? 0) * factor;
        item[GramsKey] = amount;
        if (item[ServingBasisKey] is JsonObject serving)
        {
            var count = (Number(item[ServingQuantityKey]) ?? 1) * factor;
            if (count < 1 || Math.Abs(count - Math.Round(count)) > 1e-9)
            {
                throw new DataStoreException("This amount would split an ingredient that requires whole servings.");
            }

            count = Math.Round(count);
            item[ServingQuantityKey] = count;
            item[GramsKey] = (Number(serving["weight"]) ?? 0) * count;
            PutTotals(item, serving, count, round: false);
        }
        else if (item[FoodBasisKey] is JsonObject basis)
        {
            PutTotals(item, basis, amount, round: false, perHundred: true);
        }
        else
        {
            PutTotals(item, (JsonObject)item.DeepClone(), factor, round: false);
        }

        if (item[IngredientsKey] is JsonArray children)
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
    /// <param name="perHundred">Divides after multiplication for Web measured portions.</param>
    private static void PutTotals(JsonObject destination, JsonObject basis, double factor, bool round = true, bool perHundred = false)
    {
        var nutrients = new Nutrients(Number(basis["kcal"]), Number(basis["protein"]), Number(basis["carbs"]),
            Number(basis["fat"]), Number(basis[FiberKey])).Scale(factor);
        double?[] values = [nutrients.Kcal, nutrients.Protein, nutrients.Carbs, nutrients.Fat, nutrients.Fiber];
        for (var index = 0; index < NutrientKeys.Length; index++)
        {
            var key = NutrientKeys[index];
            if (values[index] is not double scaled)
            {
                destination[key] = null;
                continue;
            }

            if (perHundred)
            {
                scaled /= 100;
            }
            if (!NutrientValue.IsNonNegative(scaled) || scaled > 1e100)
            {
                throw new DataStoreException("Nutrition values must be finite, nonnegative numbers.");
            }

            destination[key] = round ? RoundPortion(scaled) : scaled;
        }
    }

    /// <summary>Rounds displayed nutrients like the Web diary's single-decimal formatter.</summary>
    /// <param name="value">A stored nutrient amount or unknown.</param>
    /// <returns>The rounded display amount, preserving missing fibre.</returns>
    public static double? DisplayAmount(double? value)
    {
        return value is double number ? RoundPortion(number, 10) : null;
    }

    /// <summary>
    /// Rounds a portion using the exact fractional part of the scaled binary value.
    /// </summary>
    /// <param name="value">The unrounded total.</param>
    /// <param name="precision">The decimal scale for storage or display.</param>
    /// <returns>The rounded portion total.</returns>
    private static double RoundPortion(double value, int precision = 1000)
    {
        if (value >= 1e13)
        {
            return value;
        }

        var floor = Math.Floor(value * precision);
        var fractional = Math.FusedMultiplyAdd(value, precision, -floor);
        return (fractional >= .5 ? floor + 1 : floor) / precision;
    }
}
