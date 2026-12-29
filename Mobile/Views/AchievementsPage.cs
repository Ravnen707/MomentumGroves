using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public class AchievementsPage : ContentPage
{
    /// <summary>Shows achievement progress and opens the associated rewards on the originating section stack.</summary>
    /// <param name="rewards">The rewards page for this visit.</param>
    public AchievementsPage(RewardsPage rewards)
    {
        Title = "Achievements";
        var open = Action("View rewards", () => HomePage.PushSectionAsync(this, rewards));
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 14,
                Children =
                {
                    NutritionLayout.Banner("Momentum Points", "0 points", NutritionSymbol.Medal),
                    NutritionLayout.Section("Achievements completed", Text("0 of 0"), new ProgressBar()),
                    NutritionLayout.Section("Rewards", Text("0 rewards unlocked", true),
                        IconButton(open, NutritionSymbol.Theme, navigation: true)),
                    new AchievementCollectionView(isRewards: false)
                }
            }
        };
    }
}
