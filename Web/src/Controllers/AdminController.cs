using Microsoft.AspNetCore.Mvc;
using MomentumGroves.Models;
using MomentumGroves.Service;

namespace MomentumGroves.Controllers;

[Route("Admin")]
public sealed class AdminController : Controller
{
    private readonly FridaUpdateService _updates;
    private readonly AdminTechnicalStatusService _technicalStatus;

    /// <summary>Updates nutrition exclusions from the local administration screen.</summary>
    /// <param name="change">Original calendar and proposed dates.</param>
    /// <param name="data">Application state service.</param>
    /// <param name="token">Request cancellation.</param>
    /// <returns>Confirmation, validation failure or concurrent change.</returns>
    [HttpPost("api/nutrition-breaks")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBreaks([FromBody] NutritionStateChange change, [FromServices] MomentumDataService data, CancellationToken token)
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }
        try
        {
            return await data.SaveBreaksAsync(change, token) ? NoContent() : Conflict();
        }
        catch (ArgumentException error)
        {
            return BadRequest(new { message = error.Message });
        }
    }

    /// <summary>
    /// Initializes the administration controller.
    /// </summary>
    /// <param name="updates">The service that checks and installs Frida releases.</param>
    /// <param name="technicalStatus">The service that reports the configured storage providers.</param>
    public AdminController(FridaUpdateService updates, AdminTechnicalStatusService technicalStatus)
    {
        _updates = updates;
        _technicalStatus = technicalStatus;
    }

    /// <summary>
    /// Displays the administration page for local requests.
    /// </summary>
    /// <returns>The administration page or a forbidden response.</returns>
    [HttpGet("")]
    public IActionResult Index()
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }

        return View(_technicalStatus.GetStatus());
    }

    /// <summary>
    /// Returns the installed food database version and food count for local requests.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The installed Frida version and food count, or a forbidden response.</returns>
    [HttpGet("api/status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }

        var installed = await _updates.GetInstalledAsync(cancellationToken);
        return Ok(new { version = installed.Version, foodCount = installed.Count });
    }

    /// <summary>
    /// Checks for food database updates and returns diagnostic results for local requests.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The update check diagnostics or a forbidden response.</returns>
    [HttpGet("api/test")]
    public async Task<IActionResult> Test(CancellationToken cancellationToken)
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }

        var result = await _updates.CheckAsync(cancellationToken);
        return Ok(new
        {
            result.Success, result.Message, result.InstalledVersion, result.FoodCount, result.Latest,
            result.UpdateAvailable
        });
    }

    /// <summary>
    /// Checks whether a newer Frida release is available for local installation.
    /// </summary>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The Frida update status or a forbidden response.</returns>
    [HttpGet("api/check")]
    public async Task<IActionResult> Check(CancellationToken cancellationToken)
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }

        return Ok(await _updates.CheckAsync(cancellationToken));
    }

    /// <summary>
    /// Installs a food database update for local requests.
    /// </summary>
    /// <param name="request">The request containing the selected Frida release.</param>
    /// <param name="cancellationToken">The token used to cancel the operation.</param>
    /// <returns>The installation outcome or a forbidden response.</returns>
    [HttpPost("api/install")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Install([FromBody] FridaInstallRequest? request,
        CancellationToken cancellationToken)
    {
        if (!IsLocalRequest())
        {
            return Forbid();
        }

        if (!ModelState.IsValid || request is null)
        {
            return BadRequest();
        }

        return Ok(await _updates.InstallAsync(request, cancellationToken));
    }

#if STANDALONE_WEB
    /// <summary>
    /// Reads the standalone updater status for the desktop browser only.
    /// </summary>
    /// <returns>Current status or a local access error.</returns>
    [HttpGet("api/web-update")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult WebStatus()
    {
        if (!IsDesktop())
        {
            return NotFound();
        }

        return Ok(HttpContext.RequestServices.GetRequiredService<WebUpdateService>().Snapshot());
    }

    /// <summary>
    /// Submits an antiforgery-protected desktop action against the displayed version.
    /// </summary>
    /// <param name="command">Requested operation.</param>
    /// <param name="version">Version confirmed in Admin.</param>
    /// <returns>Accepted or conflicting operation status.</returns>
    [ValidateAntiForgeryToken]
    [HttpPost("api/web-update")]
    public IActionResult WebAction([FromForm] string command, [FromForm] string? version)
    {
        if (!IsDesktop() || Request.Headers.Origin != "http://" + Request.Host.Value)
        {
            return NotFound();
        }

        return HttpContext.RequestServices.GetRequiredService<WebUpdateService>().Start(command, version) ? Accepted() : Conflict();
    }

    /// <summary>
    /// Limits updates to the configured desktop origin and rejects rebound host names.
    /// </summary>
    /// <returns>Whether the request arrived over the local desktop listener.</returns>
    private bool IsDesktop()
    {
        var configuration = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var port = new Uri(configuration["Kestrel:Endpoints:Desktop:Url"]!).Port;
        return IsLocalRequest() && HttpContext.Connection.LocalPort == port &&
               (Request.Host.Value == $"localhost:{port}" || Request.Host.Value == $"127.0.0.1:{port}");
    }
#endif

    /// <summary>
    /// Determines whether the request originates from a loopback address.
    /// </summary>
    /// <returns>True when the request came from a loopback address.</returns>
    private bool IsLocalRequest()
    {
        var address = HttpContext.Connection.RemoteIpAddress;
        return address is not null && System.Net.IPAddress.IsLoopback(address);
    }
}
