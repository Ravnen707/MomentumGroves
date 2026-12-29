using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Tests.Infrastructure;
using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.Data;

public sealed class LocalFoodStoreTests
{
    /// <summary>Checks manual selection and persistence when the library contains both mass and volume sources.</summary>
    /// <param name="unit">The unit explicitly selected for the serving.</param>
    /// <param name="energy">Expected energy for a half-sized portion.</param>
    /// <returns>The completed selection, save and independent reload check.</returns>
    [TestCase("g", 40)]
    [TestCase("ml", 20)]
    public async Task ManualServingUsesOnlyTheSelectedFood(string unit, double energy)
    {
        using var files = new TemporaryAppFiles();
        var store = new LocalFoodStore(files.AppDataDirectory);
        await store.SaveAsync(new FoodDto { Name = "Oats", Unit = "g", Kcal = 80 });
        await store.SaveAsync(new FoodDto { Name = "Milk", Unit = "ml", Kcal = 40 });
        var model = new ServingCreationViewModel(store, new(false));
        await model.LoadAsync(default);
        Assert.That(model.Selected, Is.Null);
        Assert.That(model.Sources.Select(food => food.Unit), Is.EquivalentTo(new[] { "g", "ml" }));
        Assert.ThrowsAsync<DataStoreException>(() => model.SaveAsync("Small", 50));

        model.Selected = model.Sources.Single(food => food.Unit == unit);
        await model.LoadAsync(default);
        Assert.That(model.Preview(50).Kcal, Is.EqualTo(energy));
        await model.SaveAsync("Small", 50);
        var saved = await new LocalFoodStore(files.AppDataDirectory).GetFoodsAsync();
        var serving = saved.Single(food => food.Unit == unit).Servings!.Single();
        Assert.That(serving.Name, Is.EqualTo("Small"));
        Assert.That(serving.Weight, Is.EqualTo(50));
        Assert.That(saved.Single(food => food.Unit != unit).Servings, Is.Null.Or.Empty);
    }

    [Test]
    public async Task ExistingStandaloneFoodsRemainReadableAfterAnEdit()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var id = Guid.NewGuid();
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "foods.json"),
                $$"""[{"Id":"{{id}}","Name":"Oats","Unit":"g","Kcal":370},{"Name":"Milk","Unit":"ml"}]""");
            IFoodStore store = new LocalFoodStore(directory.FullName);
            var food = (await store.GetFoodsAsync()).Single(item => item.Id == id);
            food.Kcal = 375;
            var saved = await store.SaveAsync(food);

            var reloaded = await new LocalFoodStore(directory.FullName).GetFoodsAsync();
            Assert.Multiple(() =>
            {
                Assert.That(saved?.Kcal, Is.EqualTo(375));
                Assert.That(reloaded, Has.Count.EqualTo(2));
                Assert.That(reloaded.Single(item => item.Id == id).Kcal, Is.EqualTo(375));
                Assert.That(reloaded.Any(item => item.Name == "Milk"), Is.True);
            });
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
