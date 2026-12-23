using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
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
        Assert.That(ReadNutrition(amountOnlyEdit), Is.EqualTo(new Nutrients(1380, 75, 138, 56, 7)));

        var edited = DiaryPortions.Edit(webEntry, "Lunch", "Updated", 554, "g", ManualTotals);
        var reopened = Reopen(edited);

        AssertManualPortion(reopened, "g", 554);
        Assert.That(reopened["id"]!.ToString(), Is.EqualTo(webEntry["id"]!.ToString()));
        Assert.That(reopened["notes"]!.ToString(), Is.EqualTo("Updated"));
        Assert.That(JsonNode.DeepEquals(reopened, DiaryPortions.Edit(reopened, "Lunch", "Updated", 554, "g", null)),
            Is.True);
        AssertManualPortion(DiaryPortions.Edit(reopened, "Lunch", "Updated", 600, "g", null), "g", 600);
    }

    [Test]
    public void LegacyStandaloneManualEntryKeepsTotalsAndUnknownFibreWhenQuantityChanges()
    {
        var original = (JsonObject)JsonNode.Parse("""
                                                  {"type":"food","name":"Lunch","source":"Manuel registrering","unit":"g","grams":500,
                                                   "kcal":"1400","protein":76,"carbs":140,"fat":58}
                                                  """)!;
        var edited = DiaryPortions.Edit(original, "Lunch", "", 554, "g", null);

        Assert.That(ReadNutrition(edited), Is.EqualTo(ManualTotals with { Fiber = null }));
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
}