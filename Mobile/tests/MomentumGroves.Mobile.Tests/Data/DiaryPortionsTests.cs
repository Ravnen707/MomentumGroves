using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.Tests.Data;

public sealed class DiaryPortionsTests
{
    private static readonly DateOnly Date = new(2026, 12, 7);
    private static readonly Nutrients ManualTotals = new(1400, 76, 140, 58, 7.4);

    [TestCase("g", 554)]
    [TestCase("ml", 554)]
    [TestCase("pc", 2)]
    public void ManualRegistrationPreviewsEnteredTotals(string unit, double amount)
    {
        var template = DiaryPortions.Create(Date, false, null);
        Assert.That(DiaryPortions.IsManualFood(template), Is.True);

        var preview = DiaryPortions.Edit(template, "Lunch", "", amount, unit, ManualTotals);

        AssertManualPortion(preview, unit, amount);
        AssertManualPortion(Reopen(preview), unit, amount);
        Assert.That(DiaryPortions.Number(template["kcal"]), Is.Zero);
        Assert.That(preview["id"]!.ToString(), Is.EqualTo(template["id"]!.ToString()));
    }

    /// <summary>Checks proportional scaling with or without a legacy manual basis.</summary>
    /// <param name="legacyMobile">Whether a stale basis accompanies the original totals.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void WebAndLegacyMobileEntriesRoundTripThroughTheSharedDiaryJson(bool legacyMobile)
    {
        var webEntry = (JsonObject)JsonNode.Parse("""
                                                  {
                                                      "id":"7d129eb9-2b12-4362-a499-c255ce759acd", "date":"2026-12-07",
                                                      "name":"Lunch", "type":"food", "grams":554, "unit":"g",
                                                      "kcal":1380, "protein":75, "carbs":138, "fat":56, "fiber":7,
                                                      "per100g":{"kcal":249.09747292418773},
                                                      "ingredientItems":[
                                                          {"name":"Lunch","source":"Manual entry","entryMode":"manual","unit":"g","grams":554,
                                                           "kcal":1380,"protein":75,"carbs":138,"fat":56,"fiber":7}
                                                      ]
                                                  }
                                                  """)!;
        if (legacyMobile)
        {
            webEntry["ingredientItems"]![0]!["per100g"] = webEntry["per100g"]!.DeepClone();
        }

        Assert.That(DiaryPortions.IsManualFood(webEntry), Is.True);
        var amountOnlyEdit = DiaryPortions.Edit(webEntry, "Lunch", "", 600, "g", null);
        Assert.That(ReadNutrition(amountOnlyEdit), Is.EqualTo(new Nutrients(828000d / 554, 45000d / 554,
            82800d / 554, 33600d / 554, 4200d / 554)));

        var edited = DiaryPortions.Edit(webEntry, "Lunch", "Updated", 554, "g", ManualTotals);
        var reopened = Reopen(edited);

        AssertManualPortion(reopened, "g", 554);
        Assert.That(reopened["id"]!.ToString(), Is.EqualTo(webEntry["id"]!.ToString()));
        Assert.That(reopened["notes"]!.ToString(), Is.EqualTo("Updated"));
        Assert.That(JsonNode.DeepEquals(reopened, DiaryPortions.Edit(reopened, "Lunch", "Updated", 554, "g", null)),
            Is.True);
        var doubled = DiaryPortions.Edit(reopened, "Lunch", "Updated", 1108, "g", null);
        Assert.That(ReadNutrition(doubled), Is.EqualTo(new Nutrients(2800, 152, 280, 116, 14.8)));
        Assert.That(ReadNutrition(DiaryPortions.RegistrationIngredient(doubled)), Is.EqualTo(ReadNutrition(doubled)));
    }

    /// <summary>Scales legacy totals while retaining absent fibre.</summary>
    [Test]
    public void LegacyStandaloneManualEntryScalesTotalsAndKeepsUnknownFibre()
    {
        var original = (JsonObject)JsonNode.Parse("""
                                                  {"type":"food","name":"Lunch","source":"Manuel registrering","unit":"g","grams":500,
                                                   "kcal":"1400","protein":76,"carbs":140,"fat":58}
                                                  """)!;
        var edited = DiaryPortions.Edit(original, "Lunch", "", 554, "g", null);

        Assert.That(ReadNutrition(edited), Is.EqualTo(new Nutrients(1551.2, 84.208, 155.12, 64.264, null)));
        Assert.That(DiaryPortions.Number(edited["grams"]), Is.EqualTo(554));
    }

