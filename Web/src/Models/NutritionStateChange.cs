using System.Text.Json;

namespace MomentumGroves.Models;

/// <summary>
/// Carries the observed and proposed values of one nutrition state document.
/// </summary>
public sealed record NutritionStateChange(JsonElement Original, JsonElement Value);
