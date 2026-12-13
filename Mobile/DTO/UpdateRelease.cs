namespace MomentumGroves.Mobile.DTO;

/// <summary>Describes the published Android package advertised by the update feed.</summary>
/// <param name="Version">Display version expected in the APK manifest.</param>
/// <param name="Build">Android version code compared with the installed build.</param>
/// <param name="Size">Expected APK length in bytes.</param>
/// <param name="Released">UTC publication time reported by the server.</param>
/// <param name="Download">Relative APK filename formed from the digest and the .apk extension.</param>
/// <param name="Sha256">Hexadecimal SHA-256 digest used to verify the downloaded bytes.</param>
internal sealed record UpdateRelease(
    string Version,
    int Build,
    long Size,
    DateTimeOffset Released,
    string Download,
    string Sha256);