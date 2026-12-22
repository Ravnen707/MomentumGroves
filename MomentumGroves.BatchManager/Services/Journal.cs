using System.IO;
using System.Text;
using System.Text.Json;
using MomentumGroves.BatchManager.Configuration;
using MomentumGroves.BatchManager.Models;

namespace MomentumGroves.BatchManager.Services;

internal sealed class Journal(string id, bool transient = false)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private long offset;
    private readonly System.Collections.Concurrent.ConcurrentQueue<Entry> pending = new();
    internal bool Transient => transient;

    /// <summary>
    /// Accepts only structured validation events for this run from the controller pipe.
    /// </summary>
    internal async Task ReceiveAsync(StreamReader stream, string profile)
    {
        while (await stream.ReadLineAsync() is { } line)
        {
            if (!line.StartsWith("MG_EVENT ", StringComparison.Ordinal))
            {
                continue;
            }
            var entry = JsonSerializer.Deserialize<Entry>(line[9..], Options);
            if (entry == null || entry.Run != id || entry.Profile != profile)
            {
                throw new InvalidDataException();
            }
            pending.Enqueue(entry);
        }
    }

    /// <summary>
    /// Records Windows launch failures only when the controller never created a journal.
    /// </summary>
    internal void RecordLaunchFailure(string profile, DateTimeOffset start, int code, string message, string action,
        RunContext? context = null, string state = "Failed")
    {
        if (Transient)
        {
            return;
        }
        Directory.CreateDirectory(Layout.Logs);
        string path = Path.Combine(Layout.Logs, id + ".batch.jsonl");
        if (File.Exists(path))
        {
            return;
        }
        var end = DateTimeOffset.UtcNow;
        var entry = new Entry(id, profile, "controller", state, code, message, start, end, (end - start).TotalSeconds, Context: context);
        using var output = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        var launch = new Entry(id, profile, "controller", "Running", null, action, start, Context: context);
        output.WriteLine(JsonSerializer.Serialize(launch, Options));
        output.WriteLine(JsonSerializer.Serialize(entry, Options));
    }

    /// <summary>
    /// Consumes complete UTF-8 lines once and retries an unfinished last line on the next poll.
    /// </summary>
    internal Entry[] Read()
    {
        if (Transient)
        {
            var entries = new List<Entry>();
            while (pending.TryDequeue(out var entry))
            {
                entries.Add(entry);
            }
            return entries.ToArray();
        }
        if (!Guid.TryParseExact(id, "N", out _))
        {
            throw new InvalidDataException();
        }
        string path = Path.Combine(Layout.Logs, id + ".batch.jsonl");
        if (!File.Exists(path))
        {
            return [];
        }
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Position = offset;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        int length = Array.LastIndexOf(bytes, (byte)'\n') + 1;
        var result = Encoding.UTF8.GetString(bytes, 0, length).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<Entry>(line, Options) ?? throw new JsonException()).ToArray();
        if (result.Any(item => item.Run != id))
        {
            throw new JsonException();
        }
        offset += length;
        return result;
    }

    /// <summary>
    /// Lists saved runs newest first and distinguishes missing completion records.
    /// </summary>
    /// <param name="profile">The workflow profile to include.</param>
    /// <param name="action">The action identifying the selected workflow.</param>
    /// <returns>Readable run summaries for this profile in reverse modification order.</returns>
    internal static SavedRun[] List(string profile, string action)
    {
        return ReadRuns(profile, action).Select(row => row.Run).ToArray();
    }

    /// <summary>
    /// Share the same integrity and warning classification between history and the overview.
    /// </summary>
    private static IEnumerable<(string Profile, SavedRun Run, DateTimeOffset? Ended)> ReadRuns(string? profile = null, string? action = null)
    {
        if (!Directory.Exists(Layout.Logs))
        {
            yield break;
        }
        foreach (var file in new DirectoryInfo(Layout.Logs).EnumerateFiles("*.batch.jsonl")
                     .OrderByDescending(file => file.LastWriteTimeUtc))
        {
            string key = file.Name.Split('.')[0];
            if (!Guid.TryParseExact(key, "N", out _))
            {
                continue;
            }
            Entry[] events;
            SavedRun run;
            try
            {
                events = new Journal(key).Read();
                if (events.Length == 0 || (profile != null && events[0].Profile != profile) ||
                    (action != null && Workflow.HistoryKey(events[0].Detail) != action) || events.Any(e => e.Profile != events[0].Profile))
                {
                    continue;
                }
                if (events.Any(e => e.Checks?.Any(c => c == null) == true))
                {
                    continue;
                }
                run = DescribeRun(key, events);
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                // An unreadable journal cannot safely be attributed to this workflow.
                continue;
            }
            yield return (events[0].Profile, run, events.LastOrDefault(e => e.Job == "controller")?.Ended);
        }
    }

    /// <summary>
    /// Retain only the validation outcome. The probe stream and selected backup stay transient.
    /// </summary>
    internal void SaveValidation(ActionResult result)
    {
        if (!Transient || !Guid.TryParseExact(id, "N", out _) || !result.IsFinal ||
            !Workflow.Catalog.Any(w => w.Profile == result.Profile && w.ProbeAction == result.Action))
        {
            throw new InvalidDataException();
        }
        Directory.CreateDirectory(Layout.Logs);
        string path = Path.Combine(Layout.Logs, id + ".validation.json");
        using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, result, Options);
    }

    /// <summary>
    /// Use explicit actions and completion times. Backup integrity checks and embedded probes
    /// are separate from Run and Validate, even when they share the same profile.
    /// </summary>
    internal static ActionResult[] LatestActions()
    {
        var latest = new Dictionary<(string, string), ActionResult>();
        foreach (var (profile, run, ended) in ReadRuns())
        {
            if (ended is not { } time || !Workflow.Catalog.Any(w => w.Profile == profile &&
                    (w.RunAction == run.Action || w.ProbeAction == run.Action)))
            {
                continue;
            }
            var result = new ActionResult(profile, run.Action, run.State, time);
            if (result.IsFinal && (!latest.TryGetValue((profile, run.Action), out var prior) || time > prior.Ended))
            {
                latest[(profile, run.Action)] = result;
            }
        }
        if (Directory.Exists(Layout.Logs))
        {
            foreach (string path in Directory.EnumerateFiles(Layout.Logs, "*.validation.json"))
            {
                if (!Guid.TryParseExact(Path.GetFileName(path).Split('.')[0], "N", out _))
                {
                    continue;
                }
                try
                {
                    var result = JsonSerializer.Deserialize<ActionResult>(File.ReadAllText(path), Options);
                    if (result is { IsFinal: true } && result.Ended != default &&
                        Workflow.Catalog.Any(w => w.Profile == result.Profile && w.ProbeAction == result.Action) &&
                        (!latest.TryGetValue((result.Profile, result.Action), out var prior) || result.Ended > prior.Ended))
                    {
                        latest[(result.Profile, result.Action)] = result;
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    // Ignore incomplete or unreadable receipts without losing other actions.
                }
            }
        }
        return latest.Values.ToArray();
    }

    /// <summary>
    /// Formats a nonempty journal using its controller outcome and recorded or inferred action.
    /// </summary>
    /// <param name="key">The validated run identifier.</param>
    /// <param name="events">The matching journal entries in recording order.</param>
    /// <returns>The run summary for the history list.</returns>
    private static SavedRun DescribeRun(string key, Entry[] events)
    {
        string state = events.LastOrDefault(e => e.Job == "controller" && e.Ended != null)?.DisplayState
            ?? "Active or interrupted";
        if (state == "Successful" && !Workflow.Succeeded(events))
        {
            state = "Failed";
        }
        if (state == "Successful" && events.Any(e => e.Checks?.Any(c => c.State == "Warning") == true))
        {
            state = "Warnings";
        }
        string action = events[0].Detail switch
        {
            "restore" => "Verify restore",
            "audit" => "Security audit",
            "health" => "Health",
            "integrity" => "Integrity",
            "export" => "Export",
            "check" => "Check integrity",
            "backup" => "Run",
            _ => events.Any(e => e.Job == "history") ? "Check integrity" : "Run"
        };
        var context = events[0].Context;
        string trigger = context?.Trigger ?? "Manual";
        if (context != null && (!Guid.TryParseExact(context.Chain, "N", out _) ||
            context.Trigger is not ("Manual" or "Scheduled" or "Manual retry") ||
            context.Parents == null || context.Parents.Any(id => !Guid.TryParseExact(id, "N", out _)) ||
            (context.RetryOf != null && !Guid.TryParseExact(context.RetryOf, "N", out _)) ||
            (context.Schedule != null && !Guid.TryParseExact(context.Schedule, "N", out _))))
        {
            throw new JsonException();
        }
        string suffix = context == null ? "" : $" · chain {context.Chain} · attempt {context.Attempt}";
        return new SavedRun(key, $"{events[0].Started?.ToLocalTime():g}   {action}   {state}   {trigger}   {key[..8]}{suffix}",
            state, events[0].Started, trigger, events[0].Detail, context);
    }
}
