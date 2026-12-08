namespace MomentumGroves.Models;

/// <summary>
/// Represents the requested completion state for a programme in the selected week.
/// </summary>
/// <param name="ProgrammeId">The existing identifier of the training programme.</param>
/// <param name="Date">The selected local calendar date.</param>
/// <param name="Completed">The desired weekly completion state.</param>
public sealed record TrainingCompletionChange(string? ProgrammeId, DateOnly? Date, bool? Completed);
