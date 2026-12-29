using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Data.Local;

/// <summary>Device-owned recipes and their servings share one atomic document and identity sequence.</summary>
public class LocalLibrary
{
    public long NextId { get; set; } = 1;
    public List<NutritionRecipe> Recipes { get; set; } = [];
    public List<NutritionServing> Servings { get; set; } = [];
}
