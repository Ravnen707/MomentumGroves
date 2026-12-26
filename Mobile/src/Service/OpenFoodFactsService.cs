using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Service;

/// <summary>
/// Looks up scanned retail products without persisting their information.
/// </summary>
public sealed class OpenFoodFactsService
{
    private readonly HttpClient _http = new();

    /// <summary>
    /// Looks up a barcode and returns nutrition per 100 grams or millilitres.
    /// </summary>
    /// <param name="barcode">The scanned EAN or UPC digits.</param>
    /// <param name="cancellationToken">Cancels an obsolete lookup.</param>
    /// <returns>The identified product or null if no product was found.</returns>
    /// <exception cref="InvalidOperationException">The barcode or returned product details are incomplete.</exception>
    public async Task<ScannedFood?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (!Regex.IsMatch(barcode, @"^\d{8,14}$"))
        {
            throw new InvalidOperationException("This barcode is not a supported EAN or UPC number.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://world.openfoodfacts.org/api/v2/product/{barcode}.json?fields=status,product_name,product_name_da,quantity,nutriments");
        request.Headers.UserAgent.ParseAdd("MomentumGrovesMobile/1.0 (private food diary)");
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
        var root = json.RootElement;
        if (!root.TryGetProperty("status", out var status) || status.GetInt32() != 1 ||
            !root.TryGetProperty("product", out var product))
        {
            return null;
        }

        var name = ReadString(product, "product_name_da") ?? ReadString(product, "product_name");
        if (string.IsNullOrWhiteSpace(name) || !product.TryGetProperty("nutriments", out var nutrients))
        {
            throw new InvalidOperationException(
                "Open Food Facts is missing the product name or nutrition information.");
        }

        var kcal = ReadNumber(nutrients, "energy-kcal_100g");
        if (kcal is null && ReadNumber(nutrients, "energy_100g") is { } kilojoules)
        {
            kcal = NutrientValue.Kilocalories(kilojoules);
        }

        var protein = ReadNumber(nutrients, "proteins_100g");
        var carbs = ReadNumber(nutrients, "carbohydrates_100g");
        var fat = ReadNumber(nutrients, "fat_100g");
        var values = NutrientValue.ResolveInput(new(kcal, protein, carbs, fat, ReadNumber(nutrients, "fiber_100g")));

        var quantity = ReadString(product, "quantity") ?? string.Empty;
        var liquid = Regex.IsMatch(quantity, @"\b(?:\d+[.,]?\d*\s*)?(?:ml|cl|dl|l)\b", RegexOptions.IgnoreCase);
        return new ScannedFood(name, liquid ? "ml" : "g", values.Kcal!.Value, values.Protein!.Value,
            values.Carbs!.Value, values.Fat!.Value, values.Fiber);
    }

    private static string? ReadString(JsonElement parent, string key)
    {
        return parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    /// <summary>Reads a nonnegative product measurement supplied as a number or a numeric string.</summary>
    /// <param name="parent">The product's nutrient object.</param>
    /// <param name="key">The requested nutrient property.</param>
    /// <returns>The original measurement, or null if omitted.</returns>
    /// <exception cref="InvalidOperationException">The supplied value is invalid or negative.</exception>
    private static double? ReadNumber(JsonElement parent, string key)
    {
        if (!parent.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null ||
            value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
        {
            return null;
        }

        double number = 0;
        var valid = value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number);
        if (!valid && value.ValueKind == JsonValueKind.String)
        {
            valid = double.TryParse(value.GetString()?.Replace(',', '.'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out number);
        }

        if (!valid || !NutrientValue.IsNonNegative(number))
        {
            throw new InvalidOperationException("The product has invalid nutrition values. Check the printed label.");
        }

        return number;
    }
}
