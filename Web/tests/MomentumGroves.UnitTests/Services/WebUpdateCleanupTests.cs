using System.IO.Compression;
using System.Text;
using MomentumGroves.Service;

namespace MomentumGroves.Tests.Services;

[TestFixture]
public sealed class WebUpdateCleanupTests
{
    private const string Localization = "[LocalizedFileNames]\r\nMomentumGroves.exe=@MomentumGroves,0\r\n";
    private string _root = null!;
    private string _previous = null!;
    private string _worker = null!;
    private string _fingerprint = null!;

    /// <summary>Creates two independent recovery copies with a pinned inventory in temporary storage.</summary>
    [SetUp]
    public void CreateCopies()
    {
        _root = Directory.CreateTempSubdirectory().FullName;
        _previous = Directory.CreateDirectory(Path.Combine(_root, "previous")).FullName;
        _worker = Directory.CreateDirectory(Path.Combine(_root, "worker")).FullName;
        foreach (var copy in new[] { _previous, _worker })
        {
            var executable = Path.Combine(copy, WebDistribution.Executable);
            File.WriteAllText(executable, "original");
            var script = Path.Combine(Directory.CreateDirectory(Path.Combine(copy, "wwwroot", "js")).FullName,
                "app.js");
            File.WriteAllText(script, "script");
            File.WriteAllLines(Path.Combine(copy, WebDistribution.Inventory),
                new[]
                {
                    $"{WebDistribution.Hash(executable)} MomentumGroves.exe",
                    $"{WebDistribution.Hash(script)} wwwroot/js/app.js"
                });
        }

        _fingerprint = WebDistribution.Hash(Path.Combine(_worker, WebDistribution.Inventory));
    }

    /// <summary>Disposes only the temporary fixture owned by this case.</summary>
    [TearDown]
    public void DeleteCopies()
    {
        Directory.Delete(_root, true);
    }

    /// <summary>Explorer localization is ignored only for installed files and never becomes a package name.</summary>
    [Test]
    [NetPlatform("windows")]
    public void InstalledFiles_ExplorerMetadata_ExcludesOnlyVerifiedRecord()
    {
        var path = Path.Combine(_previous, "desktop.ini");
        File.WriteAllText(path, Localization, Encoding.Unicode);
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);

