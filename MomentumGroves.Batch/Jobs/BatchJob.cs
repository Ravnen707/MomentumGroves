using MomentumGroves.Batch.Configuration;

namespace MomentumGroves.Batch.Jobs;

internal sealed class BatchJob(string run, string profile, string checkout)
{
    internal string Result { get; private set; } = "Completed";
    internal int Code { get; private set; } = 10;
    internal string Hint { get; private set; } = "Check category setup and path isolation.";

    /// <summary>
    /// Holds the category lease until the controller closes its pipe. Delete-on-close
    /// keeps the reservation active while any admitted Windows job still has a reader.
    /// </summary>
    private async Task HoldAsync(string path, string reservation)
    {
        Code = 75;
        Hint = "Category reservation failed. Check concurrent workflows.";
        using var owner = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
            4096, FileOptions.DeleteOnClose);
        using var writer = new StreamWriter(owner);
        writer.Write(reservation);
        writer.Flush();
        Console.WriteLine("READY");
        Console.Out.Flush();
        await Task.Run(() => Console.ReadLine()).WaitAsync(TimeSpan.FromMinutes(42));
    }

    /// <summary>
    /// Rechecks physical isolation and lease membership independently for every job.
    /// Ansible selects each operation and controls dependency order.
    /// </summary>
    internal async Task ExecuteAsync(string name, string? selection = null)
    {
        bool practice = profile != "live";
        string folder = Store.Category(checkout, practice);
        string registry = Store.Registry(folder, practice);
        var retention = new Retention(folder, registry, run);
        using var guard = new DirectoryGuard();
        // Probes never enter the lease, staging, recovery or publication paths.
        if (name is "probe-paths" or "probe-source" or "probe-input")
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            bool restore = name == "probe-input";
            Hint = "Check SQLite runtime availability.";
            await Snapshot.ConnectAsync(practice: true, token: limit.Token);
            if (name == "probe-source")
            {
                if (!practice)
                {
                    Code = 20;
                    Hint = "Check live credentials, TLS and read access to all snapshot tables.";
                    await Snapshot.ProbeSourceAsync(limit.Token);
                }
                Result = practice ? "Synthetic SQLite provider available." : "Source tables readable.";
                return;
            }

            if (restore && (profile == "fault" || selection == null || !Store.ValidName(selection)))
            {
                Code = 42;
                Hint = "Select a registered backup before validating restore prerequisites.";
                throw new InvalidDataException();
            }
            Hint = "Check NTFS paths, registry and staging permissions.";
            guard.CheckAccess(folder, restore, !restore);
            guard.CheckAccess(registry, restore, !restore);
            guard.CheckAccess(retention.Staging, restore, true, subdirectories: !restore);
            if (File.Exists(Path.Combine(retention.Staging, "workflow.lock")) ||
                File.Exists(Path.Combine(retention.Staging, "operation.lock")))
            {
                Code = 75;
                throw new IOException();
            }
            if (restore)
            {
                Code = 42;
                Hint = "Check access to the selected backup and its publication record.";
                Manifest.ProbeInput(Path.Combine(folder, selection!), Path.Combine(registry, selection + ".published"));
            }
            else if (profile != "fault" && Directory.Exists(registry))
            {
                Hint = "Check access to registered backups required for retention.";
                retention.ProbePublishedInputs(limit.Token);
            }
            Result = restore ? "Selected input and SQLite prerequisites available." : "Storage access checked.";
            return;
        }

        // A verification reservation cannot admit a live connection, recovery or publication.
        bool verification = name is "restore-lease" or "restore-connect" or "select" or "restore";
        string reservation = run + "/" + profile + (verification ? "/restore" : "");
        guard.Pin(folder, !verification);
        guard.Pin(registry, !verification);
        guard.Pin(retention.Staging, !verification);
        string lease = Path.Combine(retention.Staging, "workflow.lock");
        if (name is "lease" or "restore-lease")
        {
            await HoldAsync(lease, reservation);
            return;
        }

        Code = 75;
        Hint = "Missing or conflicting workflow reservation.";
        using var member = new FileStream(lease, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(member);
        if (reader.ReadToEnd() != reservation)
        {
            throw new InvalidDataException();
        }
        using var exclusive = new FileStream(Path.Combine(retention.Staging, "operation.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(29));
        using var watchdog = new Timer(_ => Environment.Exit(76), null, TimeSpan.FromMinutes(30), Timeout.InfiniteTimeSpan);
        string cancel = Path.Combine(checkout, "Automation", "Ansible", "practice", run + ".cancel");
        await using var monitor = new Timer(_ =>
        {
            if (!timeout.IsCancellationRequested && File.Exists(cancel))
            {
                watchdog.Change(TimeSpan.FromSeconds(12), Timeout.InfiniteTimeSpan);
                timeout.Cancel();
            }
        }, null, 0, 500);
        var token = timeout.Token;
        if (File.Exists(cancel))
        {
            throw new OperationCanceledException();
        }
        Code = 10;
        Hint = "Check preflight and interrupted publication records.";
        if (name == "validate")
        {
            guard.Pin(retention.Work, false);
        }
        switch (name)
        {
            case "preflight":
                retention.Recover();
                break;
            case "restore-connect":
                Code = 20;
                Hint = "Check SQLite runtime availability for isolated verification.";
                await Snapshot.ConnectAsync(practice: true, token: token);
                Result = "Private SQLite connection verified.";
                break;
            case "select":
            case "restore":
                Code = 42;
                Hint = "Select an intact registered backup. Check ownership and checksum.";
                if (selection == null || !Store.ValidName(selection) || profile == "fault")
                {
                    throw new InvalidDataException();
                }
                string path = Path.Combine(folder, selection);
                string record = Path.Combine(registry, selection + ".published");
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException();
                }
                using (var locked = File.OpenRead(path))
                {
                    var manifest = Manifest.Verify(path, record, message => Hint = message);
                    Result = "Validated " + selection;
                    if (name == "restore")
                    {
                        Code = 43;
                        Result = Restore.Verify(path, manifest, token, message => Hint = message);
                    }
                }
                break;
            case "connect":
                Code = 20;
                Hint = "Check the Supabase user secret and read permissions.";
                await Snapshot.ConnectAsync(practice, token);
                break;
            case "create":
                Code = 30;
                Hint = "Snapshot creation failed. Check source schema and storage.";
                retention.Begin();
                guard.Pin(retention.Work);
                await Snapshot.CreateAsync(retention.Temp, retention.Record, profile, token);
                break;
            case "validate":
                Code = 40;
                Hint = "Check checksum, schema, source counts and SQLite integrity.";
                Manifest.Verify(retention.Temp, retention.Record);
                File.Move(retention.Record, retention.Seal);
                break;
            case "history":
                Code = 41;
                Hint = retention.ValidateHistory();
                if (Hint.Length != 0)
                {
                    throw new InvalidDataException();
                }
                break;
            case "publish":
                Code = 50;
                Hint = "Publication incomplete. Run preflight recovery before retrying.";
                try
                {
                    using (var work = new DirectoryGuard())
                    {
                        work.Pin(retention.Work, false);
                        retention.Publish(token);
                    }
                    retention.Finish();
                }
                catch when (retention.Published)
                {
                    Code = 51;
                    Hint = "Published. Retention incomplete. Inspect previous files and permissions.";
                    throw;
                }
                break;
            default:
                throw new ArgumentException();
        }
    }
}
