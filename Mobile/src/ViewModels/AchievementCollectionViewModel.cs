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
