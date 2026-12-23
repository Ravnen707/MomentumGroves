using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MomentumGroves.Controllers;
using MomentumGroves.Service;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class MomentumDataControllerTests : DatabaseServiceTests
{
    private const string DiaryKey = "sunhed.food.v1";

    /// <summary>
    /// Checks that ordinary saves and imports return the expected status and retain saved values.
    /// </summary>
    /// <returns>A task that completes after the saved data is read back.</returns>
    [Test]
    public async Task PutAndImport_ValidData_PersistsValuesWithoutReplacingExistingKeys()
    {
        var controller =
            new MomentumDataController(new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance));
        var diary = Json("[{\"name\":\"Apple\"}]");

        Assert.That(await controller.Put(DiaryKey, diary, CancellationToken.None), Is.TypeOf<NoContentResult>());
        var imported = (OkObjectResult)await controller.Import(new()
        {
            [DiaryKey] = Json("[]"),
            ["sunhed.profile.v1"] = Json("{}")
        }, CancellationToken.None);
        var saved = (OkObjectResult)await controller.Get(CancellationToken.None);
        var values = (Dictionary<string, JsonElement>)saved.Value!;

        Assert.That(JsonSerializer.SerializeToElement(imported.Value).GetProperty("imported").GetInt32(),
            Is.EqualTo(1));
        Assert.That(JsonElement.DeepEquals(values[DiaryKey], diary), Is.True);
        Assert.That(values.ContainsKey("sunhed.profile.v1"), Is.True);
    }

    /// <summary>
    /// Checks that unknown keys are translated into bad requests for saves and imports.
    /// </summary>
    /// <returns>A task that completes after both responses are checked.</returns>
    [Test]
    public async Task PutAndImport_UnknownKey_ReturnsBadRequest()
    {
        var controller =
            new MomentumDataController(new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance));

        Assert.That(await controller.Put("unknown", Json("[]"), CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.Import(new() { ["unknown"] = Json("[]") }, CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
    }

    /// <summary>
    /// Checks that a stale nutrition edit returns a conflict and leaves the saved diary intact.
    /// </summary>
    /// <returns>A task that completes after the saved diary is checked.</returns>
    [Test]
    public async Task PutNutrition_StaleSnapshot_ReturnsConflictAndPreservesSavedDiary()
    {
        var service = new MomentumDataService(Environment, NullLogger<MomentumDataService>.Instance);
        var controller = new MomentumDataController(service);
        var original = Json("[]");
        var saved = Json("[{\"name\":\"Apple\"}]");
        await service.SaveAsync(DiaryKey, original, CancellationToken.None);

        Assert.That(await controller.PutNutrition(new() { [DiaryKey] = new(original, saved) }, CancellationToken.None),
            Is.TypeOf<NoContentResult>());
        Assert.That(
            await controller.PutNutrition(new() { [DiaryKey] = new(original, Json("[1]")) }, CancellationToken.None),
            Is.TypeOf<ConflictObjectResult>());
        Assert.That(
            await controller.PutNutrition(new() { [DiaryKey] = new(saved, Json("{}")) }, CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        Assert.That(JsonElement.DeepEquals((await service.ReadAllAsync(CancellationToken.None))[DiaryKey], saved),
            Is.True);
    }
}