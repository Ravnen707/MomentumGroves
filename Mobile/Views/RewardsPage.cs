using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public class RewardsPage : ContentPage
{
    /// <summary>Shows the points overview and a filterable reward collection.</summary>
    public RewardsPage()
    {
        Title = "Rewards";
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 14,
                Children =
                {
                    NutritionLayout.Banner("Momentum Points", "0 points", NutritionSymbol.Medal),
                    new AchievementCollectionView(isRewards: true)
                }
            }
        };
    }
}
