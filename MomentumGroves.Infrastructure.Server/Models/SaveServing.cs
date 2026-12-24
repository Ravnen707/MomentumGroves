namespace MomentumGroves.Models;

/// <summary>
/// Describes a fixed-weight serving submitted by the library editor.
/// </summary>
public sealed record SaveServing(string Name, double Weight, long? FoodId, long? RecipeId, string Unit = "g");
