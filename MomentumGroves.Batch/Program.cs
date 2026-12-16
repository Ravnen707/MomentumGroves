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
        if (args.Length != 4 || !Guid.TryParseExact(args[1], "N", out _) ||
            args[2] is not ("live" or "practice" or "fault") || !Path.IsPathFullyQualified(args[3]))
        {
            return Result(10, "Invalid profile, execution ID or workspace.");
        }

        var job = new BatchJob(args[1], args[2], args[3]);
        try
        {
            await job.ExecuteAsync(args[0]);
            return Result(0, "Completed");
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
                InvalidDataException => "Unsafe path, ownership mismatch or invalid snapshot.",
                IOException io when (io.HResult & 65535) == 112 => "Insufficient disk space.",
                IOException => "Check file locks, available storage and paths.",
                _ => "Check runtime dependencies and configuration."
            };
            return Result(error is OperationCanceledException && job.Code != 51 ? 76 : job.Code, job.Hint + " " + reason);
        }
    }

    /// <summary>
    /// Writes only controlled messages. Provider exceptions never enter the journal.
    /// </summary>
    private static int Result(int code, string detail)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { code, detail }));
        return code;
    }
}
