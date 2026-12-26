using System.Globalization;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Core.Nutrition;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionControls
{
    private static readonly BindableProperty PrimaryProperty =
        BindableProperty.CreateAttached("Primary", typeof(bool), typeof(NutritionControls), false);

    private static readonly BindableProperty MeasurementProperty =
        BindableProperty.CreateAttached("Measurement", typeof(double?), typeof(NutritionControls), null);

    /// <summary>
    /// Builds an action consistent with the app's palette.
    /// </summary>
    /// <param name="title">The action label.</param>
    /// <param name="action">The action to invoke.</param>
    /// <param name="primary">Whether to use the primary accent.</param>
    /// <param name="destructive">Whether the action deletes or discards data.</param>
    /// <returns>The configured button.</returns>
    public static Button Action(string title, Func<Task> action, bool primary = false, bool destructive = false)
    {
        var button = new Button
        {
            Text = title, CornerRadius = 11, FontSize = 13,
            MinimumHeightRequest = 48, LineBreakMode = LineBreakMode.WordWrap, Padding = new Thickness(7, 2)
        };
        button.SetValue(PrimaryProperty, primary);
        NutritionLayout.StyleAction(button, primary, destructive);
        button.Clicked += async (_, _) => await action();
        return button;
    }

    /// <summary>Creates a large action with an icon above its wrapping label.</summary>
    /// <param name="title">The action label.</param>
    /// <param name="symbol">The action icon.</param>
    /// <param name="action">The callback for the selected action.</param>
    /// <param name="compact">Uses narrower side padding in three-column rows.</param>
    /// <returns>The accessible tile.</returns>
    public static View Tile(string title, NutritionSymbol symbol, Func<Task> action, bool compact = false)
    {
        var button = Action(title, action);
        button.RemoveDynamicResource(Button.TextColorProperty);
        button.TextColor = Colors.Transparent;
        var label = Text(title);
        label.FontAttributes = FontAttributes.Bold;
        label.HorizontalTextAlignment = TextAlignment.Center;
        var face = new VerticalStackLayout
        {
            InputTransparent = true, Padding = new Thickness(compact ? 4 : 14, 14), Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children = { new NutritionIcon(symbol, 30), label }
        };
        AutomationProperties.SetExcludedWithChildren(face, true);
        return new Grid { Children = { button, face } };
    }

    /// <summary>
    /// Presents a native button with shared outline iconography and optional navigation alignment.
    /// </summary>
    /// <param name="button">The existing button handling taps and accessibility.</param>
    /// <param name="icon">The decorative outline icon.</param>
    /// <param name="navigation">Whether to left-align the label and add a chevron.</param>
    /// <returns>The decorated native button.</returns>
    public static View IconButton(Button button, NutritionSymbol icon, bool navigation = false)
    {
        var primary = (bool)button.GetValue(PrimaryProperty);
        var foreground = primary ? "CanvasColor" : NutritionLayout.Ink;
        var label = Text(button.Text);
        label.SetDynamicResource(Label.TextColorProperty, foreground);
        label.FontSize = button.FontSize;
        label.FontAttributes = FontAttributes.Bold;
        label.VerticalOptions = LayoutOptions.Center;
        button.RemoveDynamicResource(Button.TextColorProperty);
        button.TextColor = Colors.Transparent;
        var iconColor = primary ? foreground : NutritionLayout.Accent;
        var overlay = new Grid
        {
            InputTransparent = true, ColumnSpacing = navigation ? 10 : 5,
            HorizontalOptions = navigation ? LayoutOptions.Fill : LayoutOptions.Center,
            Padding = navigation ? new Thickness(12, 0) : new Thickness(5, 0)
        };
        overlay.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        overlay.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        overlay.Add(new NutritionIcon(icon, navigation ? 21 : 15, iconColor), 0);
        if (!string.IsNullOrEmpty(button.Text))
        {
            overlay.Add(label, 1);
        }

        if (navigation)
        {
            overlay.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            overlay.Add(new NutritionIcon(NutritionSymbol.Chevron, 15, primary ? foreground : "ChevronColor"), 2);
        }

        AutomationProperties.SetExcludedWithChildren(overlay, true);
        button.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Button.IsEnabled))
            {
                overlay.Opacity = button.IsEnabled ? 1 : .5;
            }
        };
        overlay.Opacity = button.IsEnabled ? 1 : .5;
        return new Grid { Children = { button, overlay } };
    }

    /// <summary>
    /// Builds a readable nutrition label.
    /// </summary>
    /// <param name="text">The displayed content.</param>
    /// <param name="muted">Whether to use secondary text color.</param>
    /// <returns>The configured label.</returns>
    public static Label Text(string text = "", bool muted = false)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(Label.TextColorProperty, muted ? NutritionLayout.Muted : NutritionLayout.Ink);
        return label;
    }

    /// <summary>
    /// Builds a field associated with its visible and accessibility label.
    /// </summary>
    /// <param name="label">The field name.</param>
    /// <param name="keyboard">An optional keyboard type.</param>
    /// <returns>The configured entry.</returns>
    public static Entry Field(string label, Keyboard? keyboard = null)
    {
        var entry = new Entry { Placeholder = label, Keyboard = keyboard ?? Keyboard.Default };
        SemanticProperties.SetDescription(entry, label);
        return entry;
    }

    /// <summary>
    /// Parses a finite form number using local or invariant decimal separators.
    /// </summary>
    /// <param name="entry">The numeric field.</param>
    /// <param name="optional">Whether an empty field represents an unknown value.</param>
    /// <returns>The original measurement, entered value or null for an optional empty field.</returns>
    /// <exception cref="DataStoreException">The field is required but empty, or contains an invalid number.</exception>
    public static double? ReadNumber(Entry entry, bool optional = false)
    {
        if (optional && string.IsNullOrWhiteSpace(entry.Text))
        {
            return null;
        }

        if (TryReadNumber(entry, out var value))
        {
            return value;
        }

        throw new DataStoreException(
            $"Enter a valid number for {SemanticProperties.GetDescription(entry) ?? entry.Placeholder}.");
    }

    /// <summary>Reads unrounded input without accepting thousands separators or nonfinite numbers.</summary>
    /// <param name="entry">The numeric field.</param>
    /// <param name="value">The retained or parsed measurement when successful.</param>
    /// <returns>True when the field contains a finite value.</returns>
    public static bool TryReadNumber(Entry entry, out double value)
    {
        if (OriginalMeasurement(entry) is double original)
        {
            value = original;
            return double.IsFinite(value);
        }

        return (double.TryParse(entry.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                double.TryParse(entry.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out value)) && double.IsFinite(value);
    }

    /// <summary>Formats completed input while keeping invalid text visible for correction.</summary>
    /// <param name="sender">The edited field losing focus.</param>
    /// <param name="args">The focus change notification.</param>
    public static void FormatMeasurement(object? sender, FocusEventArgs args)
    {
        if (sender is not Entry input || OriginalMeasurement(input).HasValue)
        {
            return;
        }

        if (TryReadNumber(input, out var amount) && NutrientValue.IsNonNegative(amount))
        {
            SetMeasurement(input, amount);
        }
    }

    /// <summary>Shows up to two decimals while retaining the source measurement until the user edits it.</summary>
    /// <param name="input">The nutrition field.</param>
    /// <param name="value">The unrounded measurement or null for a blank field.</param>
    public static void SetMeasurement(Entry input, double? value)
    {
        input.TextChanged -= ClearMeasurement;
        input.SetValue(MeasurementProperty, value);
        input.Text = NutritionPrecision.Field(value)?.ToString("0.##", CultureInfo.CurrentCulture) ?? "";
        input.TextChanged += ClearMeasurement;
    }

    /// <summary>Returns the original amount only while its formatted text is unchanged.</summary>
    /// <param name="input">The field being read, possibly during a text change.</param>
    /// <returns>The unrounded source value or null when the field requires parsing.</returns>
    private static double? OriginalMeasurement(Entry input)
    {
        var value = (double?)input.GetValue(MeasurementProperty);
        return value.HasValue && input.Text == NutritionPrecision.Field(value)?.ToString("0.##", CultureInfo.CurrentCulture)
            ? value : null;
    }

    /// <summary>Discards the retained measurement on the first edit, even if the user later restores the text.</summary>
    /// <param name="sender">The edited field.</param>
    /// <param name="args">The text change notification.</param>
    private static void ClearMeasurement(object? sender, TextChangedEventArgs args)
    {
        if (sender is Entry input)
        {
            input.TextChanged -= ClearMeasurement;
            input.ClearValue(MeasurementProperty);
        }
    }

    /// <summary>Updates inline feedback and restores its normal colour after an error clears.</summary>
    /// <param name="label">The status label.</param>
    /// <param name="message">The existing user-facing message.</param>
    /// <param name="color">The resource key for this status.</param>
    public static void SetStatus(Label label, string message, string color = NutritionLayout.Muted)
    {
        label.SetDynamicResource(Label.TextColorProperty, color);
        label.Text = message;
    }

    /// <summary>
    /// Keeps transport and unexpected errors free of server details.
    /// </summary>
    /// <param name="error">The operation error.</param>
    /// <returns>A message suitable for an inline status label.</returns>
    public static string Error(Exception error)
    {
        return error is DataStoreException or NutritionConflictException or NutritionConnectionException
            ? error.Message
            : "Could not complete the request. Check the connection and try again.";
    }
}
