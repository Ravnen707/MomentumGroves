using System.Diagnostics;
using System.IO;
using MomentumGroves.BatchManager.Configuration;

namespace MomentumGroves.BatchManager.Services;

internal static class Orchestrator
{
    /// <summary>
    /// Requests cooperative cancellation before applying a bounded Windows process fallback.
    /// </summary>
    internal static async Task<int> RunAsync(string id, string profile, bool check, CancellationToken token)
    {
        var (host, dll, distribution) = Layout.Resolve();
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Layout.Automation,
            ArgumentList =
            {
                "-d", distribution, "--cd", Layout.Automation, "--exec", "/usr/bin/python3", "batch.py",
                "launch", id, profile, check ? "check" : "backup", host, dll
            }
        };
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info)!;
        var finished = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
            process.StandardError.BaseStream.CopyToAsync(Stream.Null), process.WaitForExitAsync());
        try
        {
            await finished.WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                Directory.CreateDirectory(Layout.Logs);
                File.Open(Path.Combine(Layout.Logs, id + ".cancel"), FileMode.OpenOrCreate).Dispose();
                await finished.WaitAsync(TimeSpan.FromSeconds(25));
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            return 76;
        }
        return process.ExitCode;
    }
}
