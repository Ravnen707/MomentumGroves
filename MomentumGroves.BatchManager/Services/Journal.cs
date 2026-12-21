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
    internal void RecordLaunchFailure(string profile, DateTimeOffset start, int code, string message, string action)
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
        var entry = new Entry(id, profile, "controller", "Failed", code, message, start, end, (end - start).TotalSeconds);
        using var output = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        if (action != "backup")
        {
            var launch = new Entry(id, profile, "controller", "Running", null, action, start);
            output.WriteLine(JsonSerializer.Serialize(launch, Options));
        }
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
            .Select(line => JsonSerializer.Deserialize<Entry>(line, Options)!).Where(item => item.Run == id).ToArray();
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
        if (!Directory.Exists(Layout.Logs))
        {
            return [];
        }
        var result = new List<SavedRun>();
        foreach (var file in new DirectoryInfo(Layout.Logs).EnumerateFiles("*.batch.jsonl")
                     .OrderByDescending(file => file.LastWriteTimeUtc))
        {
            string key = file.Name.Split('.')[0];
            if (!Guid.TryParseExact(key, "N", out _))
            {
                continue;
            }
            try
            {
                var events = new Journal(key).Read();
                if (events.Length == 0 || events[0].Profile != profile || Workflow.HistoryKey(events[0].Detail) != action)
                {
                    continue;
                }
                result.Add(DescribeRun(key, events));
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                // An unreadable journal cannot safely be attributed to this workflow.
                continue;
            }
        }
        return result.ToArray();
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
            "health" => "Health",
            "integrity" => "Integrity",
            "export" => "Export",
            "check" => "Check integrity",
            "backup" => "Run",
            _ => events.Any(e => e.Job == "history") ? "Check integrity" : "Run"
        };
        return new SavedRun(key, $"{events[0].Started?.ToLocalTime():g}   {action}   {state}   {key[..8]}");
    }
}
