using System.Reflection;
using Microsoft.Extensions.Configuration;
using MomentumGroves.Controllers;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Migration.MigrationRoot;

[TestFixture]
public sealed class SqliteDataMigrationTests : DatabaseServiceTests
{
    /// <summary>
    /// Verifies that invalid command arguments return the usage exit code.
    /// </summary>
    /// <param name="scenario">The invalid argument combination.</param>
    [TestCase("missing")]
    [TestCase("source-option")]
    [TestCase("mode")]
    public void Run_InvalidArguments_ReturnsUsageError(string scenario)
    {
        string[] args = scenario switch
        {
            "missing" => [],
            "source-option" => ["--directory", DataPath(""), "--dry-run"],
            _ => ["--source", DataPath(""), "--unknown"]
        };

        Assert.That(Run(args, TestHttp.Configuration()), Is.EqualTo(2));
    }

    /// <summary>
    /// Verifies that a valid command fails when the temporary source directory has no snapshots.
    /// </summary>
    /// <param name="mode">The requested migration mode.</param>
    [TestCase("--dry-run")]
    [TestCase("--apply")]
    public void Run_MissingSnapshots_ReturnsFailureWithoutCreatingFiles(string mode)
    {
        var result = Run(["--source", DataPath(""), mode], TestHttp.Configuration());

        Assert.That(result, Is.EqualTo(1));
        Assert.That(Directory.EnumerateFiles(DataPath("")), Is.Empty);
    }

    /// <summary>
    /// Verifies that invalid PostgreSQL configuration returns a migration failure.
    /// </summary>
    [Test]
    public void Run_InvalidDestinationConfiguration_ReturnsFailure()
    {
        var configuration = TestHttp.Configuration(("ConnectionStrings:Supabase", "InvalidConnectionString"));

        Assert.That(Run(["--source", DataPath(""), "--dry-run"], configuration), Is.EqualTo(1));
    }

    /// <summary>
    /// Calls the internal migration command without starting the web host or loading its configuration.
    /// </summary>
    /// <param name="args">The migration command arguments.</param>
    /// <param name="configuration">The isolated test configuration.</param>
    /// <returns>The migration command's exit code.</returns>
    private static int Run(string[] args, IConfiguration configuration)
    {
        var command =
            typeof(HomeController).Assembly.GetType("MomentumGroves.Data.SqliteDataMigration", throwOnError: true)!;
        var run = command.GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (int)run.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [args, configuration], null)!;
    }
}