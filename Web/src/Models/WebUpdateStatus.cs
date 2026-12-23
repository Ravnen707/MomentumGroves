namespace MomentumGroves.Models;

internal sealed record WebUpdateStatus(
    string Current,
    string State,
    string Message,
    string? Available = null,
    int? Progress = null,
    string? Installation = null,
    string? InstallationSeverity = null,
    bool RecoveryRequired = false);