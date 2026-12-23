using System.Reflection;
using MomentumGroves.Data;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Migration.SqlMigration;

[TestFixture]
public sealed class SqliteSnapshotTransferTests : DatabaseServiceTests
{
    /// <summary>
    /// Verifies that absent snapshots fail validation before a destination is required.
    /// </summary>
    [Test]
    public void Transfer_NoSnapshots_RejectsSourceWithoutCreatingFiles()
    {
        Assert.That(() => Transfer(), Throws.InvalidOperationException.With.Message
            .Contains("No personal SQLite databases"));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Verifies that existing snapshots are preserved when destination configuration is missing.
    /// </summary>
    /// <param name="snapshot">The SQLite snapshot filename present in the temporary directory.</param>
    [TestCase("momentum.db")]
    [TestCase("food_and_recipes.db")]
    public void Transfer_MissingDestination_PreservesSourceSnapshot(string snapshot)
    {
        Sql(snapshot, "CREATE TABLE Probe (Id INTEGER PRIMARY KEY); INSERT INTO Probe VALUES (42);");
        var original = File.ReadAllBytes(DataPath(snapshot));

        Assert.That(() => Transfer(),
            Throws.InvalidOperationException.With.Message.Contains("Configure ConnectionStrings:Supabase first."));
        Assert.That(File.ReadAllBytes(DataPath(snapshot)), Is.EqualTo(original));
        Assert.That(Directory.EnumerateFiles(DataPath("")).Select(Path.GetFileName), Is.EqualTo(new[] { snapshot }));
    }

    /// <summary>
    /// Invokes the internal transfer with temporary SQLite snapshots and no PostgreSQL connection string.
    /// </summary>
    private void Transfer()
    {
        var type = typeof(PersonalDatabase).Assembly.GetType("MomentumGroves.Data.Migrations.SqliteSnapshotTransfer",
            throwOnError: true)!;
        var transfer = type.GetMethod("Transfer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var instance = Activator.CreateInstance(type, nonPublic: true);
        transfer.Invoke(instance, BindingFlags.DoNotWrapExceptions, null, [DataPath(""), null, false], null);
    }
}