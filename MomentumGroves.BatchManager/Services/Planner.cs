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
    internal Schedule? Claim(bool busy)
    {
        var now = DateTimeOffset.UtcNow;
        Schedule? claimed = null;
        var rows = Current.Schedules.ToArray();
        bool changed = false;
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!row.Enabled || row.Next is not { } due || due > now)
            {
                continue;
            }
            string result = due < opened || now - due >= TimeSpan.FromMinutes(1) ? "Missed" :
                busy || claimed != null ? "Blocked · overlap" : "Claimed · check history if interrupted";
            var next = row.Following(now);
            rows[i] = row with { Next = next, Last = due, Enabled = next != null, Result = result };
            if (result.StartsWith("Claimed", StringComparison.Ordinal))
            {
                claimed = rows[i];
            }
            changed = true;
        }
        if (changed)
        {
            var previous = Current;
            Save(Current with { Schedules = rows });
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
        return claimed;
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
