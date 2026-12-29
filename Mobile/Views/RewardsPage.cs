using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public class RewardsPage : ContentPage
{
    private readonly ContentView _points = new();
    private readonly AchievementMonitor _monitor;
    private string? _displayed;

    /// <summary>Shows the points overview and a filterable reward collection.</summary>
    /// <param name="monitor">Live progress while viewing rewards.</param>
    public RewardsPage(AchievementMonitor monitor)
    {
        _monitor = monitor;
        Title = "Rewards";
        ShowPoints("—");
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 14,
                Children =
                {
                    _points,
                    new AchievementCollectionView(isRewards: true)
                }
            }
        };
    }

    /// <summary>Keeps the visible MP total current during foreground reconciliation.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _monitor.Refreshed += UpdateBalance;
    }

    /// <summary>Stops observing updates when another page is visible.</summary>
    protected override void OnDisappearing()
    {
        _monitor.Refreshed -= UpdateBalance;
        base.OnDisappearing();
    }

    /// <summary>Updates the balance from the same confirmed summary as Achievements.</summary>
    /// <param name="summary">Current account progress.</param>
    private void UpdateBalance(AchievementSummary summary)
    {
        ShowPoints($"{summary.Points:N0} MP");
    }

    /// <summary>Mirrors the confirmed points overview without creating a separate reward balance.</summary>
    /// <param name="points">Formatted points for the originating account.</param>
    public void ShowPoints(string points)
    {
        if (_displayed == points)
        {
            return;
        }

        _displayed = points;
        _points.Content = NutritionLayout.Banner("Momentum Points", points, NutritionSymbol.Medal);
    }
}
