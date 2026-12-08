using MomentumGroves.Helper;

namespace MomentumGroves.Tests.Helpers;

[TestFixture]
public sealed class DotEnvLoaderTests
{
    private string _variableName = null!;
    private DirectoryInfo _directory = null!;

    /// <summary>
    /// Creates an isolated variable name and directory for the test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _variableName = $"MOMENTUMGROVES_TEST_{Guid.NewGuid():N}";
        _directory = Directory.CreateTempSubdirectory("MomentumGroves-");
    }

    /// <summary>
    /// Removes the test variable and temporary directory.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            Environment.SetEnvironmentVariable(_variableName, null);
        }
        finally
        {
            _directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies that a missing dotenv file leaves existing environment values intact.
    /// </summary>
    [Test]
    public void Load_MissingFilePreservesExistingValue()
    {
        Environment.SetEnvironmentVariable(_variableName, "existing");

        DotEnvLoader.Load(Path.Combine(_directory.FullName, ".env"));

        Assert.That(Environment.GetEnvironmentVariable(_variableName), Is.EqualTo("existing"));
    }

    /// <summary>
    /// Verifies that the loader handles whitespace, export prefixes, quotes, and embedded equals signs.
    /// </summary>
    /// <param name="line">The dotenv line with a placeholder for the isolated variable name.</param>
    /// <param name="expected">The expected environment value.</param>
    [TestCase("  {0}  =  value  ", "value")]
    [TestCase("export   {0}=first=second", "first=second")]
    [TestCase("{0}=\"  double quoted  \"", "  double quoted  ")]
    [TestCase("{0}='  single quoted  '", "  single quoted  ")]
    [TestCase("{0}=\"mixed'", "\"mixed'")]
    [TestCase("{0}='mixed\"", "'mixed\"")]
    [TestCase("{0}=\"", "\"")]
    [TestCase("{0}=", "")]
    [TestCase("{0}=\"\"", "")]
    public void Load_ParsesAssignment(string line, string expected)
    {
        var path = Path.Combine(_directory.FullName, ".env");
        File.WriteAllText(path, string.Format(line, _variableName));

        DotEnvLoader.Load(path);

        Assert.That(Environment.GetEnvironmentVariable(_variableName), Is.EqualTo(expected));
    }

    /// <summary>
    /// Verifies that blank lines, comments, and malformed assignments leave the value intact.
    /// </summary>
    [Test]
    public void Load_SkipsBlankCommentAndMalformedLines()
    {
        var path = Path.Combine(_directory.FullName, ".env");
        Environment.SetEnvironmentVariable(_variableName, "existing");
        File.WriteAllLines(path, ["  ", $"  # {_variableName}=ignored", _variableName, "=missing-name"]);

        DotEnvLoader.Load(path);

        Assert.That(Environment.GetEnvironmentVariable(_variableName), Is.EqualTo("existing"));
    }

    /// <summary>
    /// Verifies that file assignments override the process value and later assignments take precedence.
    /// </summary>
    [Test]
    public void Load_LastAssignmentOverridesExistingValue()
    {
        var path = Path.Combine(_directory.FullName, ".env");
        Environment.SetEnvironmentVariable(_variableName, "existing");
        File.WriteAllLines(path, [$"{_variableName}=first", $"{_variableName}=last"]);

        DotEnvLoader.Load(path);

        Assert.That(Environment.GetEnvironmentVariable(_variableName), Is.EqualTo("last"));
    }
}