    [TestCase("g")]
    [TestCase("ml")]
    public void LibraryNutritionStillScalesByAmount(string unit)
    {
        var source = new NutritionFood(1, "Library food", unit, 1400, 76, 140, 58, 7.4);
        var template = DiaryPortions.Create(Date, false, source);
        var portion = DiaryPortions.Edit(template, source.Name, "", 554, unit, null);

        Assert.That(DiaryPortions.IsManualFood(template), Is.False);
        Assert.That(ReadNutrition(portion), Is.EqualTo(new Nutrients(7756, 421.04, 775.6, 321.32, 40.996)));
    }

    private static void AssertManualPortion(JsonObject entry, string unit, double amount)
    {
        var ingredient = (JsonObject)entry["ingredientItems"]![0]!;
        Assert.Multiple(() =>
        {
            Assert.That(DiaryPortions.IsManualFood(entry), Is.True);
            Assert.That(DiaryPortions.Number(entry["grams"]), Is.EqualTo(amount));
            Assert.That(entry["unit"]!.ToString(), Is.EqualTo(unit));
            Assert.That(ReadNutrition(entry), Is.EqualTo(ManualTotals));
            Assert.That(ReadNutrition(ingredient), Is.EqualTo(ManualTotals));
            Assert.That(ingredient.ContainsKey("per100g"), Is.False);
            if (unit == "pc")
            {
                Assert.That(entry.ContainsKey("per100g"), Is.False);
            }
            else
            {
                Assert.That(DiaryPortions.Number(entry["per100g"]!["kcal"]),
                    Is.EqualTo(1400 * 100 / amount).Within(1e-10));
            }
        });
    }

    private static Nutrients ReadNutrition(JsonObject entry) =>
        new(DiaryPortions.Number(entry["kcal"]), DiaryPortions.Number(entry["protein"]),
            DiaryPortions.Number(entry["carbs"]),
            DiaryPortions.Number(entry["fat"]), DiaryPortions.Number(entry["fiber"]));

    private static JsonObject Reopen(JsonObject entry)
    {
        var savedJson = JsonSerializer.Serialize(new DiaryMutation("saved", entry, "saved-version"),
            SupabaseNutritionStore.Json);
        var saved = JsonSerializer.Deserialize<DiaryMutation>(savedJson, SupabaseNutritionStore.Json)!;
        var dayJson = JsonSerializer.Serialize(new DiaryDay("ok", "2026-12-07",
            [new(saved.Entry!, saved.Version!)], false, false, true), SupabaseNutritionStore.Json);
        return JsonSerializer.Deserialize<DiaryDay>(dayJson, SupabaseNutritionStore.Json)!.Entries.Single().Entry;
    }

    /// <summary>Preserves the original serving basis through registration, serialization and later edits.</summary>
    [Test]
    public void WholeServingsUseTheUnroundedSnapshot()
    {
        var basis = new ServingBasis("Scoop", 10, 1.234, 0, 0, 0, null);
        var serving = new NutritionServing(1, "Scoop", 10, 2, null, "Oats", basis);
        var template = DiaryPortions.Create(Date, false, serving);
        var stored = Reopen(DiaryPortions.Edit(template, "Breakfast", "", 3, "g", null, registration: true));

        Assert.That(ReadNutrition(stored).Kcal, Is.EqualTo(3.702).Within(1e-12));
        Assert.That(ReadNutrition(stored).Fiber, Is.Zero);
        Assert.That(ReadNutrition(DiaryPortions.Edit(stored, "Breakfast", "", 1, "g", null)).Kcal, Is.EqualTo(1.234));
        Assert.Throws<MomentumGroves.Mobile.Data.DataStoreException>(() =>
            DiaryPortions.Edit(stored, "Breakfast", "", 1.5, "g", null));
    }

