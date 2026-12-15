namespace MomentumGroves.Models;

internal sealed record WebRelease(Version Version, long AssetId, long Size, string Digest);
