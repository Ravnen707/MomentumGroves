using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Models;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture, NonParallelizable]
public sealed class SearchControllerTests : DatabaseServiceTests
{
    /// <summary>
    /// Clears the shared provider throttle before each independent search case.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        DrinkSearchTestClock.SetLastSearch(DateTimeOffset.MinValue);
    }

    /// <summary>
    /// Clears the provider timestamp so later fixtures do not inherit throttling.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        DrinkSearchTestClock.SetLastSearch(DateTimeOffset.MinValue);
    }

    /// <summary>
    /// Checks that both search endpoints reject blank and out-of-range queries.
    /// </summary>
    /// <param name="query">The query submitted to both endpoints.</param>
    /// <returns>A task that completes after both responses are checked.</returns>
    [TestCase(null)]
    [TestCase("   ")]
    [TestCase(" x ")]
    [TestCase("123456789012345678901234567890123456789012345678901234567890123456789012345678901")]
    public async Task Search_InvalidQuery_ReturnsBadRequestWithoutCallingProvider(string? query)
    {
        using var http = new TestHttp(_ => throw new AssertionException("Invalid queries must not call the provider."));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var drinks = new DrinksController(new DrinkService(http, cache, NullLogger<DrinkService>.Instance));
        var foods = new FoodsController(new FoodService(Environment, NullLogger<FoodService>.Instance));

        Assert.That(await drinks.Search(query, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await foods.Search(query, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(http.Requests, Is.Empty);
    }

    /// <summary>
    /// Checks that food search returns seeded matches or a service-unavailable result.
    /// </summary>
    /// <param name="available">Whether the temporary Frida database is available.</param>
    /// <returns>A task that completes after the response is checked.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FoodsSearch_ValidQuery_ReportsProviderOutcome(bool available)
    {
        if (available)
        {
            CreateFrida();
            Sql("frida.db", "INSERT INTO Foods (Id, NameDanish, NameEnglish) VALUES (1, 'Æble', 'Apple')");
        }

        var controller = new FoodsController(new FoodService(Environment, NullLogger<FoodService>.Instance));

        var result = await controller.Search("  Apple  ", CancellationToken.None);

        if (available)
        {
            Assert.That(((OkObjectResult)result).Value, Has.Count.EqualTo(1));
        }
        else
        {
            Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
        }
    }

    /// <summary>
    /// Checks that drink search returns the response items or reports a provider outage.
    /// </summary>
    /// <param name="status">The status returned by the fake drink provider.</param>
    /// <returns>A task that completes after the response is checked.</returns>
    [TestCase(HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.BadGateway)]
    public async Task DrinksSearch_ValidQuery_ReportsProviderOutcome(HttpStatusCode status)
    {
        using var http = new TestHttp(_ => TestHttp.Response("""
                                                             {"products":[{"product_name":"Water","nutriments":{"energy-kcal_100ml":0}}]}
                                                             """, status));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = new DrinksController(new DrinkService(http, cache, NullLogger<DrinkService>.Instance));

        var result = (ObjectResult)await controller.Search("water", CancellationToken.None);

        Assert.That(result.StatusCode, Is.EqualTo(status == HttpStatusCode.OK ? 200 : 503));
        Assert.That(http.Requests, Has.Count.EqualTo(1));
        if (status == HttpStatusCode.OK)
        {
            Assert.That(((IEnumerable<DrinkResult>)result.Value!).Single().Name, Is.EqualTo("Water"));
        }
    }
}