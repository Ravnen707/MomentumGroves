using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionLayout;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class DayFlagsDialog : ContentView
{
    private readonly TaskCompletionSource<(bool Sick, bool Cheat)?> _choice = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Builds a themed confirmation dialog showing both observed day flags.
    /// </summary>
    /// <param name="sick">The currently confirmed Sick Day flag.</param>
    /// <param name="cheat">The currently confirmed Cheat Day flag.</param>
    public DayFlagsDialog(bool sick, bool cheat)
    {
        BackgroundColor = Color.FromArgb("#B0000000");
        var sickSwitch = new Switch { IsToggled = sick, OnColor = Accent };
        var cheatSwitch = new Switch { IsToggled = cheat, OnColor = Accent };
        var card = Section("Edit day flags",
            Flag("Sick Day", "Pauses daily target assessment", NutritionSymbol.Health, sickSwitch),
            Flag("Cheat Day", "Highlights intake and keeps it in the balance", NutritionSymbol.Flag, cheatSwitch),
            Row(Action("Cancel", CancelAsync), Action("Save", () =>
            {
                _choice.TrySetResult((sickSwitch.IsToggled, cheatSwitch.IsToggled));
                return Task.CompletedTask;
            }, true)));
        card.Margin = 16;
        card.MaximumWidthRequest = 440;
        card.HorizontalOptions = LayoutOptions.Center;
        card.VerticalOptions = LayoutOptions.Center;
        Content = new ScrollView { Content = card, VerticalOptions = LayoutOptions.Center };
    }

    public Task<(bool Sick, bool Cheat)?> Choice => _choice.Task;

    /// <summary>
    /// Dismisses the dialog without changing a flag.
    /// </summary>
    /// <returns>A completed dismissal task.</returns>
    public Task CancelAsync()
    {
        _choice.TrySetResult(null);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Presents a flag control with its current state and effect.
    /// </summary>
    /// <param name="name">The flag name.</param>
    /// <param name="description">The effect of enabling the flag.</param>
    /// <param name="icon">The flag symbol.</param>
    /// <param name="toggle">The switch holding the draft state.</param>
    /// <returns>The labeled flag row.</returns>
    private static View Flag(string name, string description, NutritionSymbol icon, Switch toggle)
    {
        var state = Text(toggle.IsToggled ? "On" : "Off", true);
        toggle.Toggled += (_, args) => state.Text = args.Value ? "On" : "Off";
        SemanticProperties.SetDescription(toggle, name);
        var layout = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        layout.Add(new VerticalStackLayout { Spacing = 3, Children = { IconHeading(name, icon), Text(description, true), state } }, 0);
        layout.Add(toggle, 1);
        return Surface(layout);
    }
}