    /// <summary>Checks per-volume drink totals and blank nutrition without assuming a mass equivalent.</summary>
    /// <param name="library">Whether the drink has a saved per-volume basis.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void DrinksUseMillilitresAndKeepTheirOriginalBasis(bool library)
    {
        var source = library ? new NutritionFood(1, "Juice", "ml", 1.234, 2, 4, 6, null) : null;
        var drink = DiaryPortions.Create(Date, true, source);
        Assert.That(DiaryPortions.IsManualFood(drink), Is.False);
        var original = drink.DeepClone();
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(drink, "Juice", "", 300, "g", null));
        Assert.That(JsonNode.DeepEquals(original, drink), Is.True);
        var portion = Reopen(DiaryPortions.Edit(drink, "Juice", "Glass", 300, "ml", null));
        Assert.That(DiaryPortions.Number(portion["ml"]), Is.EqualTo(300));
        Assert.That(ReadNutrition(portion).Kcal, Is.EqualTo(library ? 3.702 : 0).Within(1e-12));
        Assert.That(ReadNutrition(portion).Fiber, Is.Zero);
        var edited = DiaryPortions.Edit(portion, "Juice", "", 50, "ml", new Nutrients(10, null, null, null, 2));
        Assert.That(ReadNutrition(edited), Is.EqualTo(new Nutrients(5, 0, 0, 0, 1)));
    }

    /// <summary>Checks piece sizes, unit preservation and repeated edits against the saved basis.</summary>
    /// <param name="unit">Original measured quantity for one piece.</param>
    [TestCase("g")]
    [TestCase("ml")]
    public void MeasuredPiecesUseTheExplicitSize(string unit)
    {
        var source = new NutritionFood(1, "Portion", unit, 80, 4, 8, 2, 1);
        var food = DiaryPortions.Create(Date, false, source);
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(food, "Test", "", 2, "pc", null, true, 0));
        var pieces = Reopen(DiaryPortions.Edit(food, "Test", "", 2, "pc", null, true, 25));
        Assert.That(pieces["ingredientItems"]![0]!["measurementUnit"]!.ToString(), Is.EqualTo(unit));
        Assert.That(ReadNutrition(pieces), Is.EqualTo(new Nutrients(40, 2, 4, 1, .5)));
        var four = DiaryPortions.Edit(pieces, "Test", "", 4, "pc", null);
        Assert.That(ReadNutrition(four), Is.EqualTo(new Nutrients(80, 4, 8, 2, 1)));
    }

    /// <summary>Checks recipe snapshots with and without a measured finished weight.</summary>
    /// <param name="finished">Explicit measured mass, if available.</param>
    [TestCase(null)]
    [TestCase(400d)]
    public void MixedRecipeOnlySupportsVerifiedMeasurements(double? finished)
    {
        var recipe = new NutritionRecipe(1, "Soup", finished, null, 100, 4, 8, 2, 1,
            [new(1, "Peas", "g", 100, 100, 4, 8, 2, 1), new(2, "Water", "ml", 350, 0, 0, 0, 0, 0)]);
        Assert.Throws<DataStoreException>(() => DiaryPortions.Create(Date, false, recipe with { Ingredients = [] }));
        var meal = DiaryPortions.Create(Date, false, recipe);
        Assert.That(meal["unit"]!.ToString(), Is.EqualTo(finished.HasValue ? "g" : "pc"));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(meal, "Soup", "", 100, "ml", null));
        var half = DiaryPortions.Edit(meal, "Soup", "", .5, "pc", null);
        Assert.That(ReadNutrition(half), Is.EqualTo(new Nutrients(50, 2, 4, 1, .5)));
        if (finished.HasValue)
        {
            var full = DiaryPortions.Edit(Reopen(half), "Soup", "", 400, "g", null);
            Assert.That(ReadNutrition(full).Kcal, Is.EqualTo(100));
        }
        else
        {
            Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(half, "Soup", "", 100, "g", null));
        }
    }

    /// <summary>Rejects inconsistent serving sources and invalid counts without changing the saved entry.</summary>
    [Test]
    public void InvalidServingCannotReplaceSnapshot()
    {
        var basis = new ServingBasis("Oats", 10, 1.234, 1, 0, 0, null);
        var serving = new NutritionServing(1, "Scoop", 10, 2, null, "Oats", basis);
        foreach (var invalid in new[]
                 {
                     serving with { FoodId = null }, serving with { RecipeId = 2 }, serving with { Nutrition = null },
                     serving with { Unit = "ml" }, serving with { Weight = 0 }, serving with { Weight = 9 }
                 })
        {
            Assert.Throws<DataStoreException>(() => DiaryPortions.Create(Date, false, invalid));
        }

        var original = DiaryPortions.Create(Date, false, serving);
        var before = original.DeepClone();
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(original, "Oats", "", 1.5, "g", null));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(original, "Oats", "", 2, "ml", null));
        Assert.That(JsonNode.DeepEquals(before, original), Is.True);
    }

    /// <summary>Checks that partial historical fibre remains distinct from explicit zero and unknown values.</summary>
    [Test]
    public void DaySummaryPreservesPartialFibreAndLegacyNumbers()
    {
        var unknown = JsonNode.Parse("""{"kcal":"1.234","carbs":0,"protein":1,"fat":2,"fiber":null}""")!.AsObject();
        var known = JsonNode.Parse("""{"kcal":2.468,"carbs":0,"protein":2,"fat":4,"fiber":"1.25"}""")!.AsObject();
        var day = new DiaryDay("ok", "2026-12-07", [new(unknown, "old")], false, false, true);
        Assert.That(DiaryPortions.Summarize(day).Totals.Fiber, Is.Null);
        day.Entries.Add(new(known, "new"));
        var summary = DiaryPortions.Summarize(day);
        Assert.That(summary.Totals.Kcal, Is.EqualTo(3.702).Within(1e-12));
        Assert.That(summary.Totals.Fiber, Is.EqualTo(1.25));
        Assert.That(summary.CompleteFiber, Is.False);
        unknown["fiber"] = 0;
        Assert.That(DiaryPortions.Summarize(day).CompleteFiber, Is.True);
    }

    /// <summary>Checks that nested whole servings constrain scaling of a mixed mass and volume meal.</summary>
    [Test]
    public void MixedMealRejectsSplitServingsAndCountsOnlyMeasuredMass()
    {
        var meal = JsonNode.Parse("""
            {"name":"Breakfast","grams":25,"unit":null,"kcal":100,"protein":2,"fat":1,"carbs":3,
             "ingredientItems":[
                {"name":"Oats","unit":"g","grams":25,"servingQuantity":1,
                 "servingBasis":{"weight":25,"unit":"g","kcal":80,"protein":2,"fat":1,"carbs":2,"fiber":2}},
                {"name":"Juice","unit":"ml","grams":100,"kcal":20,"protein":0,"fat":0,"carbs":1,
                 "ingredientItems":[{"name":"Fruit","unit":"ml","grams":50,"kcal":20,"protein":0,"fat":0,"carbs":1}]}]}
            """)!.AsObject();
        var before = meal.DeepClone();
        Assert.That(DiaryPortions.IsManualFood(meal), Is.False);
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(meal, "Breakfast", "", .5, null, null));
        Assert.That(JsonNode.DeepEquals(before, meal), Is.True);
        var doubled = DiaryPortions.Edit(meal, "Breakfast", "", 2, null, null);
        Assert.That(ReadNutrition(doubled), Is.EqualTo(new Nutrients(200, 4, 6, 2, 4)));
        Assert.That(DiaryPortions.Number(doubled["grams"]), Is.EqualTo(50));
        Assert.That(doubled.ContainsKey("per100g"), Is.False);
        var ingredients = doubled["ingredientItems"]!.AsArray();
        Assert.That(DiaryPortions.Number(ingredients[0]!["servingQuantity"]), Is.EqualTo(2));
        Assert.That(DiaryPortions.Number(ingredients[1]!["grams"]), Is.EqualTo(200));
        Assert.That(DiaryPortions.Number(ingredients[1]!["ingredientItems"]![0]!["grams"]), Is.EqualTo(100));
        Assert.That(doubled["ingredients"]!.ToString(), Does.Contain("50 g").And.Contain("200 ml"));
    }

    /// <summary>Checks recovery of measured legacy entries and preservation of their original unit.</summary>
    /// <param name="unit">Original saved measurement unit.</param>
    [TestCase("g")]
    [TestCase("ml")]
    [TestCase("pc")]
    public void LegacyMeasuredEntryRescalesWithoutRoundingOrAssumingDensity(string unit)
    {
        var entry = JsonNode.Parse("""
            {"source":"Library","name":"Sample","grams":2,"kcal":2.468,"protein":1,"carbs":0,"fat":0,"fiber":null}
            """)!.AsObject();
        entry["unit"] = unit;
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, "Sample", "", 3, unit == "g" ? "ml" : "g", null));
        var result = DiaryPortions.Edit(entry, "Sample", "", 3, unit, null);
        Assert.That(ReadNutrition(result).Kcal, Is.EqualTo(3.702).Within(1e-12));
        Assert.That(ReadNutrition(result).Fiber, Is.Null);
        Assert.That(result.ContainsKey("per100g"), Is.EqualTo(unit != "pc"));
        entry["grams"] = 0;
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, "Sample", "", 3, unit, null));
    }

    /// <summary>Rejects malformed stored measurements and limits only final diary amounts.</summary>
    /// <param name="field">Top-level field being validated.</param>
    /// <param name="value">Invalid JSON number or incompatible value.</param>
    [TestCase("grams", "0")]
    [TestCase("grams", "-1")]
    [TestCase("grams", "1e101")]
    [TestCase("grams", "null")]
    [TestCase("fiber", "false")]
    [TestCase("protein", "1e101")]
    [TestCase("carbs", "\"NaN\"")]
    [TestCase("fat", "\"Infinity\"")]
    [TestCase("kcal", "-0.01")]
    public void DiaryRejectsUnusableFinalValues(string field, string value)
    {
        var entry = DiaryPortions.Create(Date, false, null);
        entry["kcal"] = 1e100;
        entry["per100g"] = new JsonObject { ["kcal"] = 1e101 };
        Assert.DoesNotThrow(() => DiaryPortions.ValidateTotals(entry));
        entry[field] = JsonNode.Parse(value);
        Assert.Throws<DataStoreException>(() => DiaryPortions.ValidateTotals(entry));
    }

    /// <summary>Checks that invalid sources and manual edits cannot silently create zero-valued intake.</summary>
    [Test]
    public void InvalidManualEditsLeaveTheTemplateIntact()
    {
        Assert.Throws<DataStoreException>(() => DiaryPortions.Create(Date, false, new object()));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Create(Date, false, new NutritionFood(3, "Unknown", "kg", 1, 2, 3, 4, 5)));
        var entry = DiaryPortions.Create(Date, false, null);
        var before = entry.DeepClone();
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, " ", "", 1, "g", null));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, new string('a', 201), "", 1, "g", null));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, "Food", "", double.NaN, "g", null));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, "Food", "", 1, "kg", null));
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(entry, "Food", "", 1, "g", ManualTotals with { Fat = -1 }));
        Assert.That(JsonNode.DeepEquals(before, entry), Is.True);
    }

    /// <summary>
    /// Rejects corrupt serving snapshots without mutating the historical entry.
    /// </summary>
    /// <param name="field">Snapshot field to replace.</param>
    /// <param name="replacement">Incompatible unit or unusable weight.</param>
    [TestCase("unit", "ml")]
    [TestCase("weight", "0")]
    [TestCase("weight", "1e308")]
    public void UnusableServingBasisLeavesHistoryIntact(string field, string replacement)
    {
        var basis = new ServingBasis("Scoop", 10, 1.234, 0, 0, 0, null);
        var serving = new NutritionServing(1, "Scoop", 10, 2, null, "Oats", basis);
        var original = DiaryPortions.Create(Date, false, serving);
        var snapshot = original["ingredientItems"]![0]!["servingBasis"]!.AsObject();
        snapshot[field] = field == "unit" ? JsonValue.Create(replacement) : JsonNode.Parse(replacement);
        string before = original.ToJsonString();
        Assert.Throws<DataStoreException>(() => DiaryPortions.Edit(original, "Changed", "Notes", 2, "g", null));
        Assert.That(original.ToJsonString(), Is.EqualTo(before));
    }
}
