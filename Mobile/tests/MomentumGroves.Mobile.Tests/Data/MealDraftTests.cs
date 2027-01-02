using System.Text.Json.Nodes;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.Data;

/// <summary>Exercises the portable registration workflow against synthetic library snapshots.</summary>
public class MealDraftTests
{
    private static readonly DateOnly Date = new(2026, 12, 28);
    private static readonly NutritionFood Food = new(1, "Oats", "g", 80, 4, 8, 2, 1);
    private static readonly NutritionFood Drink = new(2, "Milk", "ml", 40, 2, 4, 1, null);

    /// <summary>Creates a card whose source stays available during verification.</summary>
    /// <param name="source">The synthetic food, serving or recipe.</param>
    /// <param name="cached">Whether the source requires offline confirmation.</param>
    /// <returns>A fresh, independent card.</returns>
    private static MealItemViewModel Card(object source, bool cached = false)
    {
        return new MealItemViewModel(DiaryPortions.Create(Date, false, source),
            _ => Task.FromResult(((object?)source, cached)));
    }

    /// <summary>Stay preserves the entire snapshot and Leave completes only the requested section change.</summary>
    /// <param name="destination">The selected tab, including the active Foods tab.</param>
    /// <returns>Completion of both confirmation choices.</returns>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task SectionResetWaitsForMealDecision(int destination)
    {
        var navigation = new SectionNavigationViewModel();
        var meal = new MealDraftViewModel();
        var template = DiaryPortions.Create(Date, false, null);
        var oats = Card(Food);
        oats.Update(48, null);
        meal.Add(oats);
        meal.Add(Card(Drink));
        var original = meal.Build(template, "Breakfast", "After training");
        var active = 1;
        var depth = 3;
        var prompts = 0;
        foreach (var leave in new[] { false, true })
        {
            await navigation.SelectAsync(active, destination, depth, () => meal.LeaveAsync(false, () =>
            {
                prompts++;
                return Task.FromResult(leave);
            }, () =>
            {
                depth = 1;
                return Task.FromResult(true);
            }), index => active = index);

            if (!leave)
            {
                Assert.That(active, Is.EqualTo(1));
                Assert.That(depth, Is.EqualTo(3));
                Assert.That(JsonNode.DeepEquals(original, meal.Build(template, "Breakfast", "After training")), Is.True);
            }
        }

        Assert.That(prompts, Is.EqualTo(2));
        Assert.That(active, Is.EqualTo(destination));
        Assert.That(depth, Is.EqualTo(1));
        Assert.That(meal.Count, Is.Zero);
    }

    /// <summary>Back skips confirmation for empty, removed and registered intake.</summary>
    /// <param name="finished">Whether the registration has completed.</param>
    /// <returns>Completion of the back action.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BackSkipsConfirmationWhenNoIntakeIsPending(bool finished)
    {
        var meal = new MealDraftViewModel();
        var item = Card(Drink);
        meal.Add(item);
        if (!finished)
        {
            meal.Remove(item);
        }

        var popped = false;
        var left = await meal.LeaveAsync(finished, () => throw new AssertionException("Unexpected confirmation."),
            () => Task.FromResult(popped = true));
        Assert.That(left && popped, Is.True);
        Assert.That(meal.Count, Is.Zero);
    }

    /// <summary>Repeated Back, Stay and a cancelled pop preserve the draft until a successful Leave.</summary>
    /// <returns>Completion of the serialized back attempts.</returns>
    [Test]
    public async Task BackDiscardsOnlyAfterConfirmedPop()
    {
        var meal = new MealDraftViewModel();
        meal.Add(Card(Food));
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var back = meal.LeaveAsync(false, () => decision.Task, () => throw new AssertionException("Unexpected pop."));
        Assert.That(await meal.LeaveAsync(false, () => throw new AssertionException("Duplicate dialog."),
            () => throw new AssertionException("Duplicate pop.")), Is.False);
        decision.SetResult(false);
        Assert.That(await back, Is.False);
        Assert.That(meal.Count, Is.EqualTo(1));
        var failure = new InvalidOperationException("Pop failed.");
        var error = Assert.ThrowsAsync<InvalidOperationException>(() =>
            meal.LeaveAsync(false, () => Task.FromResult(true), () => Task.FromException<bool>(failure)));
        Assert.That(error, Is.SameAs(failure));
        Assert.That(meal.Count, Is.EqualTo(1));
        Assert.That(await meal.LeaveAsync(false, () => Task.FromResult(true), () => Task.FromResult(false)), Is.False);
        Assert.That(meal.Count, Is.EqualTo(1));
        Assert.That(await meal.LeaveAsync(false, () => Task.FromResult(true), () => Task.FromResult(true)), Is.True);
        Assert.That(meal.Count, Is.Zero);
    }

