using System.Text.Json;
using MomentumGroves.Infrastructure.Serialization;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Models;

namespace MomentumGroves.Tests.Services;

public class NutritionTransportTests
{
    /// <summary>Checks that JSON conversion preserves the full range of representable diary measurements.</summary>
    /// <param name="amount">Positive amount that must round-trip without display rounding.</param>
    [TestCase(3.702)]
    [TestCase(1e-40)]
    [TestCase(1.234567890123456e-25)]
    [TestCase(1e100)]
    public void DiaryRpcPreservesNumbersAndNestedSnapshotTypes(double amount)
    {
        const long identifier = 9007199254740993;
        var payload = JsonSerializer.SerializeToElement(new
        {
            id = identifier,
            ingredients = new[] { new { kcal = amount, fiber = (double?)null, name = "Oats", saved = true, removed = false } }
        });
        var encoded = JsonSerializer.SerializeToElement(SupabaseJson.ToRpcValue(payload));
        Assert.That(encoded.GetProperty("id").GetInt64(), Is.EqualTo(identifier));
        var ingredient = encoded.GetProperty("ingredients")[0];
        Assert.That(ingredient.GetProperty("kcal").GetDouble(), Is.EqualTo(amount));
        Assert.That(ingredient.GetProperty("fiber").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(ingredient.GetProperty("name").GetString(), Is.EqualTo("Oats"));
        Assert.That(ingredient.GetProperty("saved").GetBoolean(), Is.True);
        Assert.That(ingredient.GetProperty("removed").GetBoolean(), Is.False);
    }

    /// <summary>Checks the desktop import contract against actual mobile HTTP content.</summary>
    /// <returns>The completed serialization and read-back check.</returns>
    [Test]
    public async Task DesktopImportPreservesServingIdentityAndMeasurementPrecision()
    {
        var request = new ServingRequest(Guid.NewGuid(), "Cup", 125.125);
        var food = new FoodSyncDto { Id = Guid.NewGuid(), Name = "Milk", Unit = "ml", Kcal = 1.234, Fiber = 0, Servings = [request] };
        using var content = FoodSyncJson.CreateContent([food]);
        var payload = JsonSerializer.Deserialize<JsonElement>(await content.ReadAsStringAsync());
        var saved = FoodSyncJson.ReadBatch(payload)!.Single();
        Assert.That(saved.Id, Is.EqualTo(food.Id));
        Assert.That(saved.Unit, Is.EqualTo("ml"));
        Assert.That(saved.Kcal, Is.EqualTo(1.234));
        Assert.That(saved.Fiber, Is.Zero);
        Assert.That(saved.Servings!.Single(), Is.EqualTo(request));
        Assert.Throws<DataStoreException>(() => SupabaseJson.ReadNutrition<FoodSyncDto>("null"));
    }

    /// <summary>Rejects unsafe project settings before any client can send a request.</summary>
    /// <param name="url">Proposed project endpoint.</param>
    /// <param name="key">Synthetic credential format.</param>
    [TestCase("invalid", "sb_publishable_example")]
    [TestCase("http://project.invalid", "sb_publishable_example")]
    [TestCase("https://user@project.invalid", "sb_publishable_example")]
    [TestCase("https://project.invalid/path", "sb_publishable_example")]
    [TestCase("https://project.invalid/#fragment", "sb_publishable_example")]
    [TestCase("https://project.invalid", "not-publishable")]
    [TestCase("https://project.invalid", "sb_publishable_")]
    [TestCase("https://project.invalid", "sb_publishable_invalid!")]
    public void InvalidProjectConfigurationCannotBeUsed(string url, string key)
    {
        Assert.Throws<DataStoreException>(() => SupabaseConfiguration.Parse(url, key));
    }

    /// <summary>Checks that formatting a normalized project never displays the publishable key.</summary>
    [Test]
    public void ProjectDescriptionExposesOnlyItsOrigin()
    {
        var project = SupabaseConfiguration.Parse(" https://project.invalid/ ", " sb_publishable_example-1_2 ");
        Assert.That(project.ToString(), Is.EqualTo("https://project.invalid"));
        Assert.That(project.Key, Is.EqualTo("sb_publishable_example-1_2"));
    }
}
