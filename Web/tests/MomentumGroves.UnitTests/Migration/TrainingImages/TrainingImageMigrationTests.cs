using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using MomentumGroves.Data;
using MomentumGroves.Data.TrainingImages;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Migration.TrainingImages;

[TestFixture]
public sealed class TrainingImageMigrationTests : DatabaseServiceTests
{
    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0x00];

    /// <summary>
    /// Verifies that unsupported, empty, oversized and unrecognizable files are rejected before storage access.
    /// </summary>
    /// <param name="name">The source filename.</param>
    /// <param name="length">The number of bytes to write.</param>
    [TestCase("exercise.txt", 4)]
    [TestCase("exercise.jpg", 0)]
    [TestCase("exercise.jpg", TrainingImageService.MaxUploadBytes + 1)]
    [TestCase("exercise.jpg", 4)]
    public async Task CopyAsync_InvalidFile_SkipsStorage(string name, int length)
    {
        var path = DataPath(name);
        await File.WriteAllBytesAsync(path, new byte[length]);
        using var handler = new TestHttp(_ => throw new AssertionException("An invalid file reached storage."));
        using var client = handler.CreateClient("training-images");

        var result =
            await new TrainingImageMigration(CreateStore(client))
                .CopyAsync(path, true, CancellationToken.None);

        Assert.That(result, Is.EqualTo("invalid"));
        Assert.That(handler.Requests, Is.Empty);
    }

    /// <summary>
    /// Verifies the migration outcome and storage requests for dry runs, uploads, duplicates and concurrent writes.
    /// </summary>
    /// <param name="apply">Whether the migration may upload.</param>
    /// <param name="initial">The result of the initial storage lookup.</param>
    /// <param name="afterConflict">The result of a lookup after a rejected upload, or null for a successful upload.</param>
    /// <param name="expected">The expected migration outcome.</param>
    [TestCase(false, "missing", null, "would copy")]
    [TestCase(true, "missing", null, "copied")]
    [TestCase(true, "same", null, "already copied")]
    [TestCase(true, "different", null, "conflict")]
    [TestCase(true, "missing", "same", "already copied")]
    [TestCase(true, "missing", "different", "conflict")]
    [TestCase(true, "missing", "missing", null)]
    public async Task CopyAsync_StorageOutcome_ReportsResult(bool apply, string initial, string? afterConflict,
        string? expected)
    {
        var path = DataPath("exercise.jpg");
        await File.WriteAllBytesAsync(path, Jpeg);
        var lookups = new Queue<string>(afterConflict is null ? [initial] : [initial, afterConflict]);
        using var handler = new TestHttp(request => request.Method == HttpMethod.Post
            ? new HttpResponseMessage(afterConflict is null ? HttpStatusCode.Created : HttpStatusCode.Conflict)
            : ImageResponse(lookups.Dequeue()));
        using var client = handler.CreateClient("training-images");
        var migration = new TrainingImageMigration(CreateStore(client));

        if (expected is null)
        {
            Assert.That(async () => await migration.CopyAsync(path, apply, CancellationToken.None),
                Throws.TypeOf<TrainingImageStorageException>().With.Message.Contains("409"));
        }
        else
        {
            Assert.That(await migration.CopyAsync(path, apply, CancellationToken.None), Is.EqualTo(expected));
        }

        HttpMethod[] expectedMethods = expected == "copied" ? [HttpMethod.Get, HttpMethod.Post] : [HttpMethod.Get];
        if (afterConflict is not null)
        {
            expectedMethods = [HttpMethod.Get, HttpMethod.Post, HttpMethod.Get];
        }

        Assert.That(handler.Requests.Select(request => request.Method), Is.EqualTo(expectedMethods));
        Assert.That(lookups, Is.Empty);
        Assert.That(await File.ReadAllBytesAsync(path), Is.EqualTo(Jpeg));
    }

    /// <summary>
    /// Verifies that a canceled copy exits before making storage requests.
    /// </summary>
    [Test]
    public async Task CopyAsync_Canceled_PropagatesCancellation()
    {
        var path = DataPath("exercise.jpg");
        await File.WriteAllBytesAsync(path, Jpeg);
        using var handler = new TestHttp(_ => throw new AssertionException("A canceled copy reached storage."));
        using var client = handler.CreateClient("training-images");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        Assert.That(async () => await new TrainingImageMigration(CreateStore(client)).CopyAsync
                (path, true, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    /// <summary>
    /// Verifies that invalid command arguments are rejected before resolving application services.
    /// </summary>
    [Test]
    public async Task RunAsync_InvalidArguments_ReturnsUsageError()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.That(await TrainingImageMigration.RunAsync(services, []), Is.EqualTo(2));
        Assert.That(await TrainingImageMigration.RunAsync(services, ["--unknown"]), Is.EqualTo(2));
    }

    /// <summary>
    /// Verifies that standalone mode stops the command before accessing cloud storage.
    /// </summary>
    /// <param name="mode">The requested migration mode.</param>
    [TestCase("--dry-run")]
    [TestCase("--apply")]
    public async Task RunAsync_StandaloneDatabase_ReturnsConfigurationError(string mode)
    {
        using var database = PersonalDatabase.Local(Environment);
        using var services = new ServiceCollection().AddSingleton(database).BuildServiceProvider();

        Assert.That(await TrainingImageMigration.RunAsync(services, [mode]), Is.EqualTo(2));
    }

    /// <summary>
    /// Verifies that training references are collected recursively, decoded for lookup and deduplicated.
    /// </summary>
    /// <param name="withTraining">Whether the temporary database contains a training snapshot.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MissingReferencesAsync_ReturnsOnlyDistinctMissingLocalImages(bool withTraining)
    {
        Sql("momentum.db", "CREATE TABLE AppState (Key TEXT PRIMARY KEY, JsonValue TEXT NOT NULL);");
        if (withTraining)
        {
            const string training = """
                                    [{"image":"/TrainingImages/known%20image.jpg","nested":[
                                        {"image":"/TrainingImages/missing%20image.jpg"},{"image":"/TrainingImages/missing%20image.jpg"},
                                        {"image":"/external.jpg"},{"image":null},{"image":false},17]}]
                                    """;
            Sql("momentum.db", "INSERT INTO AppState VALUES ('sunhed.training-programs.v3', @json);",
                ("@json", training));
        }

        using var database = PersonalDatabase.Local(Environment);
        var images = new HashSet<string>(StringComparer.Ordinal) { "known image.jpg" };
        var method =
            typeof(TrainingImageMigration).GetMethod("MissingReferencesAsync",
                BindingFlags.Static | BindingFlags.NonPublic)!;
        var result = await (Task<HashSet<string>>)method.Invoke(null, [database, images, CancellationToken.None])!;

        string[] expected = withTraining ? ["/TrainingImages/missing%20image.jpg"] : [];
        Assert.That(result, Is.EquivalentTo(expected));
    }

    /// <summary>
    /// Creates a storage client backed by a test HTTP handler and a reserved test domain.
    /// </summary>
    /// <param name="client">The HTTP client backed by the test handler.</param>
    /// <returns>The storage implementation with isolated configuration.</returns>
    private static SupabaseTrainingImageStore CreateStore(HttpClient client)
    {
        return new SupabaseTrainingImageStore(client, TestHttp.Configuration(
            ("TrainingImages:SupabaseUrl", "https://storage.example.test"),
            ("TrainingImages:ServerKey", "test-key")));
    }

    /// <summary>
    /// Creates a storage response for a missing object or an object with known image bytes.
    /// </summary>
    /// <param name="lookup">The scripted object state.</param>
    /// <returns>The response returned by the fake HTTP handler.</returns>
    private static HttpResponseMessage ImageResponse(string lookup)
    {
        if (lookup == "missing")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var content = new ByteArrayContent(lookup == "same" ? Jpeg : [0xff, 0xd8, 0xff, 0x01]);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }
}