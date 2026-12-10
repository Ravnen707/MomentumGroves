using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public sealed class HomePage : ContentPage
{
    /// <summary>
    /// Builds the home menu and resolves destinations only when selected.
    /// </summary>
    /// <param name="services">The destination services.</param>
    /// <param name="provider">The active data provider.</param>
    public HomePage(IServiceProvider services, DataProvider provider)
    {
        Title = "Momentum Groves";
        BackgroundColor = Color.FromArgb("#101417");
        var content = new VerticalStackLayout
        {
            Padding = 20,
            Spacing = 8,
            Children =
            {
                new Image
                {
                    Source = "momentum_groves_logo.png",
                    Aspect = Aspect.AspectFit,
                    HeightRequest = 200,
                    HorizontalOptions = LayoutOptions.Fill
                }
            }
        };
        var buttons = new List<Button>();

        List<(string Label, Func<Page> Resolve)> pages =
        [
            ("Training", services.GetRequiredService<OfflineTrainingPage>),
            ("Food", services.GetRequiredService<MainPage>),
            ("Settings", services.GetRequiredService<SettingsMenuPage>)
        ];
        if (provider.IsCloud)
        {
            pages.Insert(2, ("Nutrition", services.GetRequiredService<NutritionPage>));
        }

        foreach (var (label, resolve) in pages)
        {
            var symbol = label switch
            {
                "Training" => NutritionSymbol.Training, "Food" => NutritionSymbol.Food,
                "Nutrition" => NutritionSymbol.Calories, _ => NutritionSymbol.Settings
            };
            var button = new Button
            {
                Text = label, BackgroundColor = NutritionLayout.Panel, TextColor = Colors.White,
                BorderColor = NutritionLayout.Line, BorderWidth = 1, CornerRadius = 13, MinimumHeightRequest = 46,
                FontSize = 15, Padding = new Thickness(8, 3)
            };
            SemanticProperties.SetDescription(button, label);
            buttons.Add(button);
            button.Clicked += async (_, _) =>
            {
                SetEnabled(buttons, false);
                try
                {
                    if (Navigation.NavigationStack.LastOrDefault() == this)
                    {
                        await Navigation.PushAsync(resolve());
                    }
                }
                finally
                {
                    SetEnabled(buttons, true);
                }
            };
            content.Children.Add(NutritionControls.IconButton(button, symbol, navigation: true));
        }

        Content = new ScrollView { Content = content };
    }

    /// <summary>
    /// Enables or disables the destination buttons during navigation.
    /// </summary>
    /// <param name="buttons">The home buttons.</param>
    /// <param name="enabled">Whether taps are accepted.</param>
    private static void SetEnabled(IEnumerable<Button> buttons, bool enabled)
    {
        foreach (var button in buttons)
        {
            button.IsEnabled = enabled;
        }
    }
}