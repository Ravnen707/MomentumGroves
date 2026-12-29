using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Models.Achievements;

public class AchievementSources
{
    public int Foods { get; init; }
    public int Recipes { get; init; }
    public int Servings { get; init; }
    public Dictionary<DateOnly, double> Weights { get; } = [];
    public double? FinalGoal { get; init; }
    public double? Milestone { get; init; }
    public List<(DateOnly Date, string Programme)> Sessions { get; } = [];
    public Dictionary<DateOnly, List<(bool Drink, Nutrients Values)>> Intake { get; } = [];
    public SortedDictionary<DateOnly, NutritionTarget?> Targets { get; } = [];
    public NutritionTarget? Baseline { get; init; }
    public HashSet<DateOnly> Paused { get; } = [];
    public string[]? DaysOff { get; init; }
    public DateOnly? FiberStart { get; init; }
}
