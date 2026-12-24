using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Mobile.Models;

public class WeightSnapshot
{
    public Dictionary<string, WeightEntry> History { get; init; } = [];
    public WeightGoals Goals { get; set; } = new();
    public NutritionProfile? Profile { get; init; }
    public string Version { get; set; } = "";
}