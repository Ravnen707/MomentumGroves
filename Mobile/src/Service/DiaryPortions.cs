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
    /// <summary>Copies the complete snapshot without sharing its identity or mutable children.</summary>
    /// <param name="source">Original diary record.</param>
    /// <param name="destination">Target diary date.</param>
    /// <returns>A new registration for the destination.</returns>
    public static JsonObject Copy(JsonObject source, DateOnly destination)
    {
        var copy = (JsonObject)source.DeepClone();
        copy["id"] = Guid.NewGuid().ToString("D");
        copy["date"] = CalendarDate.ToKey(destination);
        return copy;
    }

    /// <summary>Applies individual quantity edits and removals to historical ingredient snapshots.</summary>
    /// <param name="original">Versioned source meal.</param>
    /// <param name="name">Edited meal name.</param>
    /// <param name="notes">Edited notes.</param>
    /// <param name="amounts">Quantities in source order, with null for removals.</param>
    /// <param name="overrides">Optional edited nutrition per original portion, serving or 100 units.</param>
    /// <returns>Rebuilt meal preserving unknown metadata.</returns>
    /// <exception cref="DataStoreException">The selection or a portion is invalid.</exception>
    public static JsonObject EditIngredients(JsonObject original, string name, string notes, IReadOnlyList<double?> amounts,
        IReadOnlyList<Nutrients?>? overrides = null)
    {
        if (original[IngredientsKey] is not JsonArray items || items.Count != amounts.Count ||
            overrides != null && overrides.Count != items.Count)
        {
            throw new DataStoreException("Reopen the meal to review its ingredients.");
        }

        var portions = new List<JsonObject>();
        for (var index = 0; index < items.Count; index++)
        {
            if (amounts[index] is not double amount)
            {
                continue;
            }

            var item = items[index]?.DeepClone() as JsonObject ??
                       throw new DataStoreException("The meal contains an unreadable ingredient.");
            var portion = new JsonObject { [IngredientsKey] = new JsonArray(item), [GramsKey] = item[GramsKey]?.DeepClone() };
            var initial = Number(item[ServingQuantityKey] ?? item[GramsKey]) ?? 0;
            if (item["entryMode"]?.ToString() == "manual" && (initial != amount || overrides?[index] != null))
            {
                item.Remove(FoodBasisKey);
            }

            if (overrides?[index] is { } nutrition)
            {
                portion = WithNutrition(portion, nutrition);
                item = RegistrationIngredient(portion);
            }

            if (initial != amount || overrides?[index] != null)
            {
                ScaleIngredient(item, amount / initial, amount);
            }

            portions.Add(portion);
        }

        return ReplaceIngredients(original, Combine(original, name, notes, portions));
    }

    /// <summary>Retains historical extensions while replacing derived meal fields.</summary>
    /// <param name="original">Stored source snapshot.</param>
    /// <param name="rebuilt">Validated replacement quantities and nutrition.</param>
    /// <returns>A detached replacement with the same identity.</returns>
    private static JsonObject ReplaceIngredients(JsonObject original, JsonObject rebuilt)
    {
        var result = (JsonObject)original.DeepClone();
        foreach (var key in new[] { FoodBasisKey, IngredientsKey, "ingredients", DrinkBasisKey, "ml" })
        {
            result.Remove(key);
        }

        foreach (var field in rebuilt)
        {
            result[field.Key] = field.Value?.DeepClone();
        }

        return result;
    }

    /// <summary>Builds a custom recipe snapshot while retaining the original ingredient definitions.</summary>
    /// <param name="source">Unmodified recipe registration.</param>
    /// <param name="amount">Selected portion before adjustment.</param>
    /// <param name="unit">Selected portion unit.</param>
    /// <param name="amounts">Adjusted raw quantities in recipe order.</param>
    /// <returns>A single custom recipe portion for the meal draft.</returns>
    /// <exception cref="DataStoreException">The recipe or an adjusted quantity is invalid.</exception>
    public static JsonObject Customize(JsonObject source, double amount, string unit, IReadOnlyList<double> amounts)
    {
        var entry = (JsonObject)source.DeepClone();
        var recipe = RegistrationIngredient(entry);
        var parts = recipe["recipeIngredients"]?.AsArray();
        if (parts == null || parts.Count != amounts.Count || amounts.Any(value => !NutritionPortions.IsPositive(value)))
        {
            throw new DataStoreException("Check the ingredient quantities.");
        }

        var factor = NutritionPortions.ConvertRecipeAmount(amount, unit == "pc" ? 1 :
            Number(recipe["recipeFinishedWeight"]) ?? 0, true) ?? throw new DataStoreException("Check the recipe portion.");
        var children = new JsonArray();
        var raw = 0d;
        var values = new List<(double Amount, Nutrients Basis)>();
        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index]!.AsObject();
            raw += (Number(part["amount"]) ?? 0) * factor;
            var basis = NutrientValue.ResolveInput(ReadNutrients(part));
            values.Add((amounts[index], basis));
            children.Add(CustomIngredient(part, basis, amounts[index]));
        }

        var size = RecipeNutrition.CustomAmount(amount, unit, raw,
            children.Select(child => (Number(child![GramsKey])!.Value, child["unit"]!.ToString())));
        recipe["entryMode"] = "recipe-custom";
        recipe[IngredientsKey] = children;
        recipe[GramsKey] = size;
        entry["unit"] = unit;
        recipe["unit"] = unit;
        PutTotals(recipe, Encode(NutrientValue.ResolveInput(RecipeNutrition.Calculate(values))), 1);
        ValidateTotals(recipe);
        RebuildMealTotals(entry, entry[IngredientsKey]!.AsArray(), null, size, unit, false);
        ValidateTotals(entry);
        return entry;
    }

    /// <summary>Snapshots one adjusted ingredient with its original per-100 basis.</summary>
    /// <param name="part">Saved recipe component.</param>
    /// <param name="basis">Original nutritional density.</param>
    /// <param name="amount">Adjusted raw quantity.</param>
    /// <returns>Independently scalable ingredient data.</returns>
    private static JsonObject CustomIngredient(JsonObject part, Nutrients basis, double amount)
    {
        var child = new JsonObject
        {
            ["name"] = part["name"]?.DeepClone(), ["unit"] = part["unit"]?.DeepClone(),
            ["source"] = "My Recipes", [GramsKey] = amount, [FoodBasisKey] = Encode(basis)
        };
        PutTotals(child, child[FoodBasisKey]!.AsObject(), amount, 100);
        ValidateTotals(child);
        return child;
    }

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
        return NutrientValue.Summarize(day.Entries.Select(item => ReadNutrients(item.Entry)));
    }

    /// <summary>Reads stored nutrient fields without supplying defaults for missing measurements.</summary>
    /// <param name="entry">A diary entry or ingredient snapshot.</param>
    /// <returns>The measured amounts, preserving unknown values.</returns>
    public static Nutrients ReadNutrients(JsonObject entry)
    {
        return new(Number(entry["kcal"]), Number(entry["protein"]), Number(entry["carbs"]),
            Number(entry["fat"]), Number(entry[FiberKey]));
    }

    /// <summary>
    /// Creates a diary template for manual input or a selected library item.
    /// </summary>
    /// <param name="date">The selected calendar date.</param>
    /// <param name="drink">Whether a manual entry represents a drink.</param>
    /// <param name="source">The optional exact food, recipe or serving data.</param>
    /// <returns>A new entry with a stable client-generated ID and its nutrition basis.</returns>
    /// <exception cref="DataStoreException">The selected source or measurement is invalid.</exception>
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
            AddFood(entry, food, drink);
        }
        else if (source is NutritionRecipe recipe)
        {
            AddRecipe(entry, recipe);
        }
        else if (source is NutritionServing serving)
        {
            AddServing(entry, serving);
        }
        else if (source is null)
        {
            var emptyNutrition = Encode(NutrientValue.ResolveInput(new(null, null, null, null, null)));
            PutTotals(entry, emptyNutrition, 1);
            if (drink)
            {
                entry["ml"] = 100;
                entry[DrinkBasisKey] = emptyNutrition;
            }
        }
        else
        {
            throw new DataStoreException("Choose a supported nutrition source.");
        }

        ValidateTotals(entry);
        return entry;
    }

    /// <summary>Builds a diary-only portion using food totals or a drink's per-volume basis.</summary>
    /// <param name="date">The selected diary date.</param>
    /// <param name="name">The manual item's name.</param>
    /// <param name="amount">The consumed quantity.</param>
    /// <param name="unit">The entered food unit or millilitres for a drink.</param>
    /// <param name="values">Total food nutrition or nutrition per 100 ml.</param>
    /// <param name="drink">Whether to scale the per-volume values.</param>
    /// <returns>A single ingredient compatible with combined diary entries.</returns>
    /// <exception cref="DataStoreException">The input or scaled portion is invalid.</exception>
    public static JsonObject ManualPortion(DateOnly date, string name, double amount, string unit, Nutrients values,
        bool drink)
    {
        var entry = Edit(Create(date, drink, null), name, "", amount, unit, values, registration: true);
        if (!drink)
        {
            return entry;
        }

        var basis = entry[DrinkBasisKey]!.AsObject();
        entry["type"] = "food";
        // The diary uses the measured-food mode for volume scaling, even without a library ID.
        AddIngredient(entry, "Manual entry", "search", amount, "ml", ReadNutrients(entry), basis);
        entry.Remove("ml");
        entry.Remove(DrinkBasisKey);
        return entry;
    }

    /// <summary>
    /// Validates editable fields without replacing absent historical nutrition.
    /// </summary>
    /// <param name="name">Trimmed entry name.</param>
    /// <param name="amount">Requested quantity.</param>
    /// <param name="nutrition">Optional replacement measurements.</param>
    /// <returns>Validated measurements or null for a portion-only edit.</returns>
    /// <exception cref="DataStoreException">The source measurements are invalid.</exception>
    private static Nutrients? ValidateEdit(string name, double amount, Nutrients? nutrition)
    {
        if (name.Length is < 1 or > 200 || !NutritionPortions.IsPositive(amount))
        {
            throw new DataStoreException("Enter a name and a valid positive quantity.");
        }

        if (nutrition is not null)
        {
            nutrition = NutrientValue.ResolveInput(nutrition);
            if (!NutrientValue.IsValid(nutrition))
            {
                throw new DataStoreException("Enter finite, nonnegative nutrition values.");
            }
        }
        return nutrition;
    }

    /// <summary>
    /// Copies the snapshot and writes only changed descriptive fields.
    /// </summary>
    /// <param name="original">Unmodified historical snapshot.</param>
    /// <param name="name">Trimmed name.</param>
    /// <param name="notes">New diary notes.</param>
    /// <returns>An independent copy for editing.</returns>
    private static JsonObject CopyWithMetadata(JsonObject original, string name, string notes)
    {
        var entry = (JsonObject)original.DeepClone();
        if (name != original["name"]?.ToString())
        {
            entry["name"] = name;
        }

        if (notes != (original["notes"]?.ToString() ?? ""))
        {
            entry["notes"] = notes;
        }
        return entry;
    }

    /// <summary>
    /// Updates the drink volume using its saved or replacement per-volume measurements.
    /// </summary>
    /// <param name="entry">Editable diary snapshot.</param>
    /// <param name="original">Unmodified historical snapshot.</param>
    /// <param name="originalAmount">Previous volume.</param>
    /// <param name="amount">Requested quantity.</param>
    /// <param name="nutrition">Optional replacement measurements.</param>
    /// <exception cref="DataStoreException">The source measurements are invalid.</exception>
    private static void ApplyDrink(JsonObject entry, JsonObject original, double originalAmount, double amount, Nutrients? nutrition)
    {
        var basis = nutrition is not null
            ? Encode(nutrition)
            : entry[DrinkBasisKey] as JsonObject ?? BasisFromTotals(original, originalAmount);
        entry[GramsKey] = amount;
        entry["unit"] = "ml";
        entry["ml"] = amount;
        entry[DrinkBasisKey] = basis.DeepClone();
        PutTotals(entry, basis, amount, 100);
    }

    /// <summary>
    /// Captures a food basis without inferring a volume from mass.
    /// </summary>
    /// <param name="entry">Editable diary snapshot.</param>
    /// <param name="food">Selected food.</param>
    /// <param name="drink">Whether a drink was requested.</param>
    /// <exception cref="DataStoreException">The source measurements are invalid.</exception>
    private static void AddFood(JsonObject entry, NutritionFood food, bool drink)
    {
        if (food.Unit is not ("g" or "ml"))
        {
            throw new DataStoreException("This food has no verified measurement unit.");
        }

        entry["type"] = drink && food.Unit == "ml" ? "drink" : "food";
        entry["name"] = food.Name;
        entry["unit"] = food.Unit;
        var basis = NutrientValue.ResolveInput(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber));
        if (food.Unit == "ml" && drink)
        {
            entry["ml"] = 100;
            var drinkBasis = Encode(basis);
            entry[DrinkBasisKey] = drinkBasis;
            PutTotals(entry, drinkBasis, 1);
        }
        else
        {
            var item = AddIngredient(entry, "My Foods", "search", 100, food.Unit, basis, Encode(basis));
            item["measurementUnit"] = food.Unit;
        }
    }

    /// <summary>
    /// Validates and captures one serving with its original source basis.
    /// </summary>
    /// <param name="entry">Editable diary snapshot.</param>
    /// <param name="serving">Selected serving.</param>
    /// <exception cref="DataStoreException">The source measurements are invalid.</exception>
    private static void AddServing(JsonObject entry, NutritionServing serving)
    {
        if (!NutritionPortions.IsPositive(serving.Weight) || serving.FoodId.HasValue == serving.RecipeId.HasValue)
        {
            throw new DataStoreException("This serving needs a valid quantity and one source.");
        }

        var basis = serving.Nutrition ??
                    throw new DataStoreException("This serving no longer has an available food or recipe.");
        if (basis.Unit is not ("g" or "ml") || basis.Unit != serving.Unit || basis.Weight != serving.Weight)
        {
            throw new DataStoreException("Reload the serving to verify its unit.");
        }

        entry["type"] = "food";
        entry["name"] = serving.Name;
        var values = NutrientValue.ResolveInput(new(basis.Kcal, basis.Protein, basis.Carbs, basis.Fat, basis.Fiber));
        basis = basis with
        {
            Kcal = values.Kcal, Protein = values.Protein, Carbs = values.Carbs, Fat = values.Fat, Fiber = values.Fiber
        };
        var item = AddIngredient(entry, "Saved servings", "serving", basis.Weight, basis.Unit, values);
        item[ServingBasisKey] = JsonSerializer.SerializeToNode(basis, SupabaseNutritionStore.Json);
        item[ServingQuantityKey] = 1;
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

        var (size, unit) = RecipeNutrition.Measurement(ingredients.Select(ingredient =>
            (ingredient.Amount, ingredient.Unit)), recipe.FinishedWeight)
            ?? throw new DataStoreException("This recipe has no usable measurement.");

        entry["name"] = recipe.Name;
        var totals = NutrientValue.ResolveInput(new(recipe.Kcal, recipe.Protein, recipe.Carbs, recipe.Fat, recipe.Fiber));
        var item = AddIngredient(entry, "My Recipes", "recipe", size, unit, totals);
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
    /// <param name="registration">Whether to build a new snapshot instead of reusing historical totals.</param>
    /// <param name="pieceSize">Measured amount represented by one piece of a selected food.</param>
    /// <returns>A full entry suitable for the single-entry RPC.</returns>
    /// <exception cref="DataStoreException">The quantity, measurement unit or nutrition is invalid.</exception>
    public static JsonObject Edit(JsonObject original, string name, string notes, double amount, string? unit,
        Nutrients? nutrition, bool registration = false, double? pieceSize = null)
    {
        name = name.Trim();
        nutrition = ValidateEdit(name, amount, nutrition);
        var entry = CopyWithMetadata(original, name, notes);

        var drink = original["type"]?.ToString() == "drink";
        var originalAmount = Number(drink ? original["ml"] ?? original[GramsKey] : original[GramsKey]) ?? 0;
        if (drink ? unit is not (null or "ml") : unit is not (null or "g" or "ml" or "pc"))
        {
            throw new DataStoreException("Choose a compatible measurement unit.");
        }

        var item = (entry[IngredientsKey] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
        var serving = entry[IngredientsKey] is JsonArray { Count: 1 } ? item?[ServingBasisKey] as JsonObject : null;
        if (serving is not null && NutritionPortions.WholeServings(amount) is null)
        {
            throw new DataStoreException("Enter a whole number of servings.");
        }

        if (!registration && nutrition is null &&
            CanReuseTotals(entry, amount, unit, originalAmount, drink, serving, item))
        {
            ValidateTotals(entry);
            return entry;
        }

        if (drink)
        {
            ApplyDrink(entry, original, originalAmount, amount, nutrition);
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

            ScaleMeal(entry, items, item, serving, amount, unit, originalAmount);
            if (!registration && entry["id"] != null && entry["date"] != null && IsManualDrink(items, unit))
            {
                entry = ReplaceIngredients(entry, Combine(entry, name, notes, [entry]));
            }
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
               (drink
                   ? Number(entry["ml"]) == originalAmount && Number(entry[GramsKey]) == originalAmount &&
                     entry[DrinkBasisKey] is JsonObject && originalUnit == "ml"
                   : unit == originalUnit) &&
               Number(entry[GramsKey]) is double storedAmount &&
               (storedAmount > 0 || mixed) &&
               NutrientKeys.Take(4).All(key => entry[key]?.GetValueKind() == JsonValueKind.Number);
    }

    /// <summary>
    /// Scales manual totals from the original amount unless explicit replacement totals were supplied.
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
        var measurement = unit ?? original["unit"]?.ToString() ?? item?["unit"]?.ToString();
        if (measurement is not ("g" or "ml" or "pc"))
        {
            throw new DataStoreException("Choose a measurement unit.");
        }

        if (item is null)
        {
            item = new JsonObject { ["source"] = "Manual entry" };
            entry[IngredientsKey] = new JsonArray(item);
        }

        item["entryMode"] = "manual";
        if (item["name"] == null || item["name"]?.ToString() == original["name"]?.ToString())
        {
            item["name"] = name;
        }
        item["unit"] = measurement;
        item[GramsKey] = amount;
        item.Remove(FoodBasisKey);
        var reference = nutrition == null ? Number(original[GramsKey]) ?? amount : amount;
        var scaled = NutritionPortions.ManualTotals(ReadNutrients(totals), amount, reference)
                     ?? throw new DataStoreException("Check the manual portion and nutrition values.");
        PutTotals(item, Encode(scaled), 1);
        PutTotals(entry, item, 1);
        entry["unit"] = measurement;
        entry[GramsKey] = amount;
        entry["ingredients"] = DescribeIngredients((JsonArray)entry[IngredientsKey]!);
        if (measurement == "pc")
        {
            entry.Remove(FoodBasisKey);
        }
        else
        {
            entry[FoodBasisKey] = BasisFromTotals(entry, amount);
        }
    }

    /// <summary>Uses the measured food quantity as one piece, preserving the original unit for Web.</summary>
    /// <param name="entry">The new food snapshot.</param>
    /// <param name="item">The selected measured food.</param>
    /// <param name="size">The user-selected amount per piece.</param>
    private static void UsePieces(JsonObject entry, JsonObject item, double size)
    {
        if (!NutritionPortions.IsPositive(size) || item["unit"]?.ToString() is not ("g" or "ml") ||
            item[FoodBasisKey] is not JsonObject basis)
        {
            throw new DataStoreException("Enter a positive amount per piece.");
        }

        item["measurementUnit"] = item["unit"]?.DeepClone();
        item["pieceAmount"] = size;
        item["unit"] = "pc";
        entry["unit"] = "pc";
        var converted = new JsonObject();
        PutTotals(converted, basis, size);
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
    private static void ScaleMeal(JsonObject entry, JsonArray items, JsonObject? item, JsonObject? serving,
        double amount, string? unit, double originalAmount)
    {
        var originalUnit = entry["unit"]?.ToString();
        var mixed = originalUnit is null;
        var factor = amount;
        if (serving is not null && item is not null)
        {
            if (unit != originalUnit)
            {
                throw new DataStoreException("Keep the serving's original unit.");
            }

            factor = amount / (Number(item[ServingQuantityKey]) ?? 1);
        }
        else if (!mixed)
        {
            var recipeSize = items.Count == 1 ? Number(item?["recipeFinishedWeight"]) : null;
            factor = NutritionPortions.RecipeMultiplier(originalAmount, originalUnit, amount, unit, recipeSize,
                item?["recipeMeasurementUnit"]?.ToString())
                ?? throw new DataStoreException("Check the original quantity and measurement unit.");
        }

        foreach (var node in items)
        {
            if (node is not JsonObject ingredient)
            {
                throw new DataStoreException("The meal contains an unreadable ingredient.");
            }

            ScaleIngredient(ingredient, factor, items.Count == 1 && !mixed ? amount : null);
        }

        if (!mixed && unit != originalUnit && item is not null)
        {
            entry["unit"] = unit;
            item["unit"] = unit;
            item[GramsKey] = amount;
        }

        RebuildMealTotals(entry, items, serving, amount, unit, mixed);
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
            entry[GramsKey] = serving is null ? amount : Number(items[0]?[GramsKey]);
        }

        entry["ingredients"] = DescribeIngredients(items);
        var (totals, _) = NutrientValue.Summarize(items.OfType<JsonObject>().Select(ReadNutrients));
        if (!NutrientValue.IsValid(totals))
        {
            throw new DataStoreException("The meal has incomplete or invalid nutrition.");
        }

        PutTotals(entry, Encode(totals), 1);
        if (!mixed && unit != "pc")
        {
            entry[FoodBasisKey] = BasisFromTotals(entry, Number(entry[GramsKey]) ?? 0);
        }
        else
        {
            entry.Remove(FoodBasisKey);
        }
    }

    /// <summary>Adjusts a library basis for this meal without modifying the source used for verification.</summary>
    /// <param name="source">The original one-item registration.</param>
    /// <param name="values">Nutrition per hundred measured units, whole recipe or serving.</param>
    /// <returns>An independent snapshot with the new basis.</returns>
    /// <exception cref="DataStoreException">The ingredient or replacement nutrition is invalid.</exception>
    public static JsonObject WithNutrition(JsonObject source, Nutrients values)
    {
        var entry = (JsonObject)source.DeepClone();
        var item = RegistrationIngredient(entry);
        var resolved = NutrientValue.ResolveInput(values);
        if (!NutrientValue.IsValid(resolved))
        {
            throw new DataStoreException("Enter finite, nonnegative nutrition values.");
        }

        var nutrition = Encode(resolved);
        PutTotals(item, nutrition, 1);
        if (item[ServingBasisKey] is JsonObject serving)
        {
            PutTotals(serving, nutrition, 1);
        }
        else if (item[FoodBasisKey] != null)
        {
            item[FoodBasisKey] = nutrition;
        }

        PutTotals(entry, item, 1);
        ValidateTotals(entry);
        return entry;
    }

    /// <summary>Creates one Web diary snapshot from ordered, independently reviewed portions.</summary>
    /// <param name="template">The original registration identity and date.</param>
    /// <param name="name">The meal name.</param>
    /// <param name="notes">Optional meal notes.</param>
    /// <param name="portions">One validated library portion per card.</param>
    /// <returns>The entry with a shared measurement only when all units agree.</returns>
    /// <exception cref="DataStoreException">The meal is empty, unnamed or outside supported ranges.</exception>
    public static JsonObject Combine(JsonObject template, string name, string notes, IEnumerable<JsonObject> portions)
    {
        var (items, unit, amount) = CollectIngredients(portions);
        name = name.Trim();
        if (name.Length is < 1 or > 200)
        {
            throw new DataStoreException("Enter a meal name of up to 200 characters.");
        }

        var entry = new JsonObject
        {
            ["id"] = template["id"]!.DeepClone(), ["date"] = template["date"]!.DeepClone(),
            ["name"] = name, ["notes"] = notes.Trim(), ["type"] = "food", ["unit"] = unit,
            [IngredientsKey] = items
        };
        if (IsManualDrink(items, unit) && items[0]?[FoodBasisKey] is JsonObject basis)
        {
            entry.Remove(IngredientsKey);
            entry["type"] = "drink";
            ApplyDrink(entry, template, amount, amount, ReadNutrients(basis));
        }
        else
        {
            RebuildMealTotals(entry, items, null, amount, unit, unit == null);
        }

        ValidateTotals(entry);
        return entry;
    }

    /// <summary>Recognizes both legacy and current measured one-off drink snapshots.</summary>
    /// <param name="items">Ordered meal items.</param>
    /// <param name="unit">Common unit or null for a mixed meal.</param>
    /// <returns>Whether a single measured item should use drink storage.</returns>
    private static bool IsManualDrink(JsonArray items, string? unit)
    {
        return items.Count > 0 && items[0]?[FoodBasisKey] is JsonObject &&
               NutritionPortions.ManualDrink(items.Count, unit, items[0]?["source"]?.ToString(), items[0]?["entryMode"]?.ToString());
    }

    /// <summary>Copies the reviewed cards and combines quantities only for a common unit.</summary>
    /// <param name="portions">The draft in display order.</param>
    /// <returns>Detached ingredients, their common unit and its quantity, or a mixed meal marker.</returns>
    /// <exception cref="DataStoreException">No items were added or an ingredient is invalid.</exception>
    private static (JsonArray Items, string? Unit, double Amount) CollectIngredients(IEnumerable<JsonObject> portions)
    {
        var items = new JsonArray();
        string? unit = null;
        double amount = 0;
        foreach (var portion in portions)
        {
            var item = RegistrationIngredient(portion);
            var measurement = item["unit"]!.ToString();
            unit = items.Count == 0 || unit == measurement ? measurement : null;
            if (unit != null)
            {
                amount += Number(item[GramsKey])!.Value;
            }
            items.Add(item.DeepClone());
        }

        if (items.Count == 0)
        {
            throw new DataStoreException("Add at least one item before saving the meal.");
        }

        return (items, unit, unit == null ? 0 : amount);
    }

    /// <summary>Checks the shape and measurement of one library registration.</summary>
    /// <param name="portion">The selected or edited card snapshot.</param>
    /// <returns>The single validated ingredient.</returns>
    /// <exception cref="DataStoreException">The card has no usable ingredient.</exception>
    public static JsonObject RegistrationIngredient(JsonObject portion)
    {
        if (portion[IngredientsKey] is not JsonArray { Count: 1 } ingredients ||
            ingredients[0] is not JsonObject item || item["unit"]?.ToString() is not ("g" or "ml" or "pc") ||
            string.IsNullOrWhiteSpace(item["name"]?.ToString()) || Number(item[GramsKey]) is not > 0)
        {
            throw new DataStoreException("Check the selected meal items.");
        }

        ValidateTotals(item);
        return item;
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
        if (unit is null || original["unit"] is { } storedUnit && storedUnit.ToString() != unit)
        {
            throw new DataStoreException("Keep the original unit for measured food.");
        }

        var basis = nutrition is not null
            ? Encode(nutrition)
            : entry[FoodBasisKey] as JsonObject ?? BasisFromTotals(original, originalAmount);
        entry["unit"] = unit;
        entry[GramsKey] = amount;
        PutTotals(entry, basis, amount, 100);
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
    /// <exception cref="DataStoreException">A required measurement is missing or a value is outside the diary range.</exception>
    public static void ValidateTotals(JsonObject entry)
    {
        var totals = ReadNutrients(entry);
        var mixed = entry["unit"] is null && entry[IngredientsKey] is JsonArray { Count: > 0 };
        if (!NutrientValue.IsValid(totals) || entry[FiberKey] is not null && totals.Fiber is null ||
            Number(entry[GramsKey]) is not double quantity || quantity < 0 || quantity == 0 && !mixed ||
            quantity > NutritionPortions.MaximumDiaryValue ||
            NutrientKeys.Any(key => Number(entry[key]) > NutritionPortions.MaximumDiaryValue))
        {
            throw new DataStoreException("Check the quantity and nutrition values.");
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
            NutritionPortions.Describe(item["name"]?.ToString() ?? "", Number(item[GramsKey]), item["unit"]?.ToString() ?? "g")));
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
    /// <exception cref="DataStoreException">The portion is invalid or would split a whole serving.</exception>
    private static void ScaleIngredient(JsonObject item, double factor, double? requested = null)
    {
        var initial = Number(item[GramsKey]);
        var amount = requested ?? initial * factor
            ?? throw new DataStoreException("The ingredient has no measured quantity.");
        if (!NutritionPortions.IsPositive(amount) || !NutritionPortions.IsPositive(factor))
        {
            throw new DataStoreException("The ingredient has no valid portion size.");
        }

        item[GramsKey] = amount;
        if (item[ServingBasisKey] is JsonObject serving)
        {
            ScaleServing(item, serving, factor, requested);
        }
        else if (item["entryMode"]?.ToString() == "manual" && initial is > 0)
        {
            var scaled = NutritionPortions.ManualTotals(ReadNutrients(item), amount, initial.Value)
                         ?? throw new DataStoreException("Check the manual portion and nutrition values.");
            PutTotals(item, Encode(scaled), 1);
            item.Remove(FoodBasisKey);
        }
        else if (item[FoodBasisKey] is JsonObject basis)
        {
            PutTotals(item, basis, amount, 100);
        }
        else
        {
            PutTotals(item, item, factor);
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
    /// Rescales a serving only when its count and measured quantity remain valid.
    /// </summary>
    /// <param name="item">Ingredient being updated.</param>
    /// <param name="serving">Stored source basis.</param>
    /// <param name="factor">Meal scale factor.</param>
    /// <param name="requested">Explicit serving count if supplied.</param>
    /// <exception cref="DataStoreException">The source measurements are invalid.</exception>
    private static void ScaleServing(JsonObject item, JsonObject serving, double factor, double? requested)
    {
        if (Number(serving["weight"]) is not double weight || !NutritionPortions.IsPositive(weight) ||
            serving["unit"] is { } sourceUnit && sourceUnit.ToString() != item["unit"]?.ToString())
        {
            throw new DataStoreException("The serving has no compatible measurement.");
        }

        var proposed = requested ?? (Number(item[ServingQuantityKey]) ?? 1) * factor;
        if (NutritionPortions.WholeServings(proposed, scaled: requested is null) is not double count)
        {
            throw new DataStoreException("This amount would split an ingredient that requires whole servings.");
        }

        var measuredQuantity = weight * count;
        if (!NutritionPortions.IsPositive(measuredQuantity))
        {
            throw new DataStoreException("The serving quantity is outside the supported range.");
        }

        item[ServingQuantityKey] = count;
        item[GramsKey] = measuredQuantity;
        PutTotals(item, serving, count);
    }

    /// <summary>
    /// Converts the portion's stored totals to a per-100 basis.
    /// </summary>
    /// <param name="entry">The portion with totals.</param>
    /// <param name="amount">Its consumed quantity.</param>
    /// <returns>The original-unit basis.</returns>
    private static JsonObject BasisFromTotals(JsonObject entry, double amount)
    {
        var result = new JsonObject();
        if (!NutritionPortions.IsPositive(amount))
        {
            throw new DataStoreException("A positive quantity is required to calculate nutrition per 100 units.");
        }

        PutTotals(result, entry, 100, amount);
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
    /// <param name="factor">The target quantity or multiplier.</param>
    /// <param name="referenceQuantity">The source quantity in the same unit, or one for a multiplier.</param>
    /// <exception cref="DataStoreException">A known nutrient cannot be scaled to a valid amount.</exception>
    private static void PutTotals(JsonObject destination, JsonObject basis, double factor, double referenceQuantity = 1)
    {
        foreach (var key in NutrientKeys)
        {
            if (key == FiberKey && basis[key] is null)
            {
                destination[key] = null;
                continue;
            }

            var scaled = NutritionPortions.Scale(Number(basis[key]), factor, referenceQuantity);
            if (scaled is not double amount)
            {
                throw new DataStoreException("Nutrition values must be finite, nonnegative numbers.");
            }

            destination[key] = amount;
        }
    }
}
