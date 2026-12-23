using System.Reflection;
using System.Text.Json;
using MomentumGroves.Data.TrainingImages;

namespace MomentumGroves.Tests.Helpers;

[TestFixture]
public sealed class TrainingImageReferencesTests
{
    /// <summary>
    /// Verifies that absent training state and JSON without image references produce no results.
    /// </summary>
    /// <param name="json">The training state to inspect.</param>
    [TestCase(null)]
    [TestCase("[]")]
    [TestCase("""{"image":false,"other":"/TrainingImages/unused.jpg"}""")]
    public void FindMissing_NoImageReferences_ReturnsEmpty(string? json)
    {
        Assert.That(FindMissing(json, new HashSet<string>(StringComparer.Ordinal)), Is.Empty);
    }

    /// <summary>
    /// Verifies that lookup decodes filenames, respects case and returns each missing original path once.
    /// </summary>
    [Test]
    public void FindMissing_NestedReferences_ReturnsDistinctOriginalPaths()
    {
        const string json = """
                            {"sessions":[{"image":"/TrainingImages/front%20squat.jpg"},
                            {"image":"/TrainingImages/Front%20squat.jpg"},{"image":"/TrainingImages/Front%20squat.jpg"},
                            {"image":"/trainingimages/ignored.jpg"},{"image":"https://example.test/ignored.jpg"}]}
                            """;
        var imageNames = new HashSet<string>(StringComparer.Ordinal) { "front squat.jpg" };

        Assert.That(FindMissing(json, imageNames), Is.EqualTo(new[] { "/TrainingImages/Front%20squat.jpg" }));
    }

    /// <summary>
    /// Verifies that malformed training state propagates a JSON parsing error.
    /// </summary>
    [Test]
    public void FindMissing_MalformedJson_ThrowsJsonException()
    {
        Assert.That(() => FindMissing("{", new HashSet<string>(StringComparer.Ordinal)),
            Throws.InstanceOf<JsonException>());
    }

    /// <summary>
    /// Invokes the internal helper without exposing it through the production API.
    /// </summary>
    /// <param name="json">The training state to inspect.</param>
    /// <param name="imageNames">The available image filenames.</param>
    /// <returns>The missing reference paths.</returns>
    private static HashSet<string> FindMissing(string? json, IReadOnlySet<string> imageNames)
    {
        var type = typeof(TrainingImageMigration).Assembly.GetType(
            "MomentumGroves.Data.TrainingImages.TrainingImageReferences", throwOnError: true)!;
        var method = type.GetMethod("FindMissing", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (HashSet<string>)method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [json, imageNames], null)!;
    }
}