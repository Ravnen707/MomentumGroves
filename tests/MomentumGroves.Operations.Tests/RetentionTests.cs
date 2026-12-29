using MomentumGroves.Batch.Jobs;

namespace MomentumGroves.Operations.Tests;

public class RetentionTests
{
    private const string Snapshot = "mg-202601020900000000000-0123456789abcdef0123456789abcdef.mgbackup.sqlite";
    private DirectoryInfo workspace = null!;
    private string registry = "";
    private string run = "";
    private Retention retention = null!;

    /// <summary>
    /// Allocates a private directory without consulting the configured profile.
    /// </summary>
    [SetUp]
    public void ReserveWorkspace()
    {
        workspace = Directory.CreateTempSubdirectory();
        registry = workspace.CreateSubdirectory("registry").FullName;
        run = Guid.NewGuid().ToString("N");
        retention = new Retention(workspace.FullName, registry, run);
    }

    /// <summary>
    /// Removes only this test's synthetic files.
    /// </summary>
    [TearDown]
    public void RemoveWorkspace()
    {
        workspace.Delete(true);
    }

    /// <summary>
    /// Keeps interrupted work isolated and never publishes a partial snapshot.
    /// </summary>
    [Test]
    public void RecoveryQuarantinesOnlyAbandonedWork()
    {
        retention.Begin();
        File.WriteAllText(retention.Temp, "partial");
        Assert.Throws<InvalidDataException>(retention.Begin);
        Assert.Throws<InvalidDataException>(retention.Recover);
        Assert.Throws<IOException>(retention.Finish);
        var successor = new Retention(workspace.FullName, registry, Guid.NewGuid().ToString("N"));
        successor.Recover();
        successor.Recover();
        Assert.That(File.ReadAllText(Path.Combine(retention.Work + ".quarantine", "snapshot.partial")), Is.EqualTo("partial"));
        Assert.That(File.Exists(Path.Combine(registry, run + ".active.abandoned")), Is.True);
        Assert.That(Directory.GetFiles(registry, "*.published"), Is.Empty);
        successor.Begin();
        successor.Finish();
        Assert.That(Directory.Exists(successor.Work), Is.False);
        Assert.That(Directory.GetFiles(registry, "*.active"), Is.Empty);
    }

    /// <summary>
    /// Reconciles retirement records according to whether the original file remains.
    /// </summary>
    /// <param name="exists">Whether deletion was interrupted.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void RecoveryPreservesRetirementEvidence(bool exists)
    {
        string record = Path.Combine(registry, Snapshot + ".published");
        File.WriteAllText(record + ".retiring", "proof");
        string source = Path.Combine(workspace.FullName, Snapshot);
        if (exists)
        {
            File.WriteAllText(source, "original");
        }
        retention.Recover();
        Assert.That(File.ReadAllText(exists ? record : record + ".retired"), Is.EqualTo("proof"));
        Assert.That(File.Exists(record + ".retiring"), Is.False);
        Assert.That(File.Exists(source), Is.EqualTo(exists));
        if (exists)
        {
            Assert.Throws<OperationCanceledException>(() => retention.ProbePublishedInputs(new CancellationToken(true)));
            Assert.That(File.ReadAllText(source), Is.EqualTo("original"));
        }
    }

    /// <summary>
    /// Rejects invalid registry names without moving or deleting evidence.
    /// </summary>
    /// <param name="filename">Malformed registry record.</param>
    [TestCase("invalid.active")]
    [TestCase("invalid.pending")]
    [TestCase("invalid.published.retiring")]
    public void InvalidRegistryFailsClosed(string filename)
    {
        string path = Path.Combine(registry, filename);
        File.WriteAllText(path, "preserve");
        Assert.Throws<InvalidDataException>(retention.Recover);
        Assert.That(File.ReadAllText(path), Is.EqualTo("preserve"));
    }

    /// <summary>
    /// Rejects live work in practice and honors pre-launch cancellation before accessing providers.
    /// </summary>
    /// <param name="action">Live-only operation.</param>
    [TestCase("health")]
    [TestCase("audit")]
    [TestCase("export")]
    [TestCase("integrity")]
    [TestCase("probe-export")]
    public void DispatchChecksCancellationAndProfile(string action)
    {
        var job = new BatchJob(run, "practice", workspace.FullName);
        Assert.ThrowsAsync<InvalidDataException>(() => job.ExecuteAsync(action));
        var control = workspace.CreateSubdirectory(Path.Combine("Automation", "Ansible", "practice"));
        File.WriteAllText(Path.Combine(control.FullName, run + ".cancel"), "");
        Assert.ThrowsAsync<OperationCanceledException>(() => job.ExecuteAsync(action));
        Assert.That(job.Checks, Is.Empty);
        Assert.That(Directory.Exists(retention.Staging), Is.False);
    }
}
