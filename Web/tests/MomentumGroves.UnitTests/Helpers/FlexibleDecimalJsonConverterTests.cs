using System.Text.Json;
using MomentumGroves.Helper;

namespace MomentumGroves.Tests.Helpers;

[TestFixture]
public sealed class FlexibleDecimalJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new()
        { Converters = { new FlexibleDecimalJsonConverter() } };

    /// <summary>
    /// Verifies that JSON numbers and supported numeric strings deserialize to the expected value.
    /// </summary>
    /// <param name="json">The JSON number or quoted numeric string.</param>
    /// <param name="expected">The expected numeric value.</param>
    [TestCase("0", 0d)]
    [TestCase("-1.25e2", -125d)]
    [TestCase("\"42\"", 42d)]
    [TestCase("\"  +1.25  \"", 1.25d)]
    [TestCase("\"-1,25\"", -1.25d)]
    [TestCase("\".5\"", 0.5d)]
    public void Read_ParsesSupportedNumericValues(string json, double expected)
    {
        Assert.That(JsonSerializer.Deserialize<double>(json, Options), Is.EqualTo(expected));
    }

    /// <summary>
    /// Verifies that unsupported tokens and numeric strings produce the expected validation error.
    /// </summary>
    /// <param name="json">The JSON input to reject.</param>
    /// <param name="message">The expected validation message.</param>
    [TestCase("\"1,234.56\"", "Mixed decimal separators are not supported.")]
    [TestCase("\"1.234,56\"", "Mixed decimal separators are not supported.")]
    [TestCase("\"\"", "Expected a valid numeric value.")]
    [TestCase("\"   \"", "Expected a valid numeric value.")]
    [TestCase("\"abc\"", "Expected a valid numeric value.")]
    [TestCase("\"1e2\"", "Expected a valid numeric value.")]
    [TestCase("\"1,2,3\"", "Expected a valid numeric value.")]
    [TestCase("\"NaN\"", "Expected a valid numeric value.")]
    [TestCase("\"Infinity\"", "Expected a valid numeric value.")]
    [TestCase("true", "Expected a valid numeric value.")]
    [TestCase("[]", "Expected a valid numeric value.")]
    [TestCase("{}", "Expected a valid numeric value.")]
    public void Read_RejectsUnsupportedValues(string json, string message)
    {
        Assert.That(() => JsonSerializer.Deserialize<double>(json, Options),
            Throws.TypeOf<JsonException>().With.Message.Contains(message));
    }

    /// <summary>
    /// Verifies that a decimal string outside the finite double range is rejected.
    /// </summary>
    [Test]
    public void Read_RejectsOverflowingNumericString()
    {
        var json = JsonSerializer.Serialize(new string('9', 310));

        Assert.That(() => JsonSerializer.Deserialize<double>(json, Options),
            Throws.TypeOf<JsonException>().With.Message.Contains("Expected a valid numeric value."));
    }

    /// <summary>
    /// Verifies that finite values are written as JSON numbers with the expected numeric value.
    /// </summary>
    /// <param name="value">The value to serialize.</param>
    [TestCase(0d)]
    [TestCase(-1.25d)]
    [TestCase(double.MaxValue)]
    public void Write_EmitsJsonNumber(double value)
    {
        var json = JsonSerializer.Serialize(value, Options);
        using var document = JsonDocument.Parse(json);

        Assert.That(document.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Number));
        Assert.That(document.RootElement.GetDouble(), Is.EqualTo(value));
    }

    /// <summary>
    /// Verifies that the JSON writer rejects values outside the finite number range.
    /// </summary>
    /// <param name="value">The non-finite value to reject.</param>
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void Write_RejectsNonFiniteValues(double value)
    {
        Assert.That(() => JsonSerializer.Serialize(value, Options), Throws.TypeOf<ArgumentException>());
    }
}