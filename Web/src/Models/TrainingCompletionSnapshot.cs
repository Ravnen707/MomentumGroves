using System.Text.Json.Nodes;

namespace MomentumGroves.Models;

/// <summary>
/// Contains the two training state maps used by the web training page.
/// </summary>
/// <param name="Done">The dated programme completion markers.</param>
/// <param name="History">The history snapshots keyed by dated programme completion.</param>
public sealed record TrainingCompletionSnapshot(JsonObject Done, JsonObject History);
