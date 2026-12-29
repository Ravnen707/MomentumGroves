using System.Text.Json;
using MomentumGroves.Batch.Jobs;
using Npgsql;

namespace MomentumGroves.Batch;

internal static class Program
{
    private static readonly HashSet<string> JobsByName = new(StringComparer.Ordinal)
    {
        "audit", "probe-audit", "health", "integrity", "export",
        "probe-health", "probe-integrity", "probe-export", "probe-paths", "probe-source", "probe-input",
        "lease", "restore-lease", "preflight", "connect",
        "create", "validate", "publish", "history", "restore-connect", "select", "restore"
    };

    /// <summary>
    /// Validates the operation and its required arguments before any workspace access.
    /// </summary>
    /// <param name="arguments">Command-line values in controller order.</param>
    /// <returns>Whether the job can be dispatched.</returns>
    private static bool ValidArguments(string[] arguments)
    {
        if (arguments.Length == 0 || !JobsByName.Contains(arguments[0]))
        {
            return false;
        }

        bool needsSelection = arguments[0] is "probe-input" or "select" or "restore";
        return arguments.Length == (needsSelection ? 5 : 4) && Guid.TryParseExact(arguments[1], "N", out _) &&
               arguments[2] is ("live" or "practice" or "fault") && Path.IsPathFullyQualified(arguments[3]);
    }

    /// <summary>
    /// Dispatches a validated job and writes a single sanitized result.
    /// </summary>
    /// <param name="args">Operation, run ID, profile, workspace and optional selection.</param>
    /// <returns>The controller exit code.</returns>
    private static async Task<int> Main(string[] args)
    {
        if (!ValidArguments(args))
        {
            return Result("", 10, "Invalid job, profile, execution ID or workspace.");
        }

        var job = new BatchJob(args[1], args[2], args[3]);
        try
        {
            await job.ExecuteAsync(args[0], args.ElementAtOrDefault(4));
            return Result(args[0], job.ExitCode, job.Result, job.Checks);
        }
        catch (Exception error)
        {
            if (args[0] is ("health" or "integrity" or "audit" or "probe-audit" or "probe-integrity") &&
                error is PostgresException { SqlState: "40001" or "40P01" or "57P03" })
            {
                return Result(args[0], 65, "Transient database conflict. Retry the read-only inspection.", job.Checks);
            }
            return Result(args[0], error is OperationCanceledException && job.Code != 51 ? 76 : job.Code, job.Hint + " " + FailureReason(error, job.Code), job.Checks);
        }
    }

    /// <summary>
    /// Classifies failures without exposing provider messages or sensitive paths.
    /// </summary>
    /// <param name="error">Failure raised during execution.</param>
    /// <param name="stageCode">Job stage at the point of failure.</param>
    /// <returns>A safe recovery hint.</returns>
    private static string FailureReason(Exception error, int stageCode)
    {
        return error switch
        {
            OperationCanceledException => "Cancelled or timed out.",
            UnauthorizedAccessException => "Access denied. Check Windows folder permissions.",
            PostgresException pg => "PostgreSQL SQLSTATE " + pg.SqlState,
            NpgsqlException => "Check TLS, network and Supabase availability.",
            JsonException => "Check JSON configuration and registry records.",
            Microsoft.Data.Sqlite.SqliteException => "Check SQLite compatibility, available memory and integrity.",
            InvalidDataException when stageCode is >= 60 and <= 64 => "Check operational configuration and input formats.",
            InvalidDataException => "Unsafe path, ownership mismatch or invalid snapshot.",
            IOException io when (io.HResult & 65535) == 112 => "Insufficient disk space.",
            IOException => "Check file locks, available storage and paths.",
            _ => "Check runtime dependencies and configuration."
        };
    }

    /// <summary>
    /// Writes the structured result to the controller.
    /// </summary>
    /// <param name="job">Dispatched operation.</param>
    /// <param name="code">Process exit code.</param>
    /// <param name="detail">Sanitized outcome.</param>
    /// <param name="checks">Optional structured checks.</param>
    /// <returns>The reported exit code.</returns>
    private static int Result(string job, int code, string detail, List<JobCheck>? checks = null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { job, code, detail, checks }));
        return code;
    }
}
