using System.Globalization;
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
    private readonly HttpClient _http;

    /// <summary>Creates a dedicated anonymous client for public catalogue lookups.</summary>
    public OpenFoodFactsService() : this(new HttpClient())
    {
    }

    /// <summary>Uses the supplied anonymous public catalogue client.</summary>
    /// <param name="http">Client isolated from private application credentials.</param>
    public OpenFoodFactsService(HttpClient http)
    {
        _http = http;
    }

    /// <summary>
    /// Looks up a barcode and returns nutrition per 100 grams or millilitres.
    /// </summary>
    /// <param name="barcode">The scanned EAN or UPC digits.</param>
    /// <param name="cancellationToken">Cancels an obsolete lookup.</param>
    /// <returns>The identified product or null if no product was found.</returns>
    /// <exception cref="InvalidOperationException">The barcode or returned product details are incomplete.</exception>
    public async Task<ScannedFood?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(barcode) || !Regex.IsMatch(barcode, @"\A[0-9]{8,14}\z"))
        {
            throw new InvalidOperationException("This barcode is not a supported EAN or UPC number.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://world.openfoodfacts.org/api/v2/product/{barcode}.json?fields=status,product_name,product_name_da,nutrition_data_per,nutriments");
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

        var name = ReadString(product, "product_name_da");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = ReadString(product, "product_name");
        }

        if (string.IsNullOrWhiteSpace(name) || !product.TryGetProperty("nutriments", out var nutrients) || nutrients.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                "Open Food Facts is missing the product name or nutrition information.");
        }

        var declaredVolume = string.Equals(ReadString(product, "nutrition_data_per"), "100ml", StringComparison.OrdinalIgnoreCase);
        var volume = declaredVolume || nutrients.EnumerateObject().Any(field =>
            field.Name is ("energy-kcal_100ml" or "energy-kj_100ml" or "energy_100ml" or "proteins_100ml"
                or "carbohydrates_100ml" or "fat_100ml" or "fiber_100ml") &&
            field.Value.ValueKind != JsonValueKind.Null &&
            (field.Value.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(field.Value.GetString())));
        var kcal = Measurement(nutrients, "energy-kcal", volume, declaredVolume);
        if (kcal is null)
        {
            var energy = volume ? ReadNumber(nutrients, "energy-kj_100ml") ?? ReadNumber(nutrients, "energy_100ml") : null;
            if (energy is null && (!volume || declaredVolume))
            {
                energy = ReadNumber(nutrients, "energy-kj_100g") ?? ReadNumber(nutrients, "energy_100g");
            }

            kcal = NutrientValue.Kilocalories(energy);
        }

        var protein = Measurement(nutrients, "proteins", volume, declaredVolume);
        var carbs = Measurement(nutrients, "carbohydrates", volume, declaredVolume);
        var fat = Measurement(nutrients, "fat", volume, declaredVolume);
        var fiber = Measurement(nutrients, "fiber", volume, declaredVolume);
        var values = NutrientValue.ResolveInput(new(kcal, protein, carbs, fat, fiber));
        return new ScannedFood(name, volume ? "ml" : "g", values.Kcal!.Value, values.Protein!.Value,
            values.Carbs!.Value, values.Fat!.Value, values.Fiber);
    }

    /// <summary>Uses generic provider fields for volume only when the product declares that basis.</summary>
    /// <param name="nutrients">Product measurements.</param>
    /// <param name="key">Nutrient identifier without a measurement suffix.</param>
    /// <param name="volume">Whether this lookup uses the volume column.</param>
    /// <param name="declaredVolume">Whether generic fields explicitly represent 100 ml.</param>
    /// <returns>The measurement in the selected column, or null when absent.</returns>
    /// <exception cref="InvalidOperationException">The selected measurement is invalid.</exception>
    private static double? Measurement(JsonElement nutrients, string key, bool volume, bool declaredVolume)
    {
        var direct = volume ? ReadNumber(nutrients, key + "_100ml") : null;
        return direct ?? (!volume || declaredVolume ? ReadNumber(nutrients, key + "_100g") : null);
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
