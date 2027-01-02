using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionLayout
{
    public const int HeaderActionSize = 48;
    public static Thickness SectionPadding => new(14, 12, 14, 0);

    public const string Normal = "BrandColor";
    public const string Accent = "AccentColor";
    public const string Sick = "SickColor";
    public const string Cheat = "CheatColor";
    private const string Christmas = "ChristmasColor";
    private const string NewYear = "NewYearColor";
    public const string Ink = "InkColor";
    public const string Muted = "MutedColor";
    public const string Warning = "WarningColor";
    private const string ZoneWarning = "NutritionZoneWarning";
    private const string ZoneGood = "NutritionZoneGood";
    private const string ZoneOver = "NutritionZoneOver";
    private const string ZonePaused = "NutritionZonePaused";

    /// <summary>Publishes the base palette, then reapplies the current day without changing the canvas.</summary>
    /// <param name="resources">The application's shared resources.</param>
    /// <param name="light">Whether light mode was explicitly selected.</param>
    /// <param name="dayAccent">The active day foreground key.</param>
    public static void ApplyTheme(ResourceDictionary resources, bool light, string dayAccent)
    {
        MainApplication.ApplyPalette(resources, light);
        resources[Muted] = Color.FromArgb(light ? "#50635A" : "#9BA9AC");
        resources["AchievementTrack"] = Color.FromArgb(light ? "#DFE1E4" : "#404349");
        resources[Warning] = Color.FromArgb(light ? "#805215" : "#ECD08C");
        resources["DeleteColor"] = Color.FromArgb("#5A3335");
        resources["DeleteText"] = Colors.White;
        resources["ErrorColor"] = light ? (Color)resources["DeleteColor"] : Color.FromArgb("#F08C88");
        SetFlagResources(resources, Sick, Color.FromArgb("#A8C9E2"), light ? "#176183" : "#4D6C81", light);
        SetFlagResources(resources, Cheat, Color.FromArgb("#F0A43A"), light ? "#924E00" : "#8A6432", light);
        SetFlagResources(resources, Christmas, Color.FromArgb("#84E1AF"), light ? "#126342" : "#498263", light);
        SetFlagResources(resources, NewYear, Color.FromArgb("#F2C94C"), light ? "#76530B" : "#877449", light);
        resources[Christmas + "Tint"] = Color.FromArgb("#23865C");
        resources[NewYear + "Tint"] = Color.FromArgb("#6466B0");
        resources["ChristmasTrim"] = Color.FromArgb(light ? "#A43848" : "#F1969F");
        ApplyDay(resources, light, dayAccent);
    }

    /// <summary>Separates the Web tint from the high-contrast foreground and outline.</summary>
    /// <param name="resources">The shared resource dictionary.</param>
    /// <param name="key">The flag's accent key.</param>
    /// <param name="tint">The Web chart accent.</param>
    /// <param name="outline">The theme-specific border colour.</param>
    /// <param name="light">Whether to use the darker foreground.</param>
    private static void SetFlagResources(ResourceDictionary resources, string key, Color tint, string outline,
        bool light)
    {
        var border = Color.FromArgb(outline);
        resources[key] = light ? border : tint;
        resources[key + "Tint"] = tint;
        resources[key + "Active"] = tint.WithAlpha(.34f);
        resources[key + "Border"] = border;
    }

    /// <summary>Resolves seasonal styling after explicit diary flags.</summary>
    /// <param name="date">Local day shown in the diary.</param>
    /// <param name="sick">The selected date's sick flag.</param>
    /// <param name="cheat">The selected date's cheat flag.</param>
    /// <returns>The foreground key used to resolve the shared day resources.</returns>
    public static string DayAccent(DateOnly date, bool sick, bool cheat)
    {
        if (sick || cheat)
        {
            return sick ? Sick : Cheat;
        }
        return (date.Month, date.Day) switch
        {
            (12, 24) => Christmas,
            (12, 31) or (1, 1) => NewYear,
            _ => Normal
        };
    }

    /// <summary>Publishes concrete colours and brushes under stable keys for existing and newly created controls.</summary>
    /// <param name="resources">The application resource dictionary.</param>
    /// <param name="light">Whether light mode is active.</param>
    /// <param name="key">The confirmed day foreground key.</param>
    public static void ApplyDay(ResourceDictionary resources, bool light, string key)
    {
        var accent = (Color)resources[key];
        SetDaySurfaces(resources, light, key, accent);
        SetProgressResources(resources, key, accent);
    }

    /// <summary>Updates the shared surfaces, outlines and control colours for the selected date.</summary>
    /// <param name="resources">The application resource dictionary.</param>
    /// <param name="light">Whether light mode is active.</param>
    /// <param name="key">The confirmed day foreground key.</param>
    /// <param name="accent">The resolved day foreground.</param>
    private static void SetDaySurfaces(ResourceDictionary resources, bool light, string key, Color accent)
    {
        var normal = key == Normal;
        var tint = normal ? accent : (Color)resources[key + "Tint"];
        var panel = (Color)resources["PanelColor"];
        var line = key switch
        {
            Normal => Color.FromArgb(light ? "#C5D2CB" : "#37474A"),
            Christmas or NewYear => accent.WithAlpha(.52f),
            _ => accent.WithAlpha(.72f)
        };
        var card = normal ? panel : tint.WithAlpha(.20f);
        var button = normal ? (light ? panel : Color.FromArgb("#233631")) : tint.WithAlpha(.24f);
        var highlight = normal ? (light ? accent.WithAlpha(.12f) : Color.FromArgb("#203529")) : tint.WithAlpha(.30f);
        var outline = new SolidColorBrush(line);

        resources[Accent] = accent;
        resources["AccentBrush"] = new SolidColorBrush(accent);
        resources["ButtonColor"] = button;
        resources["CardColor"] = card;
        resources["HighlightColor"] = highlight;
        resources["DividerColor"] = normal ? line : resources[key + "Border"];
        resources["LineColor"] = line;
        resources["LineBrush"] = outline;
        resources["ChevronColor"] = key switch
        {
            Normal => resources[Ink],
            Christmas => resources["ChristmasTrim"],
            _ => accent
        };
        resources["CheckColor"] = normal && !light ? Color.FromArgb("#67C79C") : accent;
        resources["TrainingPanel"] = normal && !light ? Color.FromArgb("#1A2025") : card;
        resources["TrainingLine"] = normal && !light ? new SolidColorBrush(Color.FromArgb("#303A40")) : outline;
    }

    /// <summary>Applies day-specific tracks and Web assessment colours to progress indicators.</summary>
    /// <param name="resources">The application resource dictionary.</param>
    /// <param name="key">The confirmed day foreground key.</param>
    /// <param name="accent">The day colour used for unfilled tracks.</param>
    private static void SetProgressResources(ResourceDictionary resources, string key, Color accent)
    {
        var normal = key == Normal;
        resources["ProgressTrack"] = accent.WithAlpha(normal ? .28f : .45f);
        resources["RingTrack"] = resources["ProgressTrack"];

        // Web nutritionColor overrides the assessed zone on flagged dates, independently of the surface tint.
        var flagged = key switch
        {
            Sick => Color.FromArgb("#8FB4CE"),
            Cheat => Color.FromArgb("#FFA500"),
            _ => null
        };
        resources[ZonePaused] = flagged ?? (normal ? resources[Muted] : accent);
        resources[ZoneWarning] = flagged ?? Color.FromArgb("#F2C94C");
        resources[ZoneGood] = flagged ?? Color.FromArgb("#A6DA7E");
        resources[ZoneOver] = flagged ?? Color.FromArgb("#FF1111");
    }

    /// <summary>Applies action colours independently of the button's layout and click handler.</summary>
    /// <param name="button">The action to theme.</param>
    /// <param name="primary">Whether this is the main action.</param>
    /// <param name="destructive">Whether to retain the delete treatment in all states.</param>
    public static void StyleAction(Button button, bool primary = false, bool destructive = false)
    {
        button.BorderWidth = 1;
        if (destructive)
        {
            button.SetDynamicResource(Button.BackgroundColorProperty, "DeleteColor");
            button.SetDynamicResource(Button.BorderColorProperty, "ErrorColor");
            button.SetDynamicResource(Button.TextColorProperty, "DeleteText");
            return;
        }

        button.SetDynamicResource(Button.BackgroundColorProperty, primary ? Accent : "ButtonColor");
        button.SetDynamicResource(Button.BorderColorProperty, primary ? Accent : "LineColor");
        button.SetDynamicResource(Button.TextColorProperty, primary ? "CanvasColor" : Ink);
    }

    /// <summary>Applies flag styling independently of the day's progress precedence.</summary>
    /// <param name="button">The flag control.</param>
    /// <param name="active">Whether the flag is confirmed.</param>
    /// <param name="accent">The flag resource key.</param>
    public static void Flag(Button button, bool active, string accent)
    {
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, active ? accent + "Active" : "CardColor");
        button.SetDynamicResource(Button.BorderColorProperty, active ? accent : "LineColor");
        button.SetDynamicResource(Button.TextColorProperty, active ? accent : Ink);
    }

    /// <summary>
    /// Creates a navigation stack with theme-aware chrome.
    /// </summary>
    /// <param name="root">The first page in the stack.</param>
    /// <returns>The styled navigation stack.</returns>
    public static NavigationPage Navigation(Page root)
    {
        var navigation = new NavigationPage(root);
        navigation.SetDynamicResource(NavigationPage.BarBackgroundColorProperty, "PanelColor");
        navigation.SetDynamicResource(NavigationPage.BarTextColorProperty, Ink);
        return navigation;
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
        var surface = new Border
        {
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 11 },
            Padding = padding,
            Content = content
        };
        surface.SetDynamicResource(VisualElement.BackgroundColorProperty, highlight ? "HighlightColor" : "CardColor");
        surface.SetDynamicResource(Border.StrokeProperty, highlight ? "AccentBrush" : "LineBrush");
        return surface;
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

    /// <summary>Pairs a compact, outlined measurement with its fixed or selectable unit.</summary>
    /// <param name="amount">The numeric entry.</param>
    /// <param name="unit">The unit label or picker.</param>
    /// <returns>The adjacent controls aligned on the same row.</returns>
    public static Grid Quantity(Entry amount, View unit)
    {
        amount.MinimumHeightRequest = 44;
        var field = Surface(amount, padding: 3);
        field.StrokeThickness = 1.5;
        field.SetDynamicResource(Border.StrokeProperty, "AccentBrush");
        unit.HorizontalOptions = LayoutOptions.Start;
        unit.VerticalOptions = LayoutOptions.Center;
        var row = Row(field, unit);
        row.ColumnDefinitions[0].Width = new GridLength(88);
        row.ColumnSpacing = 4;
        return row;
    }

    /// <summary>Places a search icon and input inside a themed outline.</summary>
    /// <param name="query">The search entry retaining its own event handlers.</param>
    /// <returns>The highlighted search field.</returns>
    public static Border SearchField(Entry query)
    {
        query.MinimumHeightRequest = 44;
        var row = Row(new NutritionIcon(NutritionSymbol.Search, 19), query);
        row.ColumnDefinitions[0].Width = GridLength.Auto;
        return Surface(row, highlight: true, padding: 7);
    }

    /// <summary>Gives the primary action twice the width of the cancellation button.</summary>
    /// <param name="cancel">The action that returns without saving.</param>
    /// <param name="save">The primary submission control.</param>
    /// <returns>The responsive action row.</returns>
    public static Grid FormActions(Button cancel, Button save)
    {
        var row = Row(cancel, save);
        row.ColumnDefinitions[1].Width = new GridLength(2, GridUnitType.Star);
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
        ClearPlaceholder(input);
        var line = InputLine(input, unit);
        var caption = Caption(label);
        var field = Surface(line, padding: 8);
        if (input is Entry or Picker)
        {
            input.MinimumHeightRequest = 44;
            field.Padding = new Thickness(8, 0);
        }

        return new VerticalStackLayout { Spacing = 2, Children = { caption, field } };
    }

    /// <summary>Removes the placeholder when a persistent label identifies the input.</summary>
    /// <param name="input">The native control being labelled.</param>
    private static void ClearPlaceholder(View input)
    {
        if (input is Entry entry)
        {
            entry.Placeholder = null;
        }
        else if (input is Editor editor)
        {
            editor.Placeholder = null;
        }
    }

    /// <summary>Places the optional unit beside the input.</summary>
    /// <param name="input">The native input control.</param>
    /// <param name="unit">The measurement suffix, if present.</param>
    /// <returns>The input row before the border is applied.</returns>
    private static Grid InputLine(View input, string? unit)
    {
        var line = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        line.Add(input, 0);
        if (!string.IsNullOrEmpty(unit))
        {
            var suffix = Caption(unit);
            suffix.VerticalOptions = LayoutOptions.Center;
            line.Add(suffix, 1);
        }

        return line;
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

    /// <summary>Maps the shared assessment to Web zone resources, leaving unavailable values muted.</summary>
    /// <param name="band">The calculated daily assessment.</param>
    /// <param name="fiberKnown">Whether fibre is active and complete.</param>
    /// <returns>The resource for both the numeric value and its progress fill.</returns>
    private static string MetricColor(NutrientBand band, bool fiberKnown)
    {
        if (band.Target is null || (band.Target <= 0 && band.Name != "Carbohydrates") ||
            (band.Name == "Fibre" && !fiberKnown))
        {
            return Muted;
        }

        return band.Assessment switch
        {
            "Low" or "High" => ZoneWarning,
            "In range" => ZoneGood,
            "Above target" => ZoneOver,
            _ => ZonePaused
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

    /// <summary>Formats the intake beside the calculated goal or the one-sided fibre minimum.</summary>
    /// <param name="band">The applicable daily band.</param>
    /// <param name="unit">The measurement unit.</param>
    /// <returns>The compact daily value, preserving unknown intake.</returns>
    private static string MetricAmount(NutrientBand band, string unit)
    {
        var intake = band.Actual is double known ? FormatAmount(known) : "Unknown";
        var minimum = band.Good is null ? band.Low : null;
        if ((minimum ?? band.Target) is not double target)
        {
            return band.Actual is null ? intake : $"{intake} {unit}";
        }

        var prefix = minimum.HasValue ? "≥" : "";
        return $"{intake} / {prefix}{FormatAmount(target)} {unit}";
    }

    /// <summary>Matches Web's one-decimal toFixed rounding followed by en-GB formatting.</summary>
    /// <param name="value">The unrounded stored amount.</param>
    /// <returns>The grouped value without an unnecessary decimal zero.</returns>
    private static string FormatAmount(double value)
    {
        if (NutritionPrecision.DisplayAmount(value) is not double displayed)
        {
            return "Unknown";
        }

        var text = displayed.ToString("N1", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        return text.EndsWith(".0", StringComparison.Ordinal) ? text[..^2] : text;
    }

    /// <summary>
    /// Builds the section heading and descriptive subtitle.
    /// </summary>
    /// <param name="title">The section name.</param>
    /// <param name="description">The section purpose.</param>
    /// <param name="symbol">The section icon.</param>
    /// <param name="trailingAction">Optional action centred beside the title and subtitle.</param>
    /// <returns>The heading group.</returns>
    public static View Banner(string title, string description, NutritionSymbol symbol, View? trailingAction = null)
    {
        var heading = Heading(title);
        heading.FontSize = 26;
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        const int iconSize = 42;
        var subtitle = NutritionControls.Text(description, true);
        var row = new Grid { ColumnSpacing = 12 };
        var leadingWidth = trailingAction == null ? GridLength.Auto : new GridLength(iconSize);
        row.ColumnDefinitions.Add(new ColumnDefinition(leadingWidth));
        row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        row.Add(new NutritionIcon(symbol, iconSize));
        var titles = new VerticalStackLayout { Spacing = 2, Children = { heading, subtitle } };
        row.Add(titles, 1);
        if (trailingAction != null)
        {
            titles.VerticalOptions = LayoutOptions.Center;
            heading.MaxLines = 1;
            heading.LineBreakMode = LineBreakMode.TailTruncation;
            subtitle.FontSize = 13;
            subtitle.MaxLines = 1;
            subtitle.LineBreakMode = LineBreakMode.TailTruncation;
            row.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(HeaderActionSize)));
            row.Add(trailingAction, 2);
        }

        var divider = new BoxView { HeightRequest = 1 };
        divider.SetDynamicResource(BoxView.ColorProperty, "DividerColor");
        return new VerticalStackLayout { Spacing = 14, Children = { row, divider } };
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
        var value = Heading($"{band.Target:0.#} {unit}");
        value.FontSize = primary ? 23 : 15;
        layout.Children.Add(value);
        if (MetricRange(band, unit) is { } range)
        {
            layout.Children.Add(Caption($"Range {range}"));
        }

        return Surface(layout, primary);
    }

    /// <summary>Displays the calorie ring beside four stacked nutrient cards.</summary>
    /// <param name="bands">The five calculated nutrient bands.</param>
    /// <param name="fiberKnown">Whether fibre is active and complete.</param>
    /// <returns>The two-column daily overview.</returns>
    public static View DailySummary(IReadOnlyList<NutrientBand> bands, bool fiberKnown)
    {
        var calories = bands[0];
        var (ring, numbers) = CalorieRing(calories, MetricColor(calories, fiberKnown));
        var nutrients = new VerticalStackLayout { Spacing = 7, VerticalOptions = LayoutOptions.Center };
        foreach (var band in bands.Skip(1))
        {
            nutrients.Children.Add(NutrientCard(band, fiberKnown));
        }

        return new DailyColumns(ring, numbers, nutrients).Host;
    }

    /// <summary>Layers the calorie values over the circular progress track.</summary>
    /// <param name="calories">The daily calorie band.</param>
    /// <param name="color">The resolved calorie assessment resource key.</param>
    /// <returns>The ring and its text block for content measurement.</returns>
    private static (Grid Ring, VerticalStackLayout Numbers) CalorieRing(NutrientBand calories, string color)
    {
        var fraction = Fraction(calories);
        var percent = CalorieLabel(fraction?.ToString("P0") ?? "—", "DailyCaloriePercentage", color);
        SemanticProperties.SetHeadingLevel(percent, SemanticHeadingLevel.Level2);
        var amount = CalorieLabel(MetricAmount(calories, "kcal"), "DailyCalorieAmount", color);
        var numbers = new VerticalStackLayout
        {
            Spacing = 3, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center,
            Children = { percent, amount }
        };
        var ring = new Grid
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { new NutritionProgress(fraction ?? 0, color, circular: true), numbers }
        };
        return (ring, numbers);
    }

    /// <summary>Centres an unwrapped value inside the calorie ring.</summary>
    /// <param name="text">The formatted calorie value or percentage.</param>
    /// <param name="style">The typography resource key.</param>
    /// <param name="color">The assessment resource key.</param>
    /// <returns>The themed single-line label.</returns>
    private static Label CalorieLabel(string text, string style, string color)
    {
        var label = NutritionControls.Text(text);
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, color);
        label.HorizontalTextAlignment = TextAlignment.Center;
        label.LineBreakMode = LineBreakMode.NoWrap;
        return label;
    }

    /// <summary>Builds a daily nutrient card with matching value and progress colours.</summary>
    /// <param name="band">The nutrient intake and target.</param>
    /// <param name="fiberKnown">Whether fibre is active and complete.</param>
    /// <returns>The themed nutrient card.</returns>
    private static Border NutrientCard(NutrientBand band, bool fiberKnown)
    {
        var key = MetricColor(band, fiberKnown);
        var value = NutritionControls.Text(MetricAmount(band, "g"));
        value.SetDynamicResource(VisualElement.StyleProperty, "DailyNutrientValue");
        value.SetDynamicResource(Label.TextColorProperty, key);
        var row = new VerticalStackLayout { Spacing = 5 };
        row.Children.Add(MetricTitle(band.Name, Accent, "DailyNutrientName"));
        row.Children.Add(value);
        row.Children.Add(new NutritionProgress(Fraction(band) ?? 0, key) { HeightRequest = 8 });
        return Surface(row, padding: 10);
    }

    /// <summary>Coordinates measurement and scrolling for one daily overview.</summary>
    private class DailyColumns
    {
        private const double MinimumDiameter = 166;
        private const double CardWidth = 158;
        private const double ColumnGap = 6;
        private readonly Grid _ring;
        private readonly VerticalStackLayout _numbers;

        private readonly Grid _columns = new()
            { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };

        private ScrollView? _overflow;
        public Grid Host { get; }

        /// <summary>Positions the two columns and schedules measurement after layout changes.</summary>
        /// <param name="ring">The circular graphic with centred labels.</param>
        /// <param name="numbers">The unwrapped percentage and calorie values.</param>
        /// <param name="nutrients">The four nutrient cards.</param>
        public DailyColumns(Grid ring, VerticalStackLayout numbers, VerticalStackLayout nutrients)
        {
            _ring = ring;
            _numbers = numbers;
            _ring.WidthRequest = MinimumDiameter;
            _ring.HeightRequest = MinimumDiameter;
            nutrients.WidthRequest = CardWidth;
            _columns.Add(_ring, 0);
            _columns.Add(nutrients, 2);
            Host = new Grid { Children = { _columns } };
            Host.SizeChanged += (_, _) => Host.Dispatcher.Dispatch(Resize);
            _numbers.SizeChanged += (_, _) => Host.Dispatcher.Dispatch(Resize);
            Host.Loaded += (_, _) => Host.Dispatcher.Dispatch(Resize);
        }

        /// <summary>Sizes the ring and enables scrolling only when the two columns cannot fit.</summary>
        private void Resize()
        {
            if (!Host.IsLoaded || Host.Width <= 0)
            {
                return;
            }

            var diameter = RingDiameter();
            _ring.WidthRequest = diameter;
            _ring.HeightRequest = diameter;
            var minimumWidth = diameter + ColumnGap + CardWidth;
            if (minimumWidth > Host.Width)
            {
                EnableScrolling(minimumWidth);
            }
            else
            {
                DisableScrolling();
            }
        }

        /// <summary>Reserves enough room for the diagonal of the measured calorie text block.</summary>
        /// <returns>The ring diameter including stroke and clearance.</returns>
        private double RingDiameter()
        {
            const double preferredMaximum = 264;
            const double clearance = 8;
            const double preferredGap = 58;
            var size = ((IView)_numbers).Measure(double.PositiveInfinity, double.PositiveInfinity);
            var diagonal = Math.Sqrt(size.Width * size.Width + size.Height * size.Height);
            var required = Math.Ceiling((diagonal + 2 * clearance) / NutritionProgress.InnerDiameterRatio);
            var preferred = Math.Min(preferredMaximum, Host.Width - CardWidth - preferredGap);
            return Math.Max(required, Math.Max(MinimumDiameter, preferred));
        }

        /// <summary>Creates or resizes the horizontal viewport for a narrow layout.</summary>
        /// <param name="minimumWidth">The combined width of both columns and their minimum gap.</param>
        private void EnableScrolling(double minimumWidth)
        {
            _columns.WidthRequest = minimumWidth;
            if (_overflow == null)
            {
                Host.Children.Remove(_columns);
                _overflow = new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _columns };
                Host.Children.Add(_overflow);
            }

            _overflow.WidthRequest = Host.Width;
        }

        /// <summary>Restores the flexible centre column when the overview fits again.</summary>
        private void DisableScrolling()
        {
            if (_overflow == null)
            {
                return;
            }

            _overflow.Content = null;
            Host.Children.Remove(_overflow);
            _overflow = null;
            _columns.ClearValue(VisualElement.WidthRequestProperty);
            Host.Children.Add(_columns);
        }
    }

    /// <summary>Calculates display progress without changing assessment eligibility.</summary>
    /// <param name="band">The current nutrient values.</param>
    /// <returns>The uncapped fraction or null if no comparison is possible.</returns>
    private static double? Fraction(NutrientBand band)
    {
        return band.Target is > 0 ? band.Actual / band.Target.Value : null;
    }

    /// <summary>
    /// Pairs a nutrient label with its state-colored outline icon.
    /// </summary>
    /// <param name="name">The nutrient label.</param>
    /// <param name="color">The icon color.</param>
    /// <param name="style">The daily heading style, or null for the existing calculator preview.</param>
    /// <returns>The compact heading row.</returns>
    private static View MetricTitle(string name, string color, string? style = null)
    {
        var label = NutritionControls.Text(name);
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        if (style is null)
        {
            label.FontAttributes = FontAttributes.Bold;
            label.FontSize = 13;
        }
        else
        {
            label.SetDynamicResource(VisualElement.StyleProperty, style);
        }

        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 5 };
        row.Add(new NutritionIcon(MetricIcon(name), 15, color), 0);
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
