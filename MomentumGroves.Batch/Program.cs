using System.Text.Json;
using MomentumGroves.Batch.Jobs;
using Npgsql;

namespace MomentumGroves.Batch;

internal static class Program
{
    /// <summary>
    /// Converts job results into a bounded diagnostic vocabulary and matching process exit status.
    /// </summary>
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("audit" or "probe-audit" or "health" or "integrity" or "export" or
                "probe-health" or "probe-integrity" or "probe-export" or "probe-paths" or "probe-source" or "probe-input" or
                "lease" or "restore-lease" or "preflight" or "connect" or
                "create" or "validate" or "publish" or "history" or "restore-connect" or "select" or "restore") ||
            args.Length != (args[0] is "probe-input" or "select" or "restore" ? 5 : 4) || !Guid.TryParseExact(args[1], "N", out _) ||
            args[2] is not ("live" or "practice" or "fault") || !Path.IsPathFullyQualified(args[3]))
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
            string reason = error switch
            {
                OperationCanceledException => "Cancelled or timed out.",
                UnauthorizedAccessException => "Access denied. Check Windows folder permissions.",
                PostgresException pg => "PostgreSQL SQLSTATE " + pg.SqlState,
                NpgsqlException => "Check TLS, network and Supabase availability.",
                JsonException => "Check JSON configuration and registry records.",
                Microsoft.Data.Sqlite.SqliteException => "Check SQLite compatibility, available memory and integrity.",
                InvalidDataException when job.Code is >= 60 and <= 64 => "Check operational configuration and input formats.",
                InvalidDataException => "Unsafe path, ownership mismatch or invalid snapshot.",
                IOException io when (io.HResult & 65535) == 112 => "Insufficient disk space.",
                IOException => "Check file locks, available storage and paths.",
                _ => "Check runtime dependencies and configuration."
            };
            if (args[0] is ("health" or "integrity" or "audit" or "probe-audit" or "probe-integrity") &&
                error is PostgresException { SqlState: "40001" or "40P01" or "57P03" })
            {
                return Result(args[0], 65, "Transient database conflict. Retry the read-only inspection.", job.Checks);
            }
            return Result(args[0], error is OperationCanceledException && job.Code != 51 ? 76 : job.Code, job.Hint + " " + reason, job.Checks);
        }
    }

    /// <summary>
    /// Writes only controlled messages. Provider exceptions never enter the journal.
    /// </summary>
    private static int Result(string job, int code, string detail, List<JobCheck>? checks = null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { job, code, detail, checks }));
        return code;
    }
}
