using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskTrackingSystem.API.Middleware;
using TaskTrackingSystem.Application.Features.Comments.DTOs;
using TaskTrackingSystem.Application.Features.Comments.Queries.GetTaskComments;

namespace TaskTrackingSystem.API.Controllers;

/// <summary>
/// Comments on a task: teammates discuss work directly on the task.
/// Visible to Admins and to members of the team that owns the task's sprint; others get 404.
/// </summary>
[ApiController]
[Route("api/tasks/{taskId:guid}/comments")]
[Authorize]
[Produces("application/json")]
[Tags("Task Comments")]
public class TaskCommentsController : ControllerBase
{
    private readonly ISender _sender;

    public TaskCommentsController(ISender sender)
    {
        _sender = sender;
    }

    /// <summary>
    /// Get a page of comments on a task.
    /// </summary>
    /// <remarks>
    /// Returns the newest page (size from configuration `Comments:PageSize`), ordered oldest first.
    /// To load earlier comments pass the previous response's `nextCursor` as `before`.
    /// Deleted comments are returned as placeholders (`isDeleted: true`, `body: null`).
    /// </remarks>
    /// <param name="taskId">The task.</param>
    /// <param name="before">Cursor for earlier comments (from `nextCursor`).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">A page of comments.</response>
    /// <response code="400">Invalid cursor.</response>
    /// <response code="401">User is not authenticated.</response>
    /// <response code="404">Task not found or not accessible.</response>
    [HttpGet]
    [ProducesResponseType(typeof(CommentPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetComments(Guid taskId, [FromQuery] string? before, CancellationToken cancellationToken)
    {
        var result = await _sender.Send(new GetTaskCommentsQuery(taskId, before), cancellationToken);
        return Ok(result);
    }
}
