using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.ViewModels;

[TestFixture]
public class AchievementCollectionViewModelTests
{
    /// <summary>Checks the full ordered grid, initial selection and both collection states for every category.</summary>
    /// <param name="rewards">Whether to open the rewards collection.</param>
    /// <param name="initial">The expected unfiltered or in-progress message.</param>
    /// <param name="unlocked">The expected unlocked message.</param>
    [TestCase(false, "No achievements in progress in this category yet.", "No achievements unlocked in this category yet.")]
    [TestCase(true, "No rewards available in this category yet.", "No rewards unlocked in this category yet.")]
    public void CategoriesRetainTheSelectedView(bool rewards, string initial, string unlocked)
    {
        var model = new AchievementCollectionViewModel(rewards);
        string[] expected = rewards
            ? ["Themes", "Dashboard rings", "App icons", "Badge styles", "Titles", "Celebrations"]
            : ["Training", "Nutrition", "Weight", "Goals"];

        Assert.That(model.IsRewards, Is.EqualTo(rewards));
        Assert.That(model.Categories, Is.EqualTo(expected));
        Assert.That(model.Category, Is.EqualTo(expected[0]));
        Assert.That(model.UnlockedOnly, Is.False);
        Assert.That(model.EmptyMessage, Is.EqualTo(initial));

        foreach (var category in expected)
        {
            model.UnlockedOnly = true;
            model.SelectCategory(category);
            model.SelectCategory(category);
            Assert.That(model.Category, Is.EqualTo(category));
            Assert.That(model.UnlockedOnly, Is.True);
            Assert.That(model.EmptyMessage, Is.EqualTo(unlocked));

            model.UnlockedOnly = false;
            Assert.That(model.Category, Is.EqualTo(category));
            Assert.That(model.EmptyMessage, Is.EqualTo(initial));
        }
    }

    /// <summary>Rejects missing, aggregate and cross-page labels without changing the displayed collection.</summary>
    /// <param name="rewards">Whether to open rewards.</param>
    /// <param name="category">The unsupported category.</param>
    [TestCase(false, "All")]
    [TestCase(false, "Themes")]
    [TestCase(true, "Training")]
    [TestCase(true, "")]
    [TestCase(false, null)]
    public void InvalidCategoryPreservesSelection(bool rewards, string? category)
    {
        var model = new AchievementCollectionViewModel(rewards) { UnlockedOnly = true };
        var selected = rewards ? "Titles" : "Weight";
        model.SelectCategory(selected);

        Assert.Throws<ArgumentOutOfRangeException>(() => model.SelectCategory(category!));
        Assert.That(model.Category, Is.EqualTo(selected));
        Assert.That(model.UnlockedOnly, Is.True);
    }

    /// <summary>Browsing rewards leaves the previous achievement view intact and new visits start independently.</summary>
    [Test]
    public void SeparatePagesKeepIndependentSelections()
    {
        var achievements = new AchievementCollectionViewModel(false) { UnlockedOnly = true };
        achievements.SelectCategory("Goals");
        var rewards = new AchievementCollectionViewModel(true);
        rewards.SelectCategory("Badge styles");

        Assert.That(rewards.UnlockedOnly, Is.False);
        Assert.That(achievements.Category, Is.EqualTo("Goals"));
        Assert.That(achievements.UnlockedOnly, Is.True);
        Assert.That(new AchievementCollectionViewModel(true).Category, Is.EqualTo("Themes"));
    }
}
