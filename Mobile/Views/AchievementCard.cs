using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Core.Achievements.AchievementCatalog;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public static class AchievementCard
{
    /// <summary>Builds a compact, wrapping series with its current tier and retained badges.</summary>
    /// <param name="owner">Page presenting the badge details.</param>
    /// <param name="state">The confirmed series calculation.</param>
    /// <returns>A themed card with a gold outline for category mastery.</returns>
    public static Border Create(Page owner, AchievementState state)
    {
        var series = state.Definition;
        var active = state.Active;
        var amount = Math.Min(state.Progress, active.Threshold);
        var status = state.Completed ? "Completed" : $"Next badge +{active.Points:N0} MP";
        var fill = series.Mastery ? NutritionLayout.Warning : NutritionLayout.Accent;
        var progress = new NutritionProgress((double)(amount / active.Threshold), fill, track: "AchievementTrack");
        var content = new VerticalStackLayout { Spacing = 5, Children = { Heading(state) } };
        var description = series.Id switch
        {
            WeightJourney => "Tracks weight change towards your target weight.",
            MilestoneHunter => "Tracks progress from your starting weight to your final target weight.",
            _ => null
        };
        if (description != null)
        {
            content.Children.Add(Text(description, true));
        }

        content.Children.Add(Text(AchievementText.Detail(state)));
        content.Children.Add(progress);
        content.Children.Add(Text(status, true));
        content.Children.Add(BadgeRow(owner, state));
        if (!series.Mastery)
        {
            return NutritionLayout.Surface(content, padding: 10);
        }

        var card = NutritionLayout.Surface(content, padding: 10);
        card.RemoveDynamicResource(Border.StrokeProperty);
        card.Stroke = new SolidColorBrush(Color.FromArgb("#D2A541"));
        card.StrokeThickness = 2;
        return card;
    }

    /// <summary>Reserves flexible space for the title alongside the icon and earned points.</summary>
    /// <param name="state">Current series.</param>
    /// <returns>Series heading with the category icon or mastery medal.</returns>
    private static Grid Heading(AchievementState state)
    {
        var series = state.Definition;
        var symbol = series.Mastery ? NutritionSymbol.Medal : series.Category switch
        {
            "Training" => NutritionSymbol.Training,
            "Nutrition" => NutritionSymbol.Calories,
            "Weight" => NutritionSymbol.Health,
            _ => NutritionSymbol.Medal
        };
        var title = Text(series.Title);
        title.FontAttributes = FontAttributes.Bold;
        title.FontSize = 16;
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level3);
        var color = series.Mastery ? NutritionLayout.Warning : NutritionLayout.Accent;
        var points = Text($"{state.Points:N0} MP");
        points.SetDynamicResource(Label.TextColorProperty, color);
        points.FontSize = 12;
        points.VerticalOptions = LayoutOptions.Center;
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 6
        };
        row.Add(new NutritionIcon(symbol, 22, color));
        row.Add(title, 1);
        row.Add(points, 2);
        return row;
    }

    /// <summary>Wraps tiers as needed instead of compressing their touch targets.</summary>
    /// <param name="owner">Page presenting badge details.</param>
    /// <param name="state">The achievement and applicable tiers.</param>
    /// <returns>Badge collection in milestone order.</returns>
    private static FlexLayout BadgeRow(Page owner, AchievementState state)
    {
        var row = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var badge in state.Definition.Badges)
        {
            row.Children.Add(Badge(owner, state, badge));
        }

        return row;
    }

    /// <summary>Provides a native tap target and an accessible state for every individual badge.</summary>
    /// <param name="owner">The current page.</param>
    /// <param name="state">The enclosing series.</param>
    /// <param name="badge">Tier to inspect.</param>
    /// <returns>A compact, coloured or subdued medal.</returns>
    private static View Badge(Page owner, AchievementState state, AchievementBadge badge)
    {
        var earned = state.Earned.Contains(badge);
        var status = earned ? "Earned" : "Locked";
        var series = state.Definition;
        var requirement = AchievementText.Milestone(series, badge, true);
        var details = $"{requirement}\n{badge.Points:N0} MP · {status}";
        var color = series.Mastery ? NutritionLayout.Warning : NutritionLayout.Accent;
        var button = new Button
        {
            BackgroundColor = Colors.Transparent, BorderWidth = 0, Padding = 0,
            WidthRequest = 44, HeightRequest = 48
        };
        SemanticProperties.SetDescription(button, $"{series.Title}, {details}");
        button.Clicked += async (_, _) => await owner.DisplayAlert(series.Title, details, "OK");
        var tile = new Grid { MinimumWidthRequest = 44, MinimumHeightRequest = 48 };
        tile.Children.Add(button);
        tile.Children.Add(BadgeFace(series, badge, earned, color));
        FlexLayout.SetShrink(tile, 0);
        return tile;
    }

    /// <summary>Pairs each medal with its tier value without duplicating accessibility announcements.</summary>
    /// <param name="series">Badge family.</param>
    /// <param name="badge">Applicable tier.</param>
    /// <param name="earned">Whether the tier has been reached.</param>
    /// <param name="color">Theme key for the earned medal.</param>
    /// <returns>The input-transparent face of the badge.</returns>
    private static View BadgeFace(AchievementDefinition series, AchievementBadge badge, bool earned, string color)
    {
        var icon = new NutritionIcon(NutritionSymbol.Medal, series.Mastery ? 32 : 25, earned ? color : NutritionLayout.Muted)
        {
            Opacity = earned ? 1 : 0.5
        };
        var label = Text(AchievementText.Milestone(series, badge), !earned);
        label.FontSize = 11;
        label.HorizontalTextAlignment = TextAlignment.Center;
        var face = new VerticalStackLayout
        {
            InputTransparent = true, VerticalOptions = LayoutOptions.Center, Children = { icon, label }
        };
        AutomationProperties.SetExcludedWithChildren(face, true);
        return face;
    }
}
