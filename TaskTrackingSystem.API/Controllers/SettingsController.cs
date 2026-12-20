using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskTrackingSystem.Application.Features.Settings.DTOs;
using TaskTrackingSystem.Application.Features.Settings.Queries.GetUiSettings;

namespace TaskTrackingSystem.API.Controllers;

/// <summary>
/// Read-only settings that clients need to behave consistently with the server (e.g. limits).
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[Produces("application/json")]
public class SettingsController : ControllerBase
{
    private readonly ISender _sender;

    public SettingsController(ISender sender)
    {
        _sender = sender;
    }

    /// <summary>
    /// Get settings for the web UI.
    /// </summary>
    /// <remarks>
    /// Grouped by UI area. Currently only comment limits:
    ///
    ///     { "comments": { "maxLength": 2000, "pageSize": 10 } }
    ///
    /// The server still enforces these limits; the UI uses them for counters and paging.
    /// </remarks>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Returns the UI settings.</response>
    /// <response code="401">User is not authenticated.</response>
    [HttpGet("ui")]
    [ProducesResponseType(typeof(UiSettingsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetUiSettings(CancellationToken cancellationToken)
    {
        var result = await _sender.Send(new GetUiSettingsQuery(), cancellationToken);
        return Ok(result);
    }
}
