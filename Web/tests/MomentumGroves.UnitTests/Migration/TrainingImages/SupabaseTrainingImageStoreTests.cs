using System.Net;
using System.Text.Json;
using MomentumGroves.Data.TrainingImages;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Migration.TrainingImages;

[TestFixture]
public sealed class SupabaseTrainingImageStoreTests
{
    /// <summary>
    /// Verifies that both Supabase missing-object error formats map to an absent image.
    /// </summary>
    /// <param name="body">The scripted Supabase error response.</param>
    [TestCase("""{"statusCode":404}""")]
    [TestCase("""{"code":"NoSuchKey"}""")]
    public async Task ReadAsync_MissingObjectError_ReturnsNull(string body)
    {
        using var handler = new TestHttp(_ => TestHttp.Response(body, HttpStatusCode.BadRequest));
        using var client = handler.CreateClient("training-images");

        Assert.That(await CreateStore(client).ReadAsync("squat.jpg", CancellationToken.None), Is.Null);
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies that other bad requests propagate as storage errors.
    /// </summary>
    [Test]
    public async Task ReadAsync_OtherBadRequest_ThrowsStorageException()
    {
        using var handler = new TestHttp(_ =>
            TestHttp.Response("""{"statusCode":400,"code":"InvalidRequest"}""", HttpStatusCode.BadRequest));
        using var client = handler.CreateClient("training-images");

        Assert.That(async () => await CreateStore(client).ReadAsync("squat.jpg", CancellationToken.None),
            Throws.TypeOf<TrainingImageStorageException>().With.Message.Contains("400"));
    }

    /// <summary>
    /// Verifies that listing continues after a full page and uses the number of collected names as the offset.
    /// </summary>
    [Test]
    public async Task ListAsync_FullPage_RequestsNextPageWithOffset()
    {
        var firstPage = Enumerable.Range(1, 100).Select(number => $"exercise-{number:D3}.jpg").ToArray();
        const string lastImage = "exercise-101.jpg";
        var pages = new Queue<string>(
        [
            JsonSerializer.Serialize(firstPage.Select(name => new { name })),
            JsonSerializer.Serialize(new[] { new { name = lastImage } })
        ]);
        using var handler = new TestHttp(_ => TestHttp.Response(pages.Dequeue()));
        using var client = handler.CreateClient("training-images");

        Assert.That(await CreateStore(client).ListAsync(CancellationToken.None),
            Is.EqualTo(firstPage.Append(lastImage)));
        Assert.That(handler.Requests, Has.Count.EqualTo(2));
        using var firstRequest = JsonDocument.Parse(handler.Requests[0].Body);
        using var secondRequest = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.That(firstRequest.RootElement.GetProperty("offset").GetInt32(), Is.Zero);
        Assert.That(secondRequest.RootElement.GetProperty("offset").GetInt32(), Is.EqualTo(100));
    }

    /// <summary>
    /// Creates a store configured to use the supplied fake HTTP client.
    /// </summary>
    /// <param name="client">The HTTP client backed by a test handler.</param>
    /// <returns>The store with test-only configuration.</returns>
    private static SupabaseTrainingImageStore CreateStore(HttpClient client)
    {
        return new SupabaseTrainingImageStore(client, TestHttp.Configuration(
            ("TrainingImages:SupabaseUrl", "https://storage.example.test"), ("TrainingImages:ServerKey", "test-key")));
    }
}