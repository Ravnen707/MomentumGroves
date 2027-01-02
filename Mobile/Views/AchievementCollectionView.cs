using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public class AchievementCollectionView : VerticalStackLayout
{
    private readonly AchievementCollectionViewModel _model;
    private readonly List<Button> _categories = [];
    private readonly Label _heading = NutritionLayout.Heading(string.Empty);
    private readonly Label _empty = Text(string.Empty, true);
    private readonly VerticalStackLayout _cards = new() { Spacing = 8 };
    private readonly Page? _owner;

    /// <summary>Builds a two-column category picker and its collection panel.</summary>
    /// <param name="isRewards">Whether to show a reward filter in place of achievement tabs.</param>
    /// <param name="owner">Page presenting achievement badge details.</param>
    public AchievementCollectionView(bool isRewards, Page? owner = null)
    {
        _owner = owner;
        _model = new AchievementCollectionViewModel(isRewards);
        Spacing = 12;
        Children.Add(NutritionLayout.Heading("Categories"));
        Children.Add(CategoryGrid());
        var filters = _model.IsRewards ? RewardFilter() : AchievementTabs();
        Children.Add(NutritionLayout.Section(_heading, filters, _empty, _cards));
        ShowCategory(_model.Category);
    }

    /// <summary>Gives each category half the row width and allows taller rows with larger system fonts.</summary>
    /// <returns>The category buttons in reading order.</returns>
    private Grid CategoryGrid()
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
            ColumnSpacing = 8, RowSpacing = 8
        };
        foreach (var category in _model.Categories)
        {
            var index = _categories.Count;
            if (index % 2 == 0)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            }

            var button = Action(category, () =>
            {
                ShowCategory(category);
                return Task.CompletedTask;
            });
            button.Padding = new Thickness(4, 8);
            button.MinimumHeightRequest = 60;
            button.FontAttributes = FontAttributes.Bold;
            _categories.Add(button);
            grid.Add(button, index % 2, index / 2);
        }

        return grid;
    }

    /// <summary>Updates the selected tile and the collection heading together.</summary>
    /// <param name="category">The selected category label.</param>
    private void ShowCategory(string category)
    {
        _model.SelectCategory(category);
        foreach (var button in _categories)
        {
            MarkSelection(button, button.Text == _model.Category);
        }

        _heading.Text = _model.Category;
        Render();
    }

    /// <summary>Pairs the achievement views with mutually exclusive selection styling.</summary>
    /// <returns>The progress and unlocked controls.</returns>
    private Grid AchievementTabs()
    {
        var progress = new Button { Text = "In progress", MinimumHeightRequest = 48, CornerRadius = 11 };
        var unlocked = new Button { Text = "Unlocked", MinimumHeightRequest = 48, CornerRadius = 11 };
        progress.LineBreakMode = unlocked.LineBreakMode = LineBreakMode.WordWrap;
        progress.Clicked += (_, _) => SelectView(progress, unlocked, false);
        unlocked.Clicked += (_, _) => SelectView(progress, unlocked, true);
        SelectView(progress, unlocked, _model.UnlockedOnly);
        return NutritionLayout.Row(progress, unlocked);
    }

    /// <summary>Changes the visible achievement state and refreshes both tabs.</summary>
    /// <param name="progress">The in-progress control.</param>
    /// <param name="unlocked">The unlocked control.</param>
    /// <param name="showUnlocked">Whether to display unlocked achievements.</param>
    private void SelectView(Button progress, Button unlocked, bool showUnlocked)
    {
        _model.UnlockedOnly = showUnlocked;
        MarkSelection(progress, !showUnlocked);
        MarkSelection(unlocked, showUnlocked);
        Render();
    }

    /// <summary>Replaces all visible achievement data while retaining the category and filter.</summary>
    /// <param name="summary">Committed summary, or null while reloading.</param>
    public void Show(AchievementSummary? summary)
    {
        _model.Summary = summary;
        Render();
    }

    /// <summary>Renders one card per series and shows the empty state only for an empty selection.</summary>
    private void Render()
    {
        _cards.Children.Clear();
        if (_owner != null)
        {
            foreach (var item in _model.Visible)
            {
                _cards.Children.Add(AchievementCard.Create(_owner, item));
            }
        }

        _empty.Text = _model.EmptyMessage;
        _empty.IsVisible = _cards.Children.Count == 0;
        _cards.IsVisible = !_empty.IsVisible;
    }

    /// <summary>Reflects active controls visually and in their spoken descriptions.</summary>
    /// <param name="button">The category or view button.</param>
    /// <param name="selected">Whether the control is active.</param>
    private static void MarkSelection(Button button, bool selected)
    {
        NutritionLayout.StyleAction(button, selected);
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    /// <summary>Restricts the current reward collection to unlocked items when enabled.</summary>
    /// <returns>The labelled reward switch.</returns>
    private Grid RewardFilter()
    {
        const string title = "Unlocked only";
        var label = Text(title);
        label.VerticalOptions = LayoutOptions.Center;
        var filter = new Switch { IsToggled = _model.UnlockedOnly, HorizontalOptions = LayoutOptions.End };
        SemanticProperties.SetDescription(filter, title);
        filter.Toggled += (_, args) =>
        {
            _model.UnlockedOnly = args.Value;
            _empty.Text = _model.EmptyMessage;
        };
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(label);
        row.Add(filter, 1);
        return row;
    }
}
