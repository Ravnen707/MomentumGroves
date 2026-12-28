using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

/// <summary>Presents the energy and four nutrients of an ingredient or meal.</summary>
public class MealSummary : VerticalStackLayout
{
    private readonly Label _energy = NutritionLayout.Heading("");
    private readonly Label _protein = Text();
    private readonly Label _carbs = Text();
    private readonly Label _fat = Text();
    private readonly Label _fibre = Text();

    /// <summary>Builds a compact, reusable nutrient grid for a card or the entire meal.</summary>
    /// <param name="heading">The title or portion controls shown beside the calories.</param>
    public MealSummary(View heading)
    {
        Spacing = 12;
        _energy.SetDynamicResource(Label.TextColorProperty, NutritionLayout.Accent);
        _energy.HorizontalTextAlignment = TextAlignment.End;
        _energy.VerticalTextAlignment = TextAlignment.Center;
        var header = NutritionLayout.Row(heading, _energy);
        header.ColumnDefinitions[0].Width = new GridLength(2, GridUnitType.Star);
        Children.Add(header);
        Children.Add(NutrientRow(Metric("Protein", _protein), Metric("Carbs", _carbs)));
        Children.Add(NutrientRow(Metric("Fat", _fat), Metric("Fibre", _fibre)));
    }

    /// <summary>Gives each nutrient half the available width with a gutter between pairs.</summary>
    /// <param name="left">The first label and value.</param>
    /// <param name="right">The second label and value.</param>
    /// <returns>An evenly divided nutrient row.</returns>
    private static Grid NutrientRow(View left, View right)
    {
        var row = NutritionLayout.Row(left, right);
        row.ColumnSpacing = 16;
        return row;
    }

    /// <summary>Aligns the nutrient name and its changing value to opposite edges of the column.</summary>
    /// <param name="name">The visible nutrient name.</param>
    /// <param name="value">The label updated when the portion changes.</param>
    /// <returns>The paired caption and measurement.</returns>
    private static Grid Metric(string name, Label value)
    {
        value.FontAttributes = FontAttributes.Bold;
        value.HorizontalTextAlignment = TextAlignment.End;
        var pair = NutritionLayout.Row(Text(name, true), value);
        pair.ColumnSpacing = 4;
        pair.ColumnDefinitions[0].Width = GridLength.Auto;
        return pair;
    }

    /// <summary>Displays rounded diary values without feeding them back into the draft.</summary>
    /// <param name="values">Unrounded contributions or null for incomplete input.</param>
    public void Show(Nutrients? values)
    {
        _energy.Text = values == null ? "— kcal" : $"{NutritionPrecision.Field(values.Kcal):0.##} kcal";
        _protein.Text = FormatGrams(values?.Protein);
        _carbs.Text = FormatGrams(values?.Carbs);
        _fat.Text = FormatGrams(values?.Fat);
        _fibre.Text = FormatGrams(values == null ? null : values.Fiber ?? 0);
    }

    /// <summary>Formats a measured contribution or marks an unfinished value.</summary>
    /// <param name="value">The measured quantity in grams.</param>
    /// <returns>The rounded measurement with its unit or an incomplete marker.</returns>
    private static string FormatGrams(double? value)
    {
        return value == null ? "—" : $"{NutritionPrecision.Field(value):0.##} g";
    }
}