    /// <summary>Checks that mass, volume and all nutrients survive one named diary snapshot.</summary>
    [Test]
    public void MixedMealKeepsIndependentMeasurementsAndStableIdentity()
    {
        var template = DiaryPortions.Create(Date, false, null);
        var meal = new MealDraftViewModel();
        var oats = Card(Food);
        meal.Add(oats);
        oats.Update(50, null);
        meal.Add(Card(Drink));

        var entry = meal.Build(template, "  Breakfast ", "  After training ");
        Assert.That(entry["name"]!.ToString(), Is.EqualTo("Breakfast"));
        Assert.That(entry["notes"]!.ToString(), Is.EqualTo("After training"));
        Assert.That(entry["date"]!.ToString(), Is.EqualTo("2026-12-28"));
        Assert.That(entry["id"]!.ToString(), Is.EqualTo(template["id"]!.ToString()));
        Assert.That(entry["type"]!.ToString(), Is.EqualTo("food"));
        Assert.That(entry["unit"], Is.Null);
        Assert.That(entry.ContainsKey("per100g"), Is.False);
        Assert.That(DiaryPortions.Number(entry["grams"]), Is.EqualTo(50));
        Assert.That(meal.Totals(), Is.EqualTo(new Nutrients(80, 4, 8, 2, .5)));
        Assert.That(DiaryPortions.ReadNutrients(entry), Is.EqualTo(meal.Totals()));
        Assert.That(JsonNode.DeepEquals(entry, meal.Build(template, "Breakfast", "After training")), Is.True);
    }

