namespace MomentumGroves.Models;

/// <summary>A pending serving definition attached to its source food until the desktop acknowledges it.</summary>
public record ServingRequest(Guid Id, string Name, double Weight);
