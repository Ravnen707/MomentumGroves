using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionLayout
{
    internal static readonly Color Canvas = Color.FromArgb("#101417");
    internal static readonly Color Accent = Color.FromArgb("#A6DA7E");
    internal static readonly Color Panel = Color.FromArgb("#182226");
    internal static readonly Color Header = Color.FromArgb("#182226");
    internal static readonly Color Line = Color.FromArgb("#37474A");

    /// <summary>
    /// Creates a navigation stack with consistent dark chrome.
    /// </summary>
    /// <param name="root">The first page in the stack.</param>
    /// <returns>The styled navigation stack.</returns>
    public static NavigationPage Navigation(Page root)
    {
        return new NavigationPage(root) { BarBackgroundColor = Header, BarTextColor = Colors.White };
    }

    /// <summary>
    /// Wraps content in a dark rounded surface.
    /// </summary>
    /// <param name="content">The surface content.</param>
    /// <param name="highlight">Whether this is the primary summary.</param>
    /// <param name="padding">Optional padding in device-independent units.</param>
    /// <returns>The themed surface.</returns>
    public static Border Surface(View content, bool highlight = false, double padding = 9)
    {
        return new Border
        {
            BackgroundColor = highlight ? Color.FromArgb("#203529") : Panel,
            Stroke = highlight ? Accent : Line,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 11 },
            Padding = padding,
            Content = content
        };
    }

    /// <summary>
    /// Builds a readable section heading.
    /// </summary>
    /// <param name="title">The heading text.</param>
    /// <returns>The accessible heading label.</returns>
    public static Label Heading(string title)
    {
        var label = NutritionControls.Text(title);
        label.FontAttributes = FontAttributes.Bold;
        label.FontSize = 17;
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    /// <summary>
    /// Wraps related controls in one titled card.
    /// </summary>
    /// <param name="title">The group heading.</param>
    /// <param name="children">The controls in reading order.</param>
    /// <returns>The grouped surface.</returns>
    public static Border Section(string title, params View[] children)
    {
        return Section(Heading(title), children);
    }

    /// <summary>
    /// Wraps related controls in a section with a prebuilt heading.
    /// </summary>
    /// <param name="heading">The section heading.</param>
    /// <param name="children">The controls in reading order.</param>
    /// <returns>The grouped surface.</returns>
    public static Border Section(View heading, params View[] children)
    {
        var layout = new VerticalStackLayout { Spacing = 6 };
        layout.Children.Add(heading);
        foreach (var child in children)
        {
            layout.Children.Add(child);
        }
        return Surface(layout);
    }

    /// <summary>
    /// Adds an outline icon beside an accessible heading.
    /// </summary>
    /// <param name="title">The heading text.</param>
    /// <param name="symbol">The decorative outline symbol.</param>
    /// <returns>The heading row.</returns>
    public static View IconHeading(string title, NutritionSymbol symbol)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 6 };
        row.Add(new NutritionIcon(symbol, 17), 0);
        row.Add(Heading(title), 1);
        return row;
    }

    /// <summary>
    /// Places related controls in equal-width columns without fixed screen dimensions.
    /// </summary>
    /// <param name="children">The controls in reading order.</param>
    /// <returns>The responsive row.</returns>
    public static Grid Row(params View[] children)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        for (var index = 0; index < children.Length; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.Add(children[index], index);
        }
        return grid;
    }

    /// <summary>
    /// Wraps a native input in a rounded border with a persistent field label and optional unit.
    /// </summary>
    /// <param name="label">The persistent field label.</param>
    /// <param name="input">The existing native input.</param>
    /// <param name="unit">An optional measurement suffix.</param>
    /// <returns>The styled input group.</returns>
    public static View Input(string label, View input, string? unit = null)
    {
        if (input is Entry entry)
        {
            entry.Placeholder = null;
        }
        else if (input is Editor editor)
        {
            editor.Placeholder = null;
        }

        var line = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        line.Add(input, 0);
        if (!string.IsNullOrEmpty(unit))
        {
            var suffix = NutritionControls.Text(unit, true);
            suffix.FontSize = 12;
            suffix.VerticalOptions = LayoutOptions.Center;
            line.Add(suffix, 1);
        }

        var caption = NutritionControls.Text(label, true);
        caption.FontSize = 12;
        var field = Surface(line, padding: 8);
        if (input is Entry or Picker)
        {
            input.MinimumHeightRequest = 44;
            field.Padding = new Thickness(8, 0);
        }
        return new VerticalStackLayout { Spacing = 2, Children = { caption, field } };
    }

    /// <summary>
    /// Describes when a saved nutrition target takes effect.
    /// </summary>
    /// <param name="settings">The settings for the selected date.</param>
    /// <param name="prefix">The page-specific wording for a dated target.</param>
    /// <returns>The target history label.</returns>
    public static string EffectiveTarget(NutritionSettings? settings, string prefix)
    {
        if (settings?.Target is null)
        {
            return "No target applies to this date.";
        }

        return settings.EffectiveDate is null ? "Historical baseline target" : $"{prefix} {settings.EffectiveDate}";
    }

    /// <summary>
    /// Translates an assessed band into the status displayed on the card.
    /// </summary>
    /// <param name="band">The assessed nutrient band.</param>
    /// <returns>The status label, or null when unassessed.</returns>
    private static string? MetricStatus(NutrientBand band)
    {
        return band.Assessment switch
        {
            "Low" => "Below range",
            "In range" when band.Name == "Fibre" => "Minimum reached",
            "In range" => "Within range",
            "High" or "Above target" => "Above range",
            _ => null
        };
    }

    /// <summary>
    /// Formats a bounded range or a minimum intake.
    /// </summary>
    /// <param name="band">The calculated band.</param>
    /// <param name="unit">The displayed unit.</param>
    /// <returns>The range label, or null without a lower bound.</returns>
    private static string? MetricRange(NutrientBand band, string unit)
    {
        if (band.Low is not double low)
        {
            return null;
        }

        return band.Good is double good ? $"{low:0.#}\u2013{good:0.#} {unit}" : $"\u2265 {low:0.#} {unit}";
    }

    /// <summary>
    /// Formats intake and target values while distinguishing missing data from zero.
    /// </summary>
    /// <param name="band">The calculated band.</param>
    /// <param name="unit">The displayed unit.</param>
    /// <param name="preview">Whether to show the target alone.</param>
    /// <returns>The formatted metric value.</returns>
    private static string MetricAmount(NutrientBand band, string unit, bool preview)
    {
        if (preview)
        {
            return $"{band.Target:0.#} {unit}";
        }

        if (band.Actual is double known)
        {
            return band.Target is double goal ? $"{known:0.#} / {goal:0.#} {unit}" : $"{known:0.#} {unit}";
        }

        return band.Target is null ? "Unknown" : $"Unknown / {band.Target:0.#} {unit}";
    }

    /// <summary>
    /// Presents one metric with its values, progress and applicable range.
    /// </summary>
    /// <param name="band">The calculated nutrient band.</param>
    /// <param name="preview">Whether this is a target-only preview.</param>
    /// <param name="assessed">Whether intake progress can be assessed.</param>
    /// <returns>A themed metric card.</returns>
    public static View Metric(NutrientBand band, bool preview = false, bool assessed = true)
    {
        var primary = band.Name == "Calories";
        var unit = primary ? "kcal" : "g";
        var status = assessed && !preview ? MetricStatus(band) : null;
        var (color, tint) = status switch
        {
            "Below range" => (Color.FromArgb("#E5B556"), Color.FromArgb("#28241A")),
            "Within range" or "Minimum reached" => (Accent, Color.FromArgb("#192C22")),
            "Above range" => (Color.FromArgb("#F08C88"), Color.FromArgb("#302021")),
            _ => (Accent, Panel)
        };

        var fraction = assessed && !preview && band.Actual is double actual && band.Target is > 0
            ? actual / band.Target.Value : (double?)null;
        var range = MetricRange(band, unit);
        var remaining = band.Actual is double eaten && band.Target is double target
            ? Math.Max(0, target - eaten) : (double?)null;

        if (primary && !preview)
        {
            return CalorieCard(band, fraction, remaining, range, status, color, tint);
        }

        var layout = new VerticalStackLayout { Spacing = 3 };
        layout.Children.Add(MetricTitle(band.Name, color));
        var value = NutritionControls.Text(MetricAmount(band, unit, preview));
        value.FontAttributes = FontAttributes.Bold;
        value.FontSize = primary ? 23 : 15;
        if (status is not null)
        {
            value.TextColor = color;
        }
        layout.Children.Add(value);

        if (fraction is double fill)
        {
            layout.Children.Add(new NutritionProgress(fill, color));
            layout.Children.Add(Caption($"{fill:P0} \u00b7 {remaining:0.#} {unit} left"));
        }
        AddMetricRange(layout, range, status, color);

        var card = Surface(layout, primary);
        if (status is not null)
        {
            card.BackgroundColor = tint;
            card.Stroke = color;
        }
        return card;
    }

    /// <summary>
    /// Adds the target range and its assessment when a range is available.
    /// </summary>
    /// <param name="layout">The nutrient card content.</param>
    /// <param name="range">The formatted target range.</param>
    /// <param name="status">The optional assessment label.</param>
    /// <param name="color">The foreground for assessed values.</param>
    private static void AddMetricRange(VerticalStackLayout layout, string? range, string? status, Color color)
    {
        if (range is not null)
        {
            var label = Caption(status is null ? $"Range {range}" : $"{range} \u00b7 {status}");
            if (status is not null)
            {
                label.TextColor = color;
            }
            layout.Children.Add(label);
        }
    }

    /// <summary>
    /// Places the daily calorie ring next to its target range and remaining intake.
    /// </summary>
    /// <param name="band">The calculated calorie band.</param>
    /// <param name="fraction">The uncapped percentage of target, when assessed.</param>
    /// <param name="remaining">The nonnegative amount remaining.</param>
    /// <param name="range">The formatted target range.</param>
    /// <param name="status">The displayed assessment.</param>
    /// <param name="color">The status foreground.</param>
    /// <param name="tint">The status background.</param>
    /// <returns>The themed calorie summary.</returns>
    private static View CalorieCard(NutrientBand band, double? fraction, double? remaining, string? range,
        string? status, Color color, Color tint)
    {
        var summary = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        summary.Children.Add(MetricTitle("Daily calories", color, NutritionSymbol.Calories));
        if (fraction is double fill && remaining is double left)
        {
            var remainingValue = Heading($"{left:0.#} kcal");
            remainingValue.TextColor = color;
            summary.Children.Add(remainingValue);
            summary.Children.Add(Caption("Remaining"));
            var ring = new Grid { VerticalOptions = LayoutOptions.Center };
            ring.Add(new NutritionProgress(fill, color, circular: true));
            var percent = Heading(fill.ToString("P0"));
            percent.HorizontalTextAlignment = TextAlignment.Center;
            var numbers = Caption($"{band.Actual:0.#} / {band.Target:0.#}\nkcal");
            numbers.HorizontalTextAlignment = TextAlignment.Center;
            numbers.FontSize = 10;
            ring.Add(new VerticalStackLayout { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
                Children = { percent, numbers } });

            var layout = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12 };
            layout.Add(ring, 0);
            layout.Add(summary, 1);
            AddCalorieStatus(summary, range, status, color);
            var card = Surface(layout);
            card.BackgroundColor = tint;
            card.Stroke = status is null ? Line : color;
            return card;
        }

        summary.Children.Add(NutritionControls.Text(MetricAmount(band, "kcal", false)));
        AddCalorieStatus(summary, range, status, color);
        return Surface(summary);
    }

    /// <summary>
    /// Adds the applicable range and assessment to the calorie summary.
    /// </summary>
    /// <param name="summary">The calorie details layout.</param>
    /// <param name="range">The formatted range, if known.</param>
    /// <param name="status">The displayed assessment, if enabled.</param>
    /// <param name="color">The assessment color.</param>
    private static void AddCalorieStatus(VerticalStackLayout summary, string? range, string? status, Color color)
    {
        if (range is not null)
        {
            summary.Children.Add(Caption($"Target range {range}"));
        }
        if (status is not null)
        {
            var label = Caption(status);
            label.TextColor = color;
            summary.Children.Add(label);
        }
    }

    /// <summary>
    /// Pairs a nutrient label with its state-colored outline icon.
    /// </summary>
    /// <param name="name">The nutrient label.</param>
    /// <param name="color">The icon color.</param>
    /// <param name="symbol">An optional icon override.</param>
    /// <returns>The compact heading row.</returns>
    private static View MetricTitle(string name, Color color, NutritionSymbol? symbol = null)
    {
        var label = Heading(name);
        label.FontSize = 13;
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 5 };
        row.Add(new NutritionIcon(symbol ?? MetricIcon(name), 15, color), 0);
        row.Add(label, 1);
        return row;
    }

    /// <summary>
    /// Formats secondary text in cards.
    /// </summary>
    /// <param name="text">The secondary content.</param>
    /// <returns>The styled caption.</returns>
    private static Label Caption(string text)
    {
        var label = NutritionControls.Text(text, true);
        label.FontSize = 12;
        return label;
    }

    /// <summary>
    /// Selects the outline icon for a nutrient.
    /// </summary>
    /// <param name="name">The nutrient name.</param>
    /// <returns>The metric symbol.</returns>
    private static NutritionSymbol MetricIcon(string name)
    {
        return name switch
        {
            "Calories" => NutritionSymbol.Calories, "Protein" => NutritionSymbol.Protein,
            "Carbohydrates" => NutritionSymbol.Carbs, "Fat" => NutritionSymbol.Fat, _ => NutritionSymbol.Fibre
        };
    }

}