        Assert.That(WebDistribution.InstalledFiles(_previous), Does.Not.Contain(path));
        Assert.That(WebDistribution.Files(_previous), Does.Contain(path));
        Assert.That(WebDistribution.SafeName("desktop.ini"), Is.False);
        WebUpdateCleanup.Retire(_previous, _worker, _fingerprint);
        Assert.That(Directory.Exists(_previous), Is.False);
    }

    /// <summary>Rejects lookalike metadata and extra shell directives.</summary>
    /// <param name="attributes">Whether the record has both Windows shell attributes.</param>
    /// <param name="suffix">Extra content following the localization record.</param>
    [TestCase(false, "")]
    [TestCase(true, "[.ShellClassInfo]\r\nIconResource=other.exe,0")]
    [NetPlatform("windows")]
    public void InstalledFiles_InvalidMetadata_RejectsRecord(bool attributes, string suffix)
    {
        var file = Path.Combine(_previous, "desktop.ini");
        File.WriteAllText(file, Localization + suffix);
        if (attributes)
        {
            File.SetAttributes(file, FileAttributes.Hidden | FileAttributes.System);
        }

        Assert.Throws<InvalidDataException>(() => WebDistribution.InstalledFiles(_previous).ToArray());
    }

    /// <summary>Even genuine shell metadata must never be accepted from a downloaded package.</summary>
    /// <param name="name">Forbidden ZIP entry.</param>
    [TestCase("desktop.ini")]
    [TestCase("wwwroot/js/desktop.ini")]
    [TestCase("unexpected.exe")]
    public void Extract_UnexpectedEntry_RejectsPackage(string name)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(Localization);
        }

        var candidate = Directory.CreateDirectory(Path.Combine(_root, "candidate")).FullName;
        Assert.Throws<InvalidDataException>(() => WebDistribution.Extract(stream, candidate));
        Assert.That(Directory.EnumerateFileSystemEntries(candidate), Is.Empty);
    }

    /// <summary>Reproduces the empty read-only previous directory left by Web 1.1.</summary>
    [Test]
    [NetPlatform("windows")]
    public void Retire_EmptyReadOnlyPrevious_RemovesDirectoryAndPreservesWorker()
    {
        Directory.Delete(_previous, true);
        Directory.CreateDirectory(_previous).Attributes |= FileAttributes.ReadOnly;

        WebUpdateCleanup.Retire(_previous, _worker, _fingerprint);

        Assert.That(Directory.Exists(_previous), Is.False);
        Assert.That(File.Exists(Path.Combine(_worker, WebDistribution.Executable)), Is.True);
    }

    /// <summary>Cleanup can restart after losing either the old inventory or a worker payload file.</summary>
    [Test]
    public void Retire_InterruptedCopies_ResumesAndCanRepeat()
    {
        File.Delete(Path.Combine(_previous, WebDistribution.Inventory));
        File.Delete(Path.Combine(_previous, WebDistribution.Executable));
        WebUpdateCleanup.Retire(_previous, _worker, _fingerprint);
        File.Delete(Path.Combine(_worker, WebDistribution.Executable));
        WebUpdateCleanup.Retire(_worker, _worker, _fingerprint);
        WebUpdateCleanup.Retire(_previous, _worker, _fingerprint);
        WebUpdateCleanup.Retire(_worker, _worker, _fingerprint);

        Assert.That(Directory.EnumerateFileSystemEntries(_root), Is.Empty);
    }

    /// <summary>Rejects altered and unlisted files before deleting any verified sibling.</summary>
    /// <param name="name">Modified executable, unlisted library or unexpected application file.</param>
    [TestCase("MomentumGroves.exe")]
    [TestCase("extra.dll")]
    [TestCase("unexpected.ini")]
    [TestCase("wwwroot/js/desktop.ini")]
    public void Retire_UnexpectedApplicationFile_PreservesBothCopies(string name)
    {
        var file = Path.Combine(_previous, name);
        File.WriteAllText(file, "unexpected");

        Assert.Throws<InvalidDataException>(() => WebUpdateCleanup.Retire(_previous, _worker, _fingerprint));
        Assert.That(File.Exists(file), Is.True);
        Assert.That(File.Exists(Path.Combine(_previous, WebDistribution.Inventory)), Is.True);
        Assert.That(File.Exists(Path.Combine(_worker, WebDistribution.Inventory)), Is.True);
    }

    /// <summary>Partial recovery data cannot be retired until all handshake evidence is present.</summary>
    /// <param name="missing">Signal lost before cleanup could safely resume.</param>
    [TestCase("started")]
    [TestCase("acknowledged")]
    [TestCase("retiring")]
    public void Resume_MissingEvidence_PreservesPartialCopies(string missing)
    {
        File.Delete(Path.Combine(_previous, WebDistribution.Executable));
        foreach (var signal in new[] { "started", "acknowledged", "retiring" })
        {
            if (signal != missing)
            {
                File.WriteAllText(Path.Combine(_root, signal), "");
            }
        }

        Assert.Throws<InvalidDataException>(() => WebUpdateCleanup.Resume(_root, _fingerprint));
        Assert.That(File.Exists(Path.Combine(_previous, WebDistribution.Inventory)), Is.True);
        Assert.That(File.Exists(Path.Combine(_worker, WebDistribution.Executable)), Is.True);
    }

    /// <summary>Resuming a partially retired worker preserves all transaction evidence for finalization.</summary>
    [Test]
    public void Resume_AcknowledgedPartialWorker_PreservesReceipts()
    {
        foreach (var marker in new[] { "installed", "started", "acknowledged", "retiring" })
        {
            File.WriteAllText(Path.Combine(_root, marker), "");
        }

        Directory.Delete(_previous, true);
        File.Delete(Path.Combine(_worker, WebDistribution.Executable));
        WebUpdateCleanup.Resume(_root, _fingerprint);
        WebUpdateCleanup.Resume(_root, _fingerprint);

        Assert.That(Directory.Exists(_worker), Is.False);
        Assert.That(Directory.GetFiles(_root).Select(path => Path.GetFileName(path)),
            Is.EquivalentTo(new[] { "installed", "started", "acknowledged", "retiring" }));
    }

    /// <summary>A prior signal cannot authorize a worker before its own handoff or replacement launch.</summary>
    /// <param name="signal">Unexpected evidence from a different phase.</param>
    [TestCase("armed")]
    [TestCase("started")]
    [TestCase("acknowledged")]
    [TestCase("retiring")]
    public void ValidateBeforeLaunch_StaleSignal_RejectsTransition(string signal)
    {
        var beforeHandoff = signal == "armed";
        var copy = beforeHandoff ? "candidate" : "previous";
        var receipt = beforeHandoff ? null : "receipt";
        if (beforeHandoff)
        {
            Directory.Move(_previous, Path.Combine(_root, copy));
        }
        else
        {
            File.WriteAllText(Path.Combine(_root, "armed"), "");
            File.WriteAllText(Path.Combine(_root, "receipt"), "pinned");
        }

        WebInstaller.ValidateBeforeLaunch(_root, copy, receipt, !beforeHandoff);
        File.WriteAllText(Path.Combine(_root, signal), "");
        Assert.Throws<InvalidDataException>(() =>
            WebInstaller.ValidateBeforeLaunch(_root, copy, receipt, !beforeHandoff));
        Assert.That(File.Exists(Path.Combine(_worker, WebDistribution.Executable)), Is.True);
    }

    /// <summary>Neither receipt takes precedence when both names exist.</summary>
    [Test]
    public void ReceiptPath_ConflictingReceipts_RejectsBoth()
    {
        File.WriteAllText(Path.Combine(_root, "installed"), "legacy");
        File.WriteAllText(Path.Combine(_root, "receipt"), "current");
        Assert.Throws<InvalidDataException>(() => WebInstaller.ReceiptPath(_root));
    }

    /// <summary>Final cleanup can resume after each ordered marker deletion for either receipt format.</summary>
    /// <param name="name">Name published by the installing worker.</param>
    [TestCase("installed")]
    [TestCase("receipt")]
    public void ValidateWorkspace_InterruptedFinalization_AcceptsOrderedRemainder(string name)
    {
        Directory.Delete(_previous, true);
        Directory.Delete(_worker, true);
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, "pinned");
        Assert.That(WebInstaller.ReceiptPath(_root), Is.EqualTo(path));
        string[] markers = ["acknowledged", "started", "retiring"];
        foreach (var marker in markers)
        {
            File.WriteAllText(Path.Combine(_root, marker), "");
        }

        foreach (var marker in markers)
        {
            WebInstaller.ValidateWorkspace(_root);
            File.Delete(Path.Combine(_root, marker));
        }

        WebInstaller.ValidateWorkspace(_root);
    }

    /// <summary>Impossible marker combinations cannot finalize an update or begin retirement.</summary>
    /// <param name="copies">Whether both recovery directories remain.</param>
    /// <param name="signals">Space-separated transaction signals.</param>
    [TestCase(false, "started")]
    [TestCase(false, "acknowledged retiring")]
    [TestCase(false, "armed started acknowledged")]
    [TestCase(true, "armed acknowledged")]
    [TestCase(true, "armed started acknowledged retiring")]
    [TestCase(true, "retiring started")]
    public void ValidateWorkspace_InconsistentSignals_RejectsCleanup(bool copies, string signals)
    {
        if (!copies)
        {
            Directory.Delete(_previous, true);
            Directory.Delete(_worker, true);
        }

        File.WriteAllText(Path.Combine(_root, "receipt"), "pinned");
        foreach (var signal in signals.Split(' '))
        {
            File.WriteAllText(Path.Combine(_root, signal), "");
        }

        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateWorkspace(_root));
        Assert.That(File.Exists(Path.Combine(_root, "receipt")), Is.True);
    }

    /// <summary>Only older hosts could remove the previous copy before recording retirement.</summary>
    [Test]
    public void ValidateWorkspace_MissingPreviousBeforeRetirement_RequiresLegacyAcknowledgement()
    {
        Directory.Delete(_previous, true);
        foreach (var marker in new[] { "installed", "armed", "started" })
        {
            File.WriteAllText(Path.Combine(_root, marker), "");
        }

        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateWorkspace(_root));
        File.WriteAllText(Path.Combine(_root, "acknowledged"), "");
        WebInstaller.ValidateWorkspace(_root);
        File.Move(Path.Combine(_root, "installed"), Path.Combine(_root, "receipt"));
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateWorkspace(_root));
        File.Move(Path.Combine(_root, "armed"), Path.Combine(_root, "retiring"));
        WebInstaller.ValidateWorkspace(_root);
    }

    /// <summary>A changed reference inventory cannot authorize partial cleanup.</summary>
    [Test]
    public void Retire_ChangedWorkerInventory_PreservesPrevious()
    {
        File.AppendAllText(Path.Combine(_worker, WebDistribution.Inventory), "changed");
        Assert.Throws<InvalidDataException>(() => WebUpdateCleanup.Retire(_previous, _worker, _fingerprint));
        Assert.That(File.Exists(Path.Combine(_previous, WebDistribution.Executable)), Is.True);
    }

    /// <summary>Cancellation preserves injected and modified files, including unlisted empty directories.</summary>
    /// <param name="collision">Kind of unrelated entry added after extraction.</param>
    [TestCase("file")]
    [TestCase("directory")]
    [TestCase("overwrite")]
    public void DiscardStage_UnexpectedEntry_LeavesTreeIntact(string collision)
    {
        var workspace = Directory.CreateDirectory(Path.Combine(_root, "stage")).FullName;
        var candidate = Directory.CreateDirectory(Path.Combine(workspace, "candidate")).FullName;
        var script = Path.Combine(candidate, "app.js");
        File.WriteAllText(script, "original");
        var tracked = new Dictionary<string, string> { [script] = WebDistribution.Hash(script) };
        var extra = collision == "overwrite" ? script : Path.Combine(candidate, "personal");
        if (collision == "directory")
        {
            Directory.CreateDirectory(extra);
        }
        else
        {
            File.WriteAllText(extra, "personal");
        }

        Assert.Throws<InvalidDataException>(() => WebUpdateCleanup.DiscardStage(workspace, tracked));
        Assert.That(File.Exists(script), Is.True);
        Assert.That(Path.Exists(extra), Is.True);
    }

    /// <summary>A temporary Windows sharing violation during retirement can clear without a restart.</summary>
    /// <returns>A task completed after releasing the simulated file lock.</returns>
    [Test]
    [Platform("Win")]
    public async Task Retry_LockedPrevious_ResumesAfterRelease()
    {
        using var locked = File.Open(Path.Combine(_previous, WebDistribution.Executable), FileMode.Open,
            FileAccess.Read, FileShare.None);
        var cleanup = Task.Run(() =>
            WebUpdateCleanup.Retry(() => WebUpdateCleanup.Retire(_previous, _worker, _fingerprint)));
        await Task.Delay(250);
        Assert.That(Directory.Exists(_previous), Is.True);
        locked.Dispose();
        await cleanup;
        Assert.That(Directory.Exists(_previous), Is.False);
        Assert.That(Directory.Exists(_worker), Is.True);
    }

    /// <summary>Verified read-only payloads and inventories can be removed after acknowledgement.</summary>
    [Test]
    [NetPlatform("windows")]
    public void Retire_ReadOnlyPayloadAndInventory_PreservesWorker()
    {
        foreach (var name in new[] { WebDistribution.Executable, WebDistribution.Inventory })
        {
            File.SetAttributes(Path.Combine(_previous, name), FileAttributes.ReadOnly);
        }

        WebUpdateCleanup.Retire(_previous, _worker, _fingerprint);

        Assert.That(Directory.Exists(_previous), Is.False);
        Assert.That(WebDistribution.Hash(Path.Combine(_worker, WebDistribution.Inventory)), Is.EqualTo(_fingerprint));
    }

    /// <summary>Cancellation removes only the files recorded by extraction and leaves siblings unchanged.</summary>
    [Test]
    public void DiscardStage_TrackedArchive_RemovesOnlyStagedTree()
    {
        var workspace = Directory.CreateDirectory(Path.Combine(_root, "stage")).FullName;
        var candidate = Directory.CreateDirectory(Path.Combine(workspace, "candidate")).FullName;
        var tracked = new Dictionary<string, string>();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("wwwroot/js/app.js").Open());
            writer.Write("script");
        }

        WebDistribution.Extract(stream, candidate, tracked);
        WebUpdateCleanup.DiscardStage(workspace, tracked);

        Assert.That(Directory.Exists(workspace), Is.False);
        Assert.That(WebDistribution.Hash(Path.Combine(_previous, WebDistribution.Inventory)), Is.EqualTo(_fingerprint));
    }

    /// <summary>
    /// Requires the exact bounded receipt and empty gate before launching a replacement.
    /// </summary>
    [Test]
    public void LaunchRejectsOversizeReceiptAndNonemptyGateWithoutMutatingEvidence()
    {
        string gate = Path.Combine(_root, "armed");
        string receipt = Path.Combine(_root, "receipt");
        File.WriteAllBytes(gate, []);
        File.WriteAllBytes(receipt, new byte[165]);
        WebInstaller.ValidateBeforeLaunch(_root, "previous", "receipt");
        File.AppendAllText(receipt, "x");
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateBeforeLaunch(_root, "previous", "receipt"));
        Assert.That(new FileInfo(receipt).Length, Is.EqualTo(166));
        File.WriteAllBytes(receipt, []);
        File.WriteAllText(gate, "stale");
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateBeforeLaunch(_root, "previous", "receipt"));
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateWorkspace(_root));
        Assert.That(File.ReadAllText(gate), Is.EqualTo("stale"));
    }

    /// <summary>
    /// Requires both recovery copies to be directories before launch and cleanup.
    /// </summary>
    /// <param name="copy">Recovery copy replaced with a regular file.</param>
    [TestCase("worker")]
    [TestCase("previous")]
    public void FileCannotImpersonateRecoveryDirectory(string copy)
    {
        File.WriteAllBytes(Path.Combine(_root, "armed"), []);
        File.WriteAllText(Path.Combine(_root, "receipt"), "proof");
        var path = Path.Combine(_root, copy);
        Directory.Delete(path, true);
        File.WriteAllText(path, "impostor");
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateBeforeLaunch(_root, "previous", "receipt"));
        Assert.Throws<InvalidDataException>(() => WebInstaller.ValidateWorkspace(_root));
        Assert.That(File.ReadAllText(path), Is.EqualTo("impostor"));
    }
}
