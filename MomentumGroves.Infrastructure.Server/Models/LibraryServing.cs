namespace MomentumGroves.Models;

/// <summary>
/// Represents a saved serving and the current availability of its source.
/// </summary>
public sealed record LibraryServing(long Id, string Name, double Weight, long? FoodId, long? RecipeId, string? SourceName, string Unit = "g");
