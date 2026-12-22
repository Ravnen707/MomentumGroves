using System.Globalization;
using MomentumGroves.Mobile.Data;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionControls
{
    /// <summary>
    /// Builds an action consistent with the app's palette.
    /// </summary>
    /// <param name="title">The action label.</param>
    /// <param name="action">The action to invoke.</param>
    /// <param name="primary">Whether to use the primary accent.</param>
    /// <returns>The configured button.</returns>
    public static Button Action(string title, Func<Task> action, bool primary = false)
    {
        var button = new Button
        {
            Text = title, BackgroundColor = primary ? NutritionLayout.Accent : NutritionLayout.Panel,
            TextColor = primary ? NutritionLayout.Canvas : NutritionLayout.Ink, CornerRadius = 11, FontSize = 13,
            MinimumHeightRequest = 48, LineBreakMode = LineBreakMode.WordWrap, Padding = new Thickness(7, 2),
            BorderColor = primary ? NutritionLayout.Accent : NutritionLayout.Line, BorderWidth = 1
        };
        button.Clicked += async (_, _) => await action();
        return button;
    }

    /// <summary>Creates a large action with an icon above its wrapping label.</summary>
    /// <param name="title">The action label.</param>
    /// <param name="symbol">The action icon.</param>
    /// <param name="action">The callback for the selected action.</param>
    /// <returns>The accessible tile.</returns>
    public static View Tile(string title, NutritionSymbol symbol, Func<Task> action)
    {
        var button = Action(title, action);
        button.TextColor = Colors.Transparent;
        var label = Text(title);
        label.FontAttributes = FontAttributes.Bold;
        label.HorizontalTextAlignment = TextAlignment.Center;
        var face = new VerticalStackLayout
        {
            InputTransparent = true, Padding = 14, Spacing = 8, VerticalOptions = LayoutOptions.Center,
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
        var foreground = button.TextColor;
        var label = Text(button.Text);
        label.TextColor = foreground;
        label.FontSize = button.FontSize;
        label.FontAttributes = FontAttributes.Bold;
        label.VerticalOptions = LayoutOptions.Center;
        button.TextColor = Colors.Transparent;
        var iconColor = button.BackgroundColor == NutritionLayout.Accent ? NutritionLayout.Canvas : NutritionLayout.Accent;
        var overlay = new Grid { InputTransparent = true, ColumnSpacing = navigation ? 10 : 5,
            HorizontalOptions = navigation ? LayoutOptions.Fill : LayoutOptions.Center,
            Padding = navigation ? new Thickness(12, 0) : new Thickness(5, 0) };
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
            overlay.Add(new NutritionIcon(NutritionSymbol.Chevron, 15, foreground), 2);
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
        return new() { Text = text, TextColor = muted ? NutritionLayout.Muted : NutritionLayout.Ink };
    }

    /// <summary>
    /// Builds a field associated with its visible and accessibility label.
    /// </summary>
    /// <param name="label">The field name.</param>
    /// <param name="keyboard">An optional keyboard type.</param>
    /// <returns>The configured entry.</returns>
    public static Entry Field(string label, Keyboard? keyboard = null)
    {
        var entry = new Entry { Placeholder = label, TextColor = NutritionLayout.Ink, Keyboard = keyboard ?? Keyboard.Default };
        SemanticProperties.SetDescription(entry, label);
        return entry;
    }

    /// <summary>
    /// Parses a finite form number using local or invariant decimal separators.
    /// </summary>
    /// <param name="entry">The numeric field.</param>
    /// <param name="optional">Whether an empty field represents an unknown value.</param>
    /// <returns>The entered value or null for an optional empty field.</returns>
    public static double? ReadNumber(Entry entry, bool optional = false)
    {
        if (optional && string.IsNullOrWhiteSpace(entry.Text))
        {
            return null;
        }

        if ((double.TryParse(entry.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
             double.TryParse(entry.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
            double.IsFinite(value))
        {
            return value;
        }

        throw new DataStoreException($"Enter a valid number for {SemanticProperties.GetDescription(entry) ?? entry.Placeholder}.");
    }

    /// <summary>
    /// Keeps transport and unexpected errors free of server details.
    /// </summary>
    /// <param name="error">The operation error.</param>
    /// <returns>A message suitable for an inline status label.</returns>
    public static string Error(Exception error)
    {
        return error is DataStoreException or NutritionConflictException or NutritionConnectionException ? error.Message : "Could not complete the request. Check the connection and try again.";
    }
}
