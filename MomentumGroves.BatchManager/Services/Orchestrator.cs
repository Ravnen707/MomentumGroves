using System.Diagnostics;
using System.IO;
using MomentumGroves.BatchManager.Configuration;

namespace MomentumGroves.BatchManager.Services;

internal static class Orchestrator
{
    /// <summary>
    /// Requests cooperative cancellation before applying a bounded Windows process fallback.
    /// </summary>
    /// <param name="id">The controller run identifier.</param>
    /// <param name="profile">The selected backup profile.</param>
    /// <param name="action">The selected Ansible action.</param>
    /// <param name="journal">Receives transient validation events.</param>
    /// <param name="backup">A registered filename for isolated verification.</param>
    /// <param name="token">Cancels launch or requests cooperative shutdown after launch.</param>
    /// <returns>The controller exit code or 76 after cooperative cancellation.</returns>
    internal static async Task<int> RunAsync(string id, string profile, string action, string? backup, Journal journal, CancellationToken token, Models.RunContext? context = null,
        CancellationToken deadline = default)
    {
        var (host, dll, distribution) = Layout.Resolve();
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = journal.Transient,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Layout.Automation,
            ArgumentList =
            {
                "-d", distribution, "--cd", Layout.Automation, "--exec", "/usr/bin/python3", "batch.py",
                "launch", id, profile, action, host, dll
            }
        };
        if (backup != null)
        {
            info.ArgumentList.Add(backup);
        }
        if (context != null)
        {
            info.ArgumentList.Add("-");
            info.ArgumentList.Add(System.Text.Json.JsonSerializer.Serialize(context));
        }
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info)!;
        var finished = DrainControllerAsync(process, journal, profile);
        try
        {
            await finished.WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            await StopControllerAsync(id, process, finished, deadline.IsCancellationRequested);
            return deadline.IsCancellationRequested ? 77 : 76;
        }
        return process.ExitCode;
    }

    /// <summary>
    /// Drains both redirected streams until exit, including while Ansible handles cancellation.
    /// Stopping either reader early could block the controller during cleanup.
    /// </summary>
    /// <param name="process">The running WSL controller.</param>
    /// <param name="journal">Receives validation events without a disk journal.</param>
    /// <param name="profile">The expected event profile.</param>
    /// <returns>Completion of the process and both stream readers.</returns>
    private static Task DrainControllerAsync(Process process, Journal journal, string profile)
    {
        var output = journal.Transient ? journal.ReceiveAsync(process.StandardOutput, profile)
            : process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        return Task.WhenAll(output,
            process.StandardError.BaseStream.CopyToAsync(Stream.Null), process.WaitForExitAsync());
    }

    /// <summary>
    /// Signals the controller and allows its shutdown grace period independently of the cancelled request.
    /// </summary>
    /// <param name="id">The run whose cancellation marker must be created.</param>
    /// <param name="process">The controller to terminate if cooperative shutdown fails.</param>
    /// <param name="finished">The controller exit and stream drain task.</param>
    /// <returns>The bounded shutdown task.</returns>
    private static async Task StopControllerAsync(string id, Process process, Task finished, bool timedOut)
    {
        try
        {
            if (process.StartInfo.RedirectStandardInput)
            {
                await process.StandardInput.WriteLineAsync("cancel");
                await process.StandardInput.FlushAsync();
            }
            else
            {
                Directory.CreateDirectory(Layout.Logs);
                if (timedOut)
                {
                    File.Open(Path.Combine(Layout.Logs, id + ".timeout"), FileMode.OpenOrCreate).Dispose();
                }
                File.Open(Path.Combine(Layout.Logs, id + ".cancel"), FileMode.OpenOrCreate).Dispose();
            }
            await finished.WaitAsync(TimeSpan.FromSeconds(25));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }
}
