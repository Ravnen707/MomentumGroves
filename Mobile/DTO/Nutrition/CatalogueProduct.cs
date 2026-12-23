namespace MomentumGroves.Mobile.DTO.Nutrition;

/// <summary>A Web catalogue result with missing provider values preserved.</summary>
public record CatalogueProduct(string Name, string Source, double? Kcal, double? Protein, double? Carbs, double? Fat, double? Fiber);
