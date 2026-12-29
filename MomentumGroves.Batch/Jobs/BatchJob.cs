using MomentumGroves.Batch.Configuration;

namespace MomentumGroves.Batch.Jobs;

internal sealed class BatchJob(string run, string profile, string checkout)
{
    internal string Result { get; private set; } = "Completed";
    internal List<JobCheck> Checks { get; } = [];
    internal int ExitCode { get; private set; }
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
    /// Uses independent read-only sessions and private export staging, outside backup retention.
    /// </summary>
    private async Task OperateAsync(string name, CancellationToken token)
    {
        Code = 60;
        Hint = "Check operational configuration and dependencies.";
        switch (name)
        {
            case "probe-audit":
                Hint = "Check access to the PostgreSQL security catalogs.";
                await SecurityAudit.InspectAsync(checkout, Checks, true, token);
                Result = "Read-only security catalogs available.";
                return;
            case "audit":
                Code = 63;
                Hint = "Security inspection incomplete. Check catalog access.";
                await SecurityAudit.InspectAsync(checkout, Checks, false, token);
                break;
            case "probe-health":
                _ = Store.Load(checkout) ?? throw new InvalidDataException();
                await Snapshot.ConnectAsync(true, token);
                Result = "Diagnostic prerequisites available. Run to assess services and storage.";
                return;
            case "probe-integrity":
                Hint = "Check Supabase credentials, TLS and database access.";
                await LiveData.ProbeAsync(false, token);
                Result = "Read-only connection available.";
                return;
            case "probe-export":
                Hint = "Check ExportRoot, private directory permissions and available space.";
                DataExport.CheckDirectory(checkout);
                Hint = "Check read permissions for exported columns.";
                await LiveData.ProbeAsync(true, token);
                Result = "Export storage and source columns accessible.";
                return;
            case "health":
                Code = 61;
                await Health.InspectAsync(checkout, Checks, token);
                break;
            case "integrity":
                Code = 63;
                Hint = "Integrity inspection incomplete. Check database access.";
                await Integrity.InspectAsync(Checks, token);
                break;
            case "export":
                Code = 64;
                Hint = "Export incomplete. Check private storage, disk space and source access.";
                Result = await DataExport.PublishAsync(checkout, run, Checks, token);
                return;
        }

        token.ThrowIfCancellationRequested();
        SummarizeChecks(name);
    }

    /// <summary>
    /// Combines operational checks into an exit status and assessment.
    /// </summary>
    /// <param name="name">Completed inspection.</param>
    private void SummarizeChecks(string name)
    {
        int failures = Checks.Count(check => check.State is "Failed" or "Violation");
        int incomplete = Checks.Count(check => check.State == "Incomplete");
        int warnings = Checks.Count(check => check.State == "Warning");
        ExitCode = incomplete > 0 ? 63 : failures == 0 ? 0 : name == "health" ? 61 : 62;
        string state = incomplete > 0 ? "Incomplete" : failures > 0 ? "Failed" : warnings > 0 ? "Warning" : "Passed";
        Result = $"{state}. {failures} failed checks, {incomplete} incomplete, {warnings} warnings. See execution log.";
        Checks.Add(new JobCheck("Assessment", state, Result));
    }

    /// <summary>
    /// Rechecks physical isolation and lease membership independently for every job.
    /// Ansible selects each operation and controls dependency order.
    /// </summary>
    /// <param name="name">Validated job name.</param>
    /// <param name="selection">Optional registered snapshot filename.</param>
    /// <returns>The completion of the requested job.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    internal async Task ExecuteAsync(string name, string? selection = null)
    {
        bool owner = name is "lease" or "restore-lease";
        using var timeout = new CancellationTokenSource(owner ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(29));
        using var watchdog = new Timer(_ => Environment.Exit(76), null,
            owner ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(30), Timeout.InfiniteTimeSpan);
        string cancel = Path.Combine(checkout, "Automation", "Ansible", "practice", run + ".cancel");
        await using var monitor = new Timer(_ =>
        {
            if (!owner && !timeout.IsCancellationRequested && File.Exists(cancel))
            {
                watchdog.Change(TimeSpan.FromSeconds(12), Timeout.InfiniteTimeSpan);
                timeout.Cancel();
            }
        }, null, 0, 500);
        var token = timeout.Token;
        if (!owner && File.Exists(cancel))
        {
            throw new OperationCanceledException();
        }
        if (LiveOperations.Contains(name))
        {
            await RunLiveAsync(name, timeout, watchdog);
            return;
        }

        await RunSnapshotJobAsync(name, selection, owner, token);
    }

    private static readonly HashSet<string> LiveOperations = new(StringComparer.Ordinal)
    {
        "audit", "probe-audit", "health", "integrity", "export", "probe-health", "probe-integrity", "probe-export"
    };

