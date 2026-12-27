using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Tests.Infrastructure;

namespace MomentumGroves.Mobile.Tests.Data;

public class FoodLookupTests
{
    /// <summary>Checks measurement selection independently of the size printed on the package.</summary>
    /// <param name="basis">Catalogue nutrition basis.</param>
    /// <param name="fields">Available per-hundred measurements.</param>
    /// <param name="unit">Required form unit.</param>
    /// <param name="calories">Expected energy for the selected basis.</param>
    /// <param name="protein">Expected protein for the same basis.</param>
    /// <returns>The completed simulated provider lookup.</returns>
    [TestCase("100g", """{"energy-kcal_100g":1.234,"proteins_100g":"3,5"}""", "g", 1.234, 3.5)]
    [TestCase("100g", """{"energy-kcal_100g":7,"energy-kcal_100ml":null}""", "g", 7, 0)]
    [TestCase("", """{"energy-kcal_100ml":2.5,"proteins_100g":9}""", "ml", 2.5, 0)]
    [TestCase("100ml", """{"energy-kcal_100ml":0,"energy-kcal_100g":7,"proteins_100g":2,"fiber_100g":8}""", "ml", 0, 0)]
    [TestCase("100ml", """{"energy-kcal_100g":200,"energy_100ml":209.2}""", "ml", 50, 0)]
    [TestCase("100ml", """{"energy-kj_100g":418.4,"energy_100ml":209.2}""", "ml", 50, 0)]
    [TestCase("100ML", """{"energy_100g":418.4,"proteins_100ml":1.234}""", "ml", 0, 1.234)]
    [TestCase("100ml", """{"energy-kj_100ml":209.2,"proteins_100ml":"  "}""", "ml", 50, 0)]
    public async Task PackageVolumeCannotRelabelMassNutrition(string basis, string fields, string unit, double calories, double protein)
    {
        var payload = $$$"""
            {"status":1,"product":{"product_name":"Milk","product_name_da":"Mælk","quantity":"1 l",
             "nutrition_data_per":"{{{basis}}}","nutriments":{{{fields}}} }}
            """;
        using var http = new HttpClient(new ScriptedHttpHandler(request =>
        {
            Assert.That(request.RequestUri!.Query, Does.Contain("nutrition_data_per"));
            Assert.That(request.Headers.Authorization, Is.Null);
            Assert.That(request.Headers.Contains("apikey"), Is.False);
            return ScriptedHttpHandler.Json(payload);
        }));
        var result = await new OpenFoodFactsService(http).LookupAsync("12345678");
        Assert.That(result!.Unit, Is.EqualTo(unit));
        Assert.That(result.Name, Is.EqualTo("Mælk"));
        Assert.That(result.Kcal, Is.EqualTo(calories).Within(1e-12));
        Assert.That(result.Protein, Is.EqualTo(protein));
        Assert.That(result.Fiber, Is.Zero);
    }

