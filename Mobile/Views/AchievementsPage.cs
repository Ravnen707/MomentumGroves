using MomentumGroves.Mobile.Service;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public class AchievementsPage : ContentPage
{
    private readonly AchievementMonitor _monitor;
    private readonly RewardsPage _rewards;
    private readonly ContentView _points = new();
    private readonly Label _count = Text();
    private readonly ProgressBar _completion = new();
    private readonly Label _status = Text(string.Empty, true);
    private readonly RefreshView _refresh = new();
    private readonly AchievementCollectionView _collection;
    private CancellationTokenSource? _loading;
    private AchievementSummary? _displayed;

    /// <summary>Shows reversible progress and opens rewards on the originating stack.</summary>
    /// <param name="rewards">Rewards destination for this visit.</param>
    /// <param name="monitor">Serializes page reads with automatic source updates.</param>
    public AchievementsPage(RewardsPage rewards, AchievementMonitor monitor)
    {
        Title = "Achievements";
        _monitor = monitor;
        _rewards = rewards;
        _collection = new AchievementCollectionView(false, this);
        var open = Action("View rewards", () => HomePage.PushSectionAsync(this, rewards));
        _refresh.Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16, Spacing = 14,
                Children =
                {
                    _points, _status,
                    NutritionLayout.Section("Achievements completed", _count, _completion),
                    NutritionLayout.Section("Rewards", Text("0 rewards unlocked", true),
                        IconButton(open, NutritionSymbol.Theme, navigation: true)),
                    _collection
                }
            }
        };
        _refresh.Refreshing += async (_, _) => await LoadAsync();
        Content = _refresh;
    }

    /// <summary>Subscribes to automatic updates and checks the current account on each visit.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _monitor.Refreshed += ShowSummary;
        await LoadAsync();
    }

    /// <summary>Prevents a late response from populating a page that is no longer visible.</summary>
    protected override void OnDisappearing()
    {
        _monitor.Refreshed -= ShowSummary;
        _loading?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>Shows only confirmed data and offers pull-to-refresh recovery on failure.</summary>
    /// <returns>Completion of reconciliation and any positive notification.</returns>
    private async Task LoadAsync()
    {
        _loading?.Cancel();
        using var request = new CancellationTokenSource();
        _loading = request;
        ShowSummary(null);
        _status.Text = "Checking achievements…";
        try
        {
            await _monitor.RefreshAsync(request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // An obsolete visit must not publish a result or error over a newer visit.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
            {
                _status.Text = $"{Error(exception)} Pull down to retry.";
            }
        }
        finally
        {
            if (_loading == request)
            {
                _loading = null;
                _refresh.IsRefreshing = false;
            }
        }
    }

    /// <summary>Updates overview and cards together so an old account cannot remain visible during a reload.</summary>
    /// <param name="summary">The confirmed account data, or null while loading.</param>
    private void ShowSummary(AchievementSummary? summary)
    {
        if (_displayed != null && summary != null && SameProgress(_displayed, summary))
        {
            return;
        }

        _displayed = summary;
        var points = summary == null ? "—" : $"{summary.Points:N0} MP";
        _points.Content = NutritionLayout.Banner("Momentum Points", points, NutritionSymbol.Medal);
        _status.IsVisible = summary == null;
        _count.Text = summary == null ? "—" : $"{summary.Completed} of {summary.Series.Count}";
        _completion.Progress = summary == null ? 0 : (double)summary.Completed / summary.Series.Count;
        _collection.IsVisible = summary != null;
        _collection.Show(summary);
        _rewards.ShowPoints(points);
    }

    /// <summary>Keeps cards and scroll position intact when a foreground check finds the same measurements.</summary>
    /// <param name="first">Last visible catalogue.</param>
    /// <param name="second">Latest confirmed catalogue in the same display order.</param>
    /// <returns>Whether all counters and applicable final milestones still match.</returns>
    private static bool SameProgress(AchievementSummary first, AchievementSummary second)
    {
        return first.Series.Select(item => (item.Definition.Id, item.Progress, item.Definition.Badges[^1], item.Unavailable))
            .SequenceEqual(second.Series.Select(item =>
                (item.Definition.Id, item.Progress, item.Definition.Badges[^1], item.Unavailable)));
    }
}