    /// <summary>Checks removal by card identity and unrounded accumulation before display rounding.</summary>
    [Test]
    public void RepeatedSelectionsKeepSeparateEditsAndIndependentSavedSnapshots()
    {
        var template = DiaryPortions.Create(Date, false, Food);
        var meal = new MealDraftViewModel();
        var first = Card(Food);
        var second = Card(Food);
        meal.Add(first);
        meal.Add(second);
        first.Update(25, new Nutrients(1.234, null, null, null, null));
        second.Update(75, null);
        var saved = meal.Build(template, "Oats", "");

        meal.Remove(first);
        Assert.That(meal.Count, Is.EqualTo(1));
        Assert.That(meal.Totals(), Is.EqualTo(new Nutrients(60, 3, 6, 1.5, .75)));
        Assert.That(saved["ingredientItems"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(DiaryPortions.Number(saved["per100g"]!["kcal"]), Is.EqualTo(60.3085).Within(1e-12));
        Assert.That(DiaryPortions.Number(template["kcal"]), Is.EqualTo(80));
        Assert.That(meal.Build(template, "Snack", "")["ingredientItems"]!.AsArray(), Has.Count.EqualTo(1));
    }

    /// <summary>Checks a drink as a single meal and as the only measured item beside pieces.</summary>
    [Test]
    public void PieceConversionPreservesTheFoodBasisWithoutInventingMass()
    {
        var template = DiaryPortions.Create(Date, false, Drink);
        var meal = new MealDraftViewModel();
        meal.Add(Card(Drink));
        var entry = meal.Build(template, "Milk", "");
        Assert.That(entry["unit"]!.ToString(), Is.EqualTo("ml"));
        Assert.That(entry["type"]!.ToString(), Is.EqualTo("food"));
        var piece = Card(Food);
        Assert.That(piece.SwitchUnit(25), Is.EqualTo(1));
        piece.Update(2, null);
        meal.Add(piece);

        var mixed = meal.Build(template, "Snack", "");
        Assert.That(DiaryPortions.Number(mixed["grams"]), Is.Zero);
        Assert.That(DiaryPortions.Number(mixed["kcal"]), Is.EqualTo(80));
        Assert.That(mixed["ingredientItems"]![1]!["measurementUnit"]!.ToString(), Is.EqualTo("g"));
        Assert.That(piece.SwitchUnit(2), Is.EqualTo(50));
        Assert.That(piece.Unit, Is.EqualTo("g"));
    }

    /// <summary>Checks whole serving validation and the edited basis after a subsequent diary edit.</summary>
    [Test]
    public void ServingCorrectionScalesFromItsOwnBasis()
    {
        var serving = new NutritionServing(3, "Scoop", 10, 1, null, "Oats", new("Scoop", 10, 8, 1, 2, 0, 0));
        var card = Card(serving);
        var meal = new MealDraftViewModel();
        meal.Add(card);
        Assert.That(card.InitialAmount, Is.EqualTo(1));
        Assert.Throws<DataStoreException>(() => card.SwitchUnit(1));
        Assert.Throws<DataStoreException>(() => card.Update(1.5, null));
        Assert.That(meal.Totals(), Is.Null);

        card.Update(3, new Nutrients(1.234, 1, 2, 0, 0));
        var saved = meal.Build(DiaryPortions.Create(Date, false, serving), "Scoops", "");
        Assert.That(DiaryPortions.Number(saved["grams"]), Is.EqualTo(30));
        Assert.That(DiaryPortions.Number(saved["kcal"]), Is.EqualTo(3.702).Within(1e-12));
        var edited = DiaryPortions.Edit(saved, "Scoops", "", 1, "g", null);
        Assert.That(DiaryPortions.Number(edited["kcal"]), Is.EqualTo(1.234));
    }

    /// <summary>Checks a measured recipe's equivalent pieces, ingredient history and corrected totals.</summary>
    [Test]
    public void RecipeConversionKeepsOriginalIngredients()
    {
        var recipe = new NutritionRecipe(1, "Porridge", 200, null, 80, 4, 8, 2, 1,
            [new(1, "Oats", "g", 100, 80, 4, 8, 2, 1)]);
        var card = Card(recipe);
        var meal = new MealDraftViewModel();
        meal.Add(card);
        Assert.That(card.SwitchUnit(100), Is.EqualTo(.5));
        card.Update(.5, new Nutrients(90, 4, 8, 2, 1));
        var saved = meal.Build(DiaryPortions.Create(Date, false, recipe), "Porridge", "");

        Assert.That(saved["unit"]!.ToString(), Is.EqualTo("pc"));
        Assert.That(saved.ContainsKey("per100g"), Is.False);
        Assert.That(DiaryPortions.Number(saved["kcal"]), Is.EqualTo(45));
        Assert.That(saved["ingredientItems"]![0]!["recipeIngredients"]!.AsArray(), Has.Count.EqualTo(1));
        Assert.That(card.SwitchUnit(.5), Is.EqualTo(100));
    }

    /// <summary>Checks empty meals, name boundaries and recovery from incomplete numeric input.</summary>
    [Test]
    public void InvalidDraftCannotReusePreviousTotals()
    {
        var template = DiaryPortions.Create(Date, false, null);
        var meal = new MealDraftViewModel();
        Assert.Throws<DataStoreException>(() => meal.Build(template, "Empty", ""));
        Assert.Throws<DataStoreException>(() => DiaryPortions.RegistrationIngredient(template));
        var card = Card(Food);
        meal.Add(card);
        Assert.Throws<DataStoreException>(() => meal.Build(template, " ", ""));
        Assert.Throws<DataStoreException>(() => meal.Build(template, new string('A', 201), ""));
        card.Invalidate();
        Assert.That(meal.Totals(), Is.Null);
        Assert.Throws<DataStoreException>(() => meal.Build(template, "Oats", ""));
        card.Update(100, null);
        var name = new string('A', 200);
        Assert.That(meal.Build(template, name, "")["name"]!.ToString(), Is.EqualTo(name));
    }

    /// <summary>Rejects invalid numeric edits without changing the source or retaining stale totals.</summary>
    /// <param name="value">The invalid measured amount.</param>
    [TestCase(-1)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void InvalidMeasurementsLeaveTheSourceAvailableForCorrection(double value)
    {
        var card = Card(Food);
        Assert.Throws<DataStoreException>(() => card.SwitchUnit(value));
        Assert.That(card.Unit, Is.EqualTo("g"));
        Assert.Throws<DataStoreException>(() => card.Update(value, null));
        Assert.Throws<DataStoreException>(() => card.Update(100, new Nutrients(value, 1, 1, 1, 1)));
        Assert.That(card.Portion, Is.Null);
        card.Update(100, null);
        Assert.That(DiaryPortions.Number(card.Portion!["kcal"]), Is.EqualTo(80));
    }

    /// <summary>Rejects a combined amount beyond the diary range while preserving valid individual cards.</summary>
    [Test]
    public void AggregateLimitCanBeCorrectedByRemovingOneItem()
    {
        var source = Food with { Kcal = 6e99 };
        var meal = new MealDraftViewModel();
        var second = Card(source);
        meal.Add(Card(source));
        meal.Add(second);
        var template = DiaryPortions.Create(Date, false, null);
        Assert.Throws<DataStoreException>(() => meal.Build(template, "Breakfast", ""));
        Assert.That(meal.Count, Is.EqualTo(2));
        meal.Remove(second);
        Assert.That(DiaryPortions.Number(meal.Build(template, "Breakfast", "")["kcal"]), Is.EqualTo(6e99));
    }

    /// <summary>Checks cancellation during a source read and a later successful check of the same draft.</summary>
    /// <returns>The completed verification after cancellation.</returns>
    [Test]
    public async Task CancelledReadRetainsTheDraft()
    {
        using var cancellation = new CancellationTokenSource();
        var meal = new MealDraftViewModel();
        var card = new MealItemViewModel(DiaryPortions.Create(Date, false, Food), token =>
        {
            if (token.CanBeCanceled)
            {
                cancellation.Cancel();
            }

            return Task.FromResult(((object?)Food, false));
        });
        meal.Add(card);
        Assert.ThrowsAsync<OperationCanceledException>(() => meal.VerifyAsync(Date, cancellation.Token));
        Assert.That(await meal.VerifyAsync(Date, default), Is.False);
        Assert.That(meal.Totals()!.Kcal, Is.EqualTo(80));
    }

    /// <summary>Requires every retained record to match even when a prior read used cached data.</summary>
    /// <param name="missing">Whether the second source disappeared or changed.</param>
    /// <returns>The verification and recovery task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangedSelectionBlocksSaveUntilRemoved(bool missing)
    {
        var meal = new MealDraftViewModel();
        var first = Card(Food, true);
        first.Update(50, new Nutrients(100, 2, 3, 4, 5));
        meal.Add(first);
        object? latest = missing ? null : Drink with { Kcal = 41 };
        var stale = new MealItemViewModel(DiaryPortions.Create(Date, false, Drink),
            _ => Task.FromResult((latest, false)));
        meal.Add(stale);

        var error = Assert.ThrowsAsync<DataStoreException>(() => meal.VerifyAsync(Date, default));
        Assert.That(error!.Message, Does.Contain(missing ? "no longer available" : "changed"));
        Assert.That(meal.Count, Is.EqualTo(2));
        meal.Remove(stale);
        Assert.That(await meal.VerifyAsync(Date, default), Is.True);
        Assert.That(meal.Totals()!.Kcal, Is.EqualTo(50));
        Assert.ThrowsAsync<OperationCanceledException>(() => meal.VerifyAsync(Date, new CancellationToken(true)));
    }

    /// <summary>Checks that a one-off food keeps its own name and scales entered totals without library verification.</summary>
    /// <returns>Completion of the source check for a manual-only meal.</returns>
    [Test]
    public async Task ManualFoodScalesTotalsAndNeedsNoLibrary()
    {
        var meal = new MealDraftViewModel();
        var values = new Nutrients(75.125, 3, 5, 1, 2);
        var item = new MealItemViewModel(Date, "Bun", 1, "pc", values, false);
        meal.Add(item);
        item.Update(2, null);
        Assert.That(await meal.VerifyAsync(Date, default), Is.False);
        var entry = meal.Build(DiaryPortions.Create(Date, false, null), "Snack", "");
        var ingredient = DiaryPortions.RegistrationIngredient(entry);
        Assert.That(ingredient["name"]!.ToString(), Is.EqualTo("Bun"));
        Assert.That(ingredient["foodId"], Is.Null);
        Assert.That(DiaryPortions.ReadNutrients(entry), Is.EqualTo(new Nutrients(150.25, 6, 10, 2, 4)));
        Assert.That(DiaryPortions.Number(ingredient["grams"]), Is.EqualTo(2));
        var edited = DiaryPortions.Edit(entry, "Afternoon snack", "", 3, "pc", null);
        Assert.That(DiaryPortions.RegistrationIngredient(edited)["name"]!.ToString(), Is.EqualTo("Bun"));
    }

    /// <summary>Checks drink scaling, overrides and cached library verification in a mixed meal.</summary>
    /// <returns>Completion of the combined source verification.</returns>
    [Test]
    public async Task OneOffDrinkScalesBesideCachedFood()
    {
        var meal = new MealDraftViewModel();
        meal.Add(Card(Food, true));
        var drink = new MealItemViewModel(Date, "Juice", 250, "ml", new Nutrients(40, 0, 10, 0, 0), true);
        meal.Add(drink);
        Assert.That(meal.Totals()!.Kcal, Is.EqualTo(180));
        var ingredient = DiaryPortions.RegistrationIngredient(drink.Portion!);
        Assert.That(ingredient["source"]!.ToString(), Is.EqualTo("Manual entry"));
        Assert.That(ingredient["foodId"], Is.Null);
        drink.Update(125, new Nutrients(32, 0, 8, 0, 0));
        Assert.That(await meal.VerifyAsync(Date, default), Is.True);
        var entry = meal.Build(DiaryPortions.Create(Date, false, null), "Breakfast", "");
        Assert.That(DiaryPortions.ReadNutrients(entry), Is.EqualTo(new Nutrients(120, 4, 18, 2, 1)));
        meal.Remove(drink);
        Assert.That(meal.Totals()!.Kcal, Is.EqualTo(80));
    }

    /// <summary>Rejects invalid one-off portions before they enter the meal.</summary>
    /// <param name="amount">The attempted portion size.</param>
    /// <param name="unit">The requested measurement unit.</param>
    /// <param name="drink">Whether volume is required.</param>
    [TestCase(0, "g", false)]
    [TestCase(100, "g", true)]
    [TestCase(100, "invalid", false)]
    public void InvalidManualPortionsAreRejected(double amount, string unit, bool drink)
    {
        Assert.Throws<DataStoreException>(() => new MealItemViewModel(Date, "Item", amount, unit,
            new Nutrients(10, 0, 0, 0, 0), drink));
    }

    /// <summary>Verifies canonical drink storage, re-editing and mixed meal isolation.</summary>
    [Test]
    public void DrinkRetainsDensityWhenSavedAloneOrRemovedFromMixedMeal()
    {
        var meal = new MealDraftViewModel();
        var template = DiaryPortions.Create(Date, false, null);
        meal.Add(new MealItemViewModel(Date, "Juice", 250, "ml", new Nutrients(40, 0, 10, 0, 0), true));
        var drink = meal.Build(template, "Juice", "Notes");
        Assert.That(drink["type"]!.ToString(), Is.EqualTo("drink"));
        Assert.That(drink["unit"]!.ToString(), Is.EqualTo("ml"));
        Assert.That(DiaryPortions.Number(drink["ml"]), Is.EqualTo(250));
        Assert.That(DiaryPortions.Number(drink["per100ml"]!["kcal"]), Is.EqualTo(40));
        Assert.That(drink["ingredientItems"], Is.Null);
        var edited = DiaryPortions.Edit(drink, "Juice", "Notes", 125, "ml", null);
        Assert.That(DiaryPortions.Number(edited["kcal"]), Is.EqualTo(50));
        meal.Add(Card(Food));
        var mixed = meal.Build(template, "Lunch", "Notes");
        Assert.That(mixed["type"]!.ToString(), Is.EqualTo("food"));
        Assert.That(mixed["unit"], Is.Null);
        var legacy = DiaryPortions.ManualPortion(Date, "Juice", 250, "ml", new Nutrients(40, 0, 10, 0, 0), true);
        var converted = DiaryPortions.Edit(legacy, "Juice", "Notes", 125, "ml", null);
        Assert.That(converted["type"]!.ToString(), Is.EqualTo("drink"));
        Assert.That(DiaryPortions.Number(converted["kcal"]), Is.EqualTo(50));
        Assert.That(legacy["type"]!.ToString(), Is.EqualTo("food"));
        var remaining = DiaryPortions.EditIngredients(mixed, "Juice", "Notes", [250, null]);
        Assert.That(JsonNode.DeepEquals(drink, remaining), Is.True);
    }

    /// <summary>Checks historical copy identity, removal, precision and rejection without source mutation.</summary>
    [Test]
    public void CopiedMealUsesIndependentIngredientSnapshots()
    {
        var meal = new MealDraftViewModel();
        meal.Add(Card(Food));
        meal.Add(Card(Drink));
        var source = meal.Build(DiaryPortions.Create(Date, false, null), "Lunch", "Notes");
        source["extension"] = "retain";
        var copy = DiaryPortions.Copy(source, Date.AddDays(1));
        Assert.That(copy["date"]!.ToString(), Is.EqualTo("2026-12-29"));
        Assert.That(copy["id"]!.ToString(), Is.Not.EqualTo(source["id"]!.ToString()));
        Assert.Throws<DataStoreException>(() => DiaryPortions.EditIngredients(copy, "Lunch", "", [null, null]));
        Assert.Throws<DataStoreException>(() => DiaryPortions.EditIngredients(copy, "Lunch", "", [-1, 100]));
        var corrected = DiaryPortions.EditIngredients(copy, "Lunch", "Notes", [50, 100],
            [new Nutrients(90, 2, 4, 1, 0), null]);
        Assert.That(DiaryPortions.Number(corrected["kcal"]), Is.EqualTo(85));
        Assert.That(DiaryPortions.Number(corrected["ingredientItems"]![0]!["per100g"]!["kcal"]), Is.EqualTo(90));
        Assert.Throws<DataStoreException>(() => DiaryPortions.EditIngredients(copy, "Lunch", "", [50]));
        Assert.Throws<DataStoreException>(() => DiaryPortions.EditIngredients(copy, "Lunch", "", [50, 100],
            [new Nutrients(-1, 0, 0, 0, 0), null]));
        var edited = DiaryPortions.EditIngredients(copy, "Lunch", "Notes", [50.12349, null]);
        Assert.That(edited["extension"]!.ToString(), Is.EqualTo("retain"));
        Assert.That(edited["ingredients"]!.ToString(), Is.EqualTo("Oats (50.123 g)"));
        Assert.That(DiaryPortions.Number(edited["grams"]), Is.EqualTo(50.12349));
        Assert.That(DiaryPortions.Number(edited["kcal"]), Is.EqualTo(40.098792).Within(1e-12));
        Assert.That(DiaryPortions.Number(copy["kcal"]), Is.EqualTo(120));
        copy["ingredientItems"]![0]!["name"] = "Changed";
        Assert.That(source["ingredientItems"]![0]!["name"]!.ToString(), Is.EqualTo("Oats"));
    }

    /// <summary>Checks custom intake scaling, recovery and verification against an unchanged recipe.</summary>
    /// <returns>Completion of the source verification.</returns>
    [Test]
    public async Task CustomRecipeKeepsOriginalAndCanReturnToStandard()
    {
        var recipe = new NutritionRecipe(1, "Porridge", 200, null, 80, 4, 8, 2, 1,
            [new(1, "Oats", "g", 100, 80, 4, 8, 2, 1)]);
        var card = Card(recipe);
        Assert.That(card.Ingredients(100).Single().Amount, Is.EqualTo(50));
        Assert.Throws<DataStoreException>(() => card.Customize(100, []));
        Assert.Throws<DataStoreException>(() => card.Customize(100, [0]));
        Assert.That(card.Portion, Is.Null);
        card.Customize(100, [75]);
        var item = DiaryPortions.RegistrationIngredient(card.Portion!);
        Assert.That(item["entryMode"]!.ToString(), Is.EqualTo("recipe-custom"));
        Assert.That(DiaryPortions.Number(item["grams"]), Is.EqualTo(150));
        Assert.That(DiaryPortions.Number(item["kcal"]), Is.EqualTo(60));
        Assert.That(DiaryPortions.Number(item["ingredientItems"]![0]!["grams"]), Is.EqualTo(75));
        Assert.That(DiaryPortions.Number(item["recipeIngredients"]![0]!["amount"]), Is.EqualTo(100));
        Assert.That(await card.VerifyAsync(Date, default), Is.False);
        card.Update(100, null);
        Assert.That(DiaryPortions.Number(card.Portion!["kcal"]), Is.EqualTo(40));
    }
}