    /// <summary>Distinguishes missing products from malformed data and allows a subsequent lookup.</summary>
    /// <param name="measurement">Invalid provider measurement.</param>
    /// <returns>The completed rejection and recovery check.</returns>
    [TestCase("-1")]
    [TestCase("true")]
    [TestCase("\"NaN\"")]
    [TestCase("1e999")]
    [TestCase("\"unknown\"")]
    public async Task InvalidProductCannotBecomeAZeroMeasurement(string measurement)
    {
        var invalid = """{"status":1,"product":{"product_name":"Oats","nutriments":{"fiber_100g":""" + measurement + "}}}";
        var handler = new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(invalid),
            request => ScriptedHttpHandler.Json("""{"status":0}"""),
            request => ScriptedHttpHandler.Json("""{"status":1,"product":{"product_name":"Oats","nutriments":{}}}"""));
        using var http = new HttpClient(handler);
        var service = new OpenFoodFactsService(http);
        Assert.ThrowsAsync<InvalidOperationException>(() => service.LookupAsync("1234567"));
        Assert.ThrowsAsync<InvalidOperationException>(() => service.LookupAsync("123456789012345"));
        Assert.That(handler.Remaining, Is.EqualTo(3));
        Assert.ThrowsAsync<InvalidOperationException>(() => service.LookupAsync("12345678"));
        Assert.That(await service.LookupAsync("12345678"), Is.Null);
        Assert.That(await service.LookupAsync("12345678901234"), Is.EqualTo(new ScannedFood("Oats", "g", 0, 0, 0, 0, 0)));
    }

    /// <summary>Checks synthetic OCR rows for unit handling, conflicting readings and reference intake filtering.</summary>
    [Test]
    public void PrintedLabelUsesOnlyUnambiguousPrimaryValues()
    {
        var rows = new[]
        {
            "Product name: Oats", "Per 100 g", "Energy 418.4 kJ", "Protein 3,125 g", "Fat 2 g",
            "Saturated fat 1 g", "Fibre 1250 mg", "Carbohydrates 10 g", "Carbohydrates 14 g",
            "Of which sugars 4 g", "Reference intake 2000 kcal"
        };
        var words = rows.Select((row, index) => new LabelWord(0, 160, index * 30, 12, row));
        var column = NutritionLabel.Read(words.Reverse()).Single();
        Assert.That(column.ProductName, Is.EqualTo("Oats"));
        Assert.That(column.Unit, Is.EqualTo("g"));
        Assert.That(column.Quantity, Is.EqualTo(100));
        Assert.That(column.Kcal, Is.EqualTo(100).Within(1e-12));
        Assert.That(column.Protein, Is.EqualTo(3.125));
        Assert.That(column.Fat, Is.EqualTo(2));
        Assert.That(column.Fibre, Is.EqualTo(1.25));
        Assert.That(column.Carbs, Is.Null);
        Assert.That(column.ValueCount, Is.EqualTo(4));
    }

    /// <summary>Checks that a confirmed serving stays in the printed unit and preserves unknown measurements.</summary>
    [Test]
    public void PrintedPortionCannotBeConvertedAcrossDimensions()
    {
        var column = NutritionLabel.Read([new(0, 150, 10, 10, "Serving 25 ml"), new(0, 150, 40, 10, "Protein 1.234 g"),
            new(0, 150, 70, 10, "Fat < 1 g"), new(0, 150, 100, 10, "Fibre trace")]).Single();
        Assert.That(column.Serving, Is.True);
        Assert.That(column.Quantity, Is.EqualTo(25));
        Assert.Throws<ArgumentException>(() => column.PerHundred(25, "g"));
        Assert.Throws<ArgumentException>(() => column.PerHundred(0, "ml"));
        Assert.Throws<ArgumentException>(() => column.PerHundred(25, "cl"));
        var scaled = column.PerHundred(25, "ml");
        Assert.That(scaled.Protein, Is.EqualTo(4.936).Within(1e-12));
        Assert.That(scaled.Fat, Is.Null);
        Assert.That(scaled.Fibre, Is.Null);
        Assert.That(scaled.Serving, Is.False);
        Assert.That(scaled.Unit, Is.EqualTo("ml"));
        Assert.That(NutritionLabel.Read([]), Is.Empty);
        Assert.That(NutritionLabel.Read([new(0, 100, 10, 10, "100 ml"), new(0, 100, 40, 10, "100 g"),
            new(0, 100, 70, 10, "Protein 1 g")]), Is.Empty);
    }

    /// <summary>Rejects invalid barcode characters locally and recovers after catalogue errors.</summary>
    /// <returns>The completed lookup using the available product name.</returns>
    [Test]
    public async Task CatalogueFailuresDoNotPreventRetryWithAnUntranslatedProduct()
    {
        var handler = new ScriptedHttpHandler(
            request => new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable),
            request => ScriptedHttpHandler.Json("""{"status":1,"product":{"product_name":"Milk","nutriments":null}}"""),
            request => ScriptedHttpHandler.Json("""{"status":1,"product":{"product_name_da":" ","product_name":"Milk","nutriments":{"fiber_100g":0}}}"""));
        using var http = new HttpClient(handler);
        var catalogue = new OpenFoodFactsService(http);
        Assert.ThrowsAsync<InvalidOperationException>(() => catalogue.LookupAsync("12345678\n"));
        Assert.ThrowsAsync<InvalidOperationException>(() => catalogue.LookupAsync("1234/5678"));
        Assert.ThrowsAsync<InvalidOperationException>(() => catalogue.LookupAsync("１２３４５６７８"));
        Assert.That(handler.Remaining, Is.EqualTo(3));
        var error = Assert.ThrowsAsync<HttpRequestException>(() => catalogue.LookupAsync("12345678"));
        Assert.That(error!.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.ServiceUnavailable));
        Assert.ThrowsAsync<InvalidOperationException>(() => catalogue.LookupAsync("12345678"));
        Assert.That(await catalogue.LookupAsync("12345678"), Is.EqualTo(new ScannedFood("Milk", "g", 0, 0, 0, 0, 0)));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Rejects conflicting catalogue measurements before filling the scanner form.</summary>
    [Test]
    public void VolumeDeclarationCannotRelabelGramOnlyMeasurements()
    {
        const string payload = """
            {"status":1,"product":{"product_name":"Milk","nutrition_data_per":"100ml",
             "nutriments":{"energy-kcal_100g":55,"fiber_100ml":null,"proteins_100ml":" "}}}
            """;
        using var http = new HttpClient(new ScriptedHttpHandler(request => ScriptedHttpHandler.Json(payload)));
        var service = new OpenFoodFactsService(http);
        var failure = Assert.ThrowsAsync<InvalidOperationException>(() => service.LookupAsync("12345678"));
        Assert.That(failure!.Message, Does.Contain("100 ml").And.Contain("100 g"));
    }
}
