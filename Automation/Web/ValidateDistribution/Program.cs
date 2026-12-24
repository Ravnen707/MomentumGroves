using MomentumGroves.Service;
using System.Security.Cryptography;

namespace MomentumGroves.Automation;

public static class Program
{
    /// <summary>Validates the final ZIP using the installed updater's extraction and inventory rules.</summary>
    /// <param name="args">ZIP path and reserved public release version.</param>
    public static void Main(string[] args)
    {
        if (args.Length != 2 || !WebDistribution.TryReleaseVersion(args[1], out var version))
        {
            throw new InvalidDataException("Invalid production version.");
        }

        using var stream = File.OpenRead(args[0]);
        if (Path.GetFileName(args[0]) != $"MomentumGroves-Web-{version}-win-x64.zip" || stream.Length is <= 0 or > 512L * 1024 * 1024)
        {
            throw new InvalidDataException("Unexpected archive name or size.");
        }

        var staging = Directory.CreateTempSubdirectory();
        try
        {
            WebDistribution.Extract(stream, staging.FullName);
            WebDistribution.Verify(staging.FullName, version);
            stream.Position = 0;
            Console.WriteLine(Convert.ToHexStringLower(SHA256.HashData(stream)));
        }
        finally
        {
            staging.Delete(true);
        }
    }
}
