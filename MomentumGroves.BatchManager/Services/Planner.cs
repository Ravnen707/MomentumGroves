using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MomentumGroves.Batch.Configuration;
using MomentumGroves.BatchManager.Configuration;
using MomentumGroves.BatchManager.Models;

namespace MomentumGroves.BatchManager.Services;

internal sealed class Planner : IDisposable
{
    private FileStream? lease;
    private string path = "";
    private readonly DateTimeOffset opened = DateTimeOffset.UtcNow;
    internal Plan Current { get; private set; } = new([], []);
    internal bool Available => lease != null;

    /// <summary>
    /// One desktop owns the local plan. Never overwrite malformed state with defaults.
    /// </summary>
    internal Planner()
    {
        try
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                Path.TrimEndingDirectorySeparator(Layout.Checkout).ToUpperInvariant())));
            string folder = Path.Combine(Store.Local, "BatchManager");
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, key + ".json");
            lease = File.Open(Path.Combine(folder, "manager.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                Current = JsonSerializer.Deserialize<Plan>(File.ReadAllText(path)) ?? throw new InvalidDataException();
                Current.Validate();
            }
            catch (FileNotFoundException)
            {
                Current = new([], []);
            }
        }
        catch (Exception)
        {
            Current = new([], []);
            Dispose();
        }
    }

    /// <summary>
    /// Persist a complete validated replacement before making it available for dispatch.
    /// </summary>
    internal void Save(Plan plan)
    {
        if (!Available)
        {
            throw new IOException();
        }
        plan.Validate();
        string temp = path + "." + Guid.NewGuid().ToString("N");
        using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, plan);
            file.Flush(true);
        }
        File.Move(temp, path, true);
        Current = plan;
    }

    /// <summary>
    /// Claim before launch. Skip downtime, late ticks, and other due work during a run.
    /// </summary>
    /// <param name="busy">Whether another operation is active.</param>
    /// <returns>The persisted claim, or null when no action should start.</returns>
    /// <exception cref="IOException">A due change could not be persisted.</exception>
    internal Schedule? Claim(bool busy)
    {
        var now = DateTimeOffset.UtcNow;
        var (rows, claimed, changed) = Current.Advance(opened, now, busy);
        if (!changed)
        {
            return null;
        }

        var previous = Current;
        Save(Current with { Schedules = rows });
        RecordSkipped(previous, rows, claimed, now);
        return claimed;
    }

    /// <summary>
    /// Records missed and overlapping slots only after the plan has been persisted.
    /// </summary>
    /// <param name="previous">State before the clock tick.</param>
    /// <param name="rows">Persisted schedule rows.</param>
    /// <param name="claimed">The row reserved for execution.</param>
    /// <param name="now">Timestamp of the scheduling decision.</param>
    private static void RecordSkipped(Plan previous, Schedule[] rows, Schedule? claimed, DateTimeOffset now)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row != claimed && row != previous.Schedules[i])
            {
                string id = Guid.NewGuid().ToString("N");
                var context = new RunContext(id, "Scheduled", [], null, 0, row.Id);
                new Journal(id).RecordLaunchFailure("live", now, 78,
                    $"{row.Result} · due {Schedule.Local(row.Last)} · no catch-up", row.Action, context, "Blocked");
            }
        }
    }

    /// <summary>
    /// Release ownership when the dashboard closes.
    /// </summary>
    public void Dispose()
    {
        lease?.Dispose();
        lease = null;
    }
}
