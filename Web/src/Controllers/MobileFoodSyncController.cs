using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Controllers;

/// <summary>Receives food imports from the private Android application.</summary>
[ApiController]
[Route("api/mobile/foods")]
public sealed class MobileFoodSyncController : ControllerBase
{
    private readonly MobileFoodSyncService _service;

    /// <summary>
    /// Initializes the mobile food synchronization controller.
    /// </summary>
    /// <param name="service">The application service that performs the requested operation.</param>
    public MobileFoodSyncController(MobileFoodSyncService service)
    {
        _service = service;
    }

    /// <summary>Exposes only the selected public catalogue through the authenticated mobile connection.</summary>
    /// <param name="query">The search text in the request body.</param>
    /// <param name="drinks">Whether the user explicitly selected Open Food Facts instead of Frida.</param>
    /// <param name="foods">The Web Frida search service.</param>
    /// <param name="beverages">The Web beverage search service.</param>
    /// <param name="token">Cancels superseded queries.</param>
    /// <returns>Web catalogue results or an authentication, validation or availability error.</returns>
    [HttpPost("catalogue")]
    public async Task<IActionResult> Catalogue([FromBody] string query, [FromQuery] bool drinks,
        [FromServices] FoodService foods,
        [FromServices] DrinkService beverages, CancellationToken token)
    {
        if (!_service.IsAuthorized(Request.Headers["X-Momentum-Sync-Key"].ToString()))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length is < 2 or > 80)
        {
            return BadRequest();
        }

        if (drinks)
        {
            var result = await beverages.SearchAsync(query.Trim(), token);
            return result.Success ? Ok(result.Drinks) : StatusCode(503);
        }

        var matches = await foods.SearchAsync(query.Trim(), token);
        return matches.Success ? Ok(matches.Results) : StatusCode(503);
    }

    /// <summary>
    /// Imports new foods and acknowledges existing names without modifying them.
    /// </summary>
    /// <param name="payload">The raw JSON food import batch.</param>
    /// <returns>The import acknowledgements or a rejected request.</returns>
    [HttpPost("import")]
    public ActionResult<MobileFoodImportResult> Import([FromBody] JsonElement payload)
    {
        var suppliedKey = Request.Headers["X-Momentum-Sync-Key"].ToString();
        if (!_service.IsAuthorized(suppliedKey))
        {
            return Unauthorized();
        }

        if (!_service.TryDeserializeBatch(payload, out var foods))
        {
            return BadRequest("Invalid food import batch.");
        }

        if (!_service.IsValidBatch(foods))
        {
            return BadRequest("Invalid food import batch.");
        }

        try
        {
            return Ok(_service.Import(foods!));
        }
        catch (InvalidDataException)
        {
            return Conflict("Review the serving source and existing food on the PC.");
        }
    }
}