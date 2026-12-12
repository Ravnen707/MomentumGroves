namespace MomentumGroves.Mobile.DTO;

internal sealed record UpdateRelease(string Version, int Build, long Size, DateTimeOffset Released, string Download, string Sha256);
