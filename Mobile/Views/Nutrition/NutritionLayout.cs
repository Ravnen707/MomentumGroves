using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionLayout
{
    public static bool Light => Application.Current?.RequestedTheme == AppTheme.Light;
    public static readonly Color Canvas = Light ? Color.FromArgb("#F5F8F6") : Color.FromArgb("#0D1315");
    public static readonly Color Accent = Light ? Color.FromArgb("#286E48") : Color.FromArgb("#AEED69");
    public static readonly Color Panel = Light ? Colors.White : Color.FromArgb("#192022");
    public static Color Header => Canvas;
    public static readonly Color Line = Light ? Color.FromArgb("#C5D2CB") : Color.FromArgb("#404B4C");
    public static readonly Color Ink = Light ? Color.FromArgb("#14231D") : Color.FromArgb("#F2F6F4");
    public static readonly Color Muted = Light ? Color.FromArgb("#50635A") : Color.FromArgb("#B3C0BD");
    public static readonly Color Warning = Light ? Color.FromArgb("#805215") : Color.FromArgb("#ECD08C");
    public static readonly Color Sick = Light ? Color.FromArgb("#176183") : Color.FromArgb("#85CFF5");
    public static readonly Color Cheat = Light ? Color.FromArgb("#924E00") : Color.FromArgb("#FFBC54");

    /// <summary>Resolves the neutral or flagged card fill.</summary>
    /// <param name="accent">The selected day's progress colour.</param>
    /// <returns>The card background.</returns>
    public static Color DayBackground(Color accent)
    {
        return accent == Accent ? Panel : accent.WithAlpha(.11f);
    }

    /// <summary>Resolves the neutral or flagged card outline.</summary>
    /// <param name="accent">The selected day's progress colour.</param>
    /// <returns>The card outline colour.</returns>
    public static Color DayBorder(Color accent)
    {
        return accent == Accent ? Line : accent.WithAlpha(.58f);
    }

    /// <summary>
    /// Tints only the dated surface, leaving other application resources unchanged.
    /// </summary>
    /// <param name="surface">The card to update.</param>
    /// <param name="accent">The selected day's progress colour.</param>
    public static void Tint(Border surface, Color accent)
    {
        surface.BackgroundColor = DayBackground(accent);
        surface.Stroke = DayBorder(accent);
    }

    /// <summary>
    /// Creates a navigation stack with theme-aware chrome.
    /// </summary>
    /// <param name="root">The first page in the stack.</param>
    /// <returns>The styled navigation stack.</returns>
    public static NavigationPage Navigation(Page root)
    {
        return new NavigationPage(root) { BarBackgroundColor = Header, BarTextColor = Ink };
    }

    /// <summary>
    /// Wraps content in a rounded surface.
    /// </summary>
    /// <param name="content">The surface content.</param>
    /// <param name="highlight">Whether this is the primary summary.</param>
    /// <param name="padding">Optional padding in device-independent units.</param>
    /// <returns>The themed surface.</returns>
    public static Border Surface(View content, bool highlight = false, double padding = 9)
    {
        return new Border
        {
            BackgroundColor = highlight ? Accent.WithAlpha(.12f) : Panel,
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
    /// Builds the section heading and descriptive subtitle.
    /// </summary>
    /// <param name="title">The section name.</param>
    /// <param name="description">The section purpose.</param>
    /// <param name="symbol">The section icon.</param>
    /// <returns>The heading group.</returns>
    public static View Banner(string title, string description, NutritionSymbol symbol)
    {
        var heading = Heading(title);
        heading.FontSize = 26;
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12 };
        row.Add(new NutritionIcon(symbol, 42));
        row.Add(new VerticalStackLayout { Spacing = 2, Children = { heading, NutritionControls.Text(description, true) } }, 1);
        return new VerticalStackLayout { Spacing = 14, Children = { row, new BoxView { HeightRequest = 1, Color = Line } } };
    }

    /// <summary>Shows a target-only calculator preview.</summary>
    /// <param name="band">The calculated nutrient band.</param>
    /// <returns>The preview card.</returns>
    public static View TargetMetric(NutrientBand band)
    {
        var primary = band.Name == "Calories";
        var unit = primary ? "kcal" : "g";
        var layout = new VerticalStackLayout { Spacing = 3 };
        layout.Children.Add(MetricTitle(band.Name, Accent));
        var value = Heading(MetricAmount(band, unit, true));
        value.FontSize = primary ? 23 : 15;
        layout.Children.Add(value);
        if (MetricRange(band, unit) is { } range)
        {
            layout.Children.Add(Caption($"Range {range}"));
        }
        return Surface(layout, primary);
    }

    /// <summary>Displays the calorie ring beside four non-calorie rows.</summary>
    /// <param name="bands">The five calculated nutrient bands.</param>
    /// <param name="accent">The selected day's colour.</param>
    /// <param name="fiberKnown">Whether fibre progress is reliable.</param>
    /// <returns>The responsive overview.</returns>
    public static View DailySummary(IReadOnlyList<NutrientBand> bands, Color accent, bool fiberKnown)
    {
        var calories = bands[0];
        var fraction = Fraction(calories);
        var ring = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) }, VerticalOptions = LayoutOptions.Center };
        var track = new NutritionProgress(fraction ?? 0, accent, circular: true);
        var percent = Heading(fraction?.ToString("P0") ?? "—");
        percent.FontSize = 22;
        percent.HorizontalTextAlignment = TextAlignment.Center;
        percent.VerticalOptions = LayoutOptions.Center;
        var amount = NutritionControls.Text(MetricAmount(calories, "kcal", false));
        amount.HorizontalTextAlignment = TextAlignment.Center;
        amount.FontSize = 12;
        var numbers = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { percent, amount } };
        ring.Add(track);
        ring.Add(numbers);
        var nutrients = new VerticalStackLayout { Spacing = 7 };
        foreach (var band in bands.Skip(1))
        {
            var name = band.Name == "Carbohydrates" ? "Carbs" : band.Name;
            var row = new VerticalStackLayout { Spacing = 3 };
            row.Children.Add(MetricTitle(name, accent, MetricIcon(band.Name)));
            row.Children.Add(Caption(MetricAmount(band, "g", false)));
            var fill = band.Name == "Fibre" && !fiberKnown ? null : Fraction(band);
            row.Children.Add(new NutritionProgress(fill ?? 0, accent));
            var card = Surface(row, padding: 7);
            Tint(card, accent);
            nutrients.Children.Add(card);
        }
        var grid = new Grid
        {
            ColumnSpacing = 10, RowSpacing = 10,
            ColumnDefinitions = { new(new GridLength(4, GridUnitType.Star)), new(new GridLength(6, GridUnitType.Star)) },
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) }
        };
        grid.Add(ring);
        grid.Add(nutrients, 1);
        grid.SizeChanged += (_, _) =>
        {
            if (grid.Width <= 0)
            {
                return;
            }
            var narrow = grid.Width < 300;
            Grid.SetColumnSpan(ring, narrow ? 2 : 1);
            Grid.SetRow(nutrients, narrow ? 1 : 0);
            Grid.SetColumn(nutrients, narrow ? 0 : 1);
            Grid.SetColumnSpan(nutrients, narrow ? 2 : 1);
            var diameter = Math.Min(190, narrow ? grid.Width : (grid.Width - grid.ColumnSpacing) * .4);
            track.HeightRequest = diameter;
            var innerWidth = diameter * .68;
            var size = ((IView)numbers).Measure(innerWidth, double.PositiveInfinity);
            var fits = size.Height < diameter * .59;
            numbers.MaximumWidthRequest = fits ? innerWidth : double.PositiveInfinity;
            Grid.SetRow(numbers, fits ? 0 : 1);
        };
        return grid;
    }

    /// <summary>Calculates display progress without changing assessment eligibility.</summary>
    /// <param name="band">The current nutrient values.</param>
    /// <returns>The uncapped fraction or null if no comparison is possible.</returns>
    private static double? Fraction(NutrientBand band)
    {
        return band.Target is > 0 ? band.Actual / band.Target.Value : null;
    }

    /// <summary>Exposes ranges, remaining intake and assessments on demand.</summary>
    /// <param name="bands">The calculated nutrient bands.</param>
    /// <param name="effective">The target history label.</param>
    /// <param name="accent">The selected day's colour.</param>
    /// <param name="paused">Whether assessment is paused.</param>
    /// <param name="fiberKnown">Whether fibre can be assessed.</param>
    /// <returns>The expandable details panel.</returns>
    public static View Details(IReadOnlyList<NutrientBand> bands, string effective, Color accent, bool paused, bool fiberKnown)
    {
        var details = new VerticalStackLayout { Spacing = 8 };
        var goals = new VerticalStackLayout { Spacing = 8, Children = { NutritionControls.Text(effective, true) } };
        foreach (var band in bands)
        {
            var unit = band.Name == "Calories" ? "kcal" : "g";
            if (band.Target.HasValue)
            {
                goals.Children.Add(NutritionControls.Text($"{band.Name} · {MetricAmount(band, unit, true)}"));
            }
            var assessed = !paused && (band.Name != "Fibre" || fiberKnown);
            var parts = new List<string>();
            if (MetricRange(band, unit) is { } range)
            {
                parts.Add($"Range {range}");
            }
            if (assessed && MetricStatus(band) is { } status)
            {
                parts.Add(status);
            }
            if (assessed && Fraction(band) is double fill)
            {
                parts.Add($"{fill:P0} · {Math.Max(0, band.Target!.Value - band.Actual!.Value):0.#} {unit} left");
            }
            if (parts.Count > 0)
            {
                details.Children.Add(MetricTitle(band.Name, accent));
                details.Children.Add(NutritionControls.Text(string.Join(" · ", parts)));
            }
        }
        if (details.Children.Count == 0)
        {
            details.Children.Add(NutritionControls.Text(effective, true));
        }
        goals.Children.Add(Caption("Set dated targets in Training → Calculator."));
        return new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Disclosure("Nutritional details", NutritionSymbol.Queue, details, accent),
                Disclosure("Goals", NutritionSymbol.Flag, goals, accent)
            }
        };
    }

    /// <summary>Groups the day's supporting information behind a labelled button.</summary>
    /// <param name="title">The name of the group.</param>
    /// <param name="symbol">The group icon.</param>
    /// <param name="details">The content revealed on tap.</param>
    /// <param name="accent">The selected day's colour.</param>
    /// <returns>The collapsible group.</returns>
    private static View Disclosure(string title, NutritionSymbol symbol, VerticalStackLayout details, Color accent)
    {
        details.IsVisible = false;
        details.Padding = new Thickness(10, 4);
        var toggle = NutritionControls.Action(title, () =>
        {
            details.IsVisible = !details.IsVisible;
            return Task.CompletedTask;
        });
        toggle.BackgroundColor = DayBackground(accent);
        toggle.BorderColor = DayBorder(accent);
        return new VerticalStackLayout { Spacing = 8, Children = { NutritionControls.IconButton(toggle, symbol, true), details } };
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