    /// <summary>
    /// Checks the live profile and bounds operational probes before provider access.
    /// </summary>
    /// <param name="name">Requested job.</param>
    /// <param name="timeout">Cooperative deadline.</param>
    /// <param name="watchdog">Hard deadline.</param>
    /// <returns>The operational job task.</returns>
    /// <exception cref="InvalidDataException">The profile is not live.</exception>
    private async Task RunLiveAsync(string name, CancellationTokenSource timeout, Timer watchdog)
    {
        if (profile != "live")
        {
            throw new InvalidDataException();
        }
        if (name.StartsWith("probe-", StringComparison.Ordinal))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            watchdog.Change(TimeSpan.FromSeconds(55), Timeout.InfiniteTimeSpan);
        }
        await OperateAsync(name, timeout.Token);
    }

    /// <summary>
    /// Separates read-only probes and reservation owners from protected snapshot work.
    /// </summary>
    /// <param name="name">Requested job.</param>
    /// <param name="selection">Requested snapshot filename.</param>
    /// <param name="owner">Whether this job holds the workflow reservation.</param>
    /// <param name="token">Job cancellation.</param>
    /// <returns>The job task, including reservation lifetime.</returns>
    /// <exception cref="InvalidDataException">The reservation belongs to another operation.</exception>
    private async Task RunSnapshotJobAsync(string name, string? selection, bool owner, CancellationToken token)
    {
        bool practice = profile != "live";
        string folder = Store.Category(checkout, practice);
        string registry = Store.Registry(folder, practice);
        var retention = new Retention(folder, registry, run);
        using var guard = new DirectoryGuard();
        // Probes never enter the lease, staging, recovery or publication paths.
        if (name is "probe-paths" or "probe-source" or "probe-input")
        {
            await ProbeStorageAsync(name, selection, folder, registry, retention, guard);
            return;
        }

        // A verification reservation cannot admit a live connection, recovery or publication.
        bool verification = name is "restore-lease" or "restore-connect" or "select" or "restore";
        string reservation = run + "/" + profile + (verification ? "/restore" : "");
        guard.Pin(folder, !verification);
        guard.Pin(registry, !verification);
        guard.Pin(retention.Staging, !verification);
        string lease = Path.Combine(retention.Staging, "workflow.lock");
        if (owner)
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
        Code = 10;
        Hint = "Check preflight and interrupted publication records.";
        if (name == "validate")
        {
            guard.Pin(retention.Work, false);
        }
        await ExecuteReservedAsync(name, selection, folder, registry, retention, guard, token);
    }

    /// <summary>
    /// Checks storage prerequisites without entering recovery or publication.
    /// </summary>
    /// <param name="name">Requested job.</param>
    /// <param name="selection">Requested snapshot filename.</param>
    /// <param name="folder">Category directory.</param>
    /// <param name="registry">Publication registry.</param>
    /// <param name="retention">Run-specific staging and publication state.</param>
    /// <param name="guard">Directory handles held across the operation.</param>
    /// <returns>The bounded preflight check.</returns>
    private async Task ProbeStorageAsync(string name, string? selection, string folder, string registry,
        Retention retention, DirectoryGuard guard)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        bool restore = name == "probe-input";
        Hint = "Check SQLite runtime availability.";
        await Snapshot.ConnectAsync(practice: true, token: limit.Token);
        if (name == "probe-source")
        {
            await ProbeSourceAsync(limit.Token);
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
    }

    /// <summary>
    /// Checks source access only for a live probe.
    /// </summary>
    /// <param name="token">Job cancellation.</param>
    /// <returns>The provider check.</returns>
    private async Task ProbeSourceAsync(CancellationToken token)
    {
        bool practice = profile != "live";
        if (!practice)
        {
            Code = 20;
            Hint = "Check live credentials, TLS and read access to all snapshot tables.";
            await Snapshot.ProbeSourceAsync(token);
        }
        Result = practice ? "Synthetic SQLite provider available." : "Source tables readable.";
    }

    /// <summary>
    /// Executes one stage with the verified membership and operation locks held.
    /// </summary>
    /// <param name="name">Requested job.</param>
    /// <param name="selection">Requested snapshot filename.</param>
    /// <param name="folder">Category directory.</param>
    /// <param name="registry">Publication registry.</param>
    /// <param name="retention">Run-specific staging and publication state.</param>
    /// <param name="guard">Directory handles held across the operation.</param>
    /// <param name="token">Job cancellation.</param>
    /// <returns>The selected stage task.</returns>
    private async Task ExecuteReservedAsync(string name, string? selection, string folder, string registry,
        Retention retention, DirectoryGuard guard, CancellationToken token)
    {
        bool practice = profile != "live";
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
                VerifySelection(name, selection, folder, registry, token);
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
                Publish(retention, token);
                break;
            default:
                throw new ArgumentException();
        }
    }

    /// <summary>
    /// Locks the selected snapshot and validates its manifest before optional restore verification.
    /// </summary>
    /// <param name="name">Requested job.</param>
    /// <param name="selection">Requested snapshot filename.</param>
    /// <param name="folder">Category directory.</param>
    /// <param name="registry">Publication registry.</param>
    /// <param name="token">Job cancellation.</param>
    /// <exception cref="InvalidDataException">The selected file or profile is unsafe.</exception>
    private void VerifySelection(string name, string? selection, string folder, string registry, CancellationToken token)
    {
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
    }

    /// <summary>
    /// Publishes verified work and distinguishes failed retention after publication.
    /// </summary>
    /// <param name="retention">Run-specific staging and publication state.</param>
    /// <param name="token">Job cancellation.</param>
    private void Publish(Retention retention, CancellationToken token)
    {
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
    }
}
