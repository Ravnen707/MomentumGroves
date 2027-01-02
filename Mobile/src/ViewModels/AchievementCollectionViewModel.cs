using MomentumGroves.Core.Models.Achievements;

namespace MomentumGroves.Mobile.ViewModels;

public class AchievementCollectionViewModel
{
    public bool IsRewards { get; }
    public IReadOnlyList<string> Categories { get; }
    public string Category { get; private set; }
    public bool UnlockedOnly { get; set; }
    public AchievementSummary? Summary { get; set; }
    public IEnumerable<AchievementState> Visible => Summary?.Series.Where(item =>
        item.Definition.Category == Category && item.Completed == UnlockedOnly) ?? [];

    public string EmptyMessage => (IsRewards, UnlockedOnly) switch
    {
        (true, true) => "No rewards unlocked in this category yet.",
        (true, false) => "No rewards available in this category yet.",
        (false, true) => "No achievements unlocked in this category yet.",
        (false, false) => "No achievements in progress in this category yet."
    };

    /// <summary>Starts a page on its first category with the default collection visible.</summary>
    /// <param name="isRewards">Whether the page displays rewards instead of achievement progress.</param>
    public AchievementCollectionViewModel(bool isRewards)
    {
        IsRewards = isRewards;
        Categories = isRewards
            ? ["Themes", "Dashboard rings", "App icons", "Badge styles", "Titles", "Celebrations"]
            : ["Training", "Nutrition", "Weight", "Goals"];
        Category = Categories[0];
    }

    /// <summary>Preserves scroll position when a refresh leaves the displayed series unchanged.</summary>
    /// <param name="first">Last visible catalogue.</param>
    /// <param name="second">Updated catalogue in display order.</param>
    /// <returns>Whether progress, direction, applicable tiers and availability still match.</returns>
    public static bool SameProgress(AchievementSummary first, AchievementSummary second)
    {
        return first.Series.Count == second.Series.Count && first.Series.Zip(second.Series).All(pair =>
            pair.First.Definition.Id == pair.Second.Definition.Id &&
            pair.First.Definition.Unit == pair.Second.Definition.Unit &&
            pair.First.Definition.Badges[^1] == pair.Second.Definition.Badges[^1] &&
            pair.First.Progress == pair.Second.Progress && pair.First.Unavailable == pair.Second.Unavailable);
    }

    /// <summary>Selects a category while retaining the current collection filter.</summary>
    /// <param name="category">A label from this page's category grid.</param>
    /// <exception cref="ArgumentOutOfRangeException">The category does not belong to this page.</exception>
    public void SelectCategory(string category)
    {
        if (!Categories.Contains(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        Category = category;
    }
}
