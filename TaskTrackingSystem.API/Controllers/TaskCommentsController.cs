using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaskTrackingSystem.API.Middleware;
using TaskTrackingSystem.Application.Features.Comments.Commands.CreateComment;
using TaskTrackingSystem.Application.Features.Comments.Commands.DeleteComment;
using TaskTrackingSystem.Application.Features.Comments.Commands.UpdateComment;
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

    /// <summary>
    /// Add a comment to a task.
    /// </summary>
    /// <remarks>
    /// Plain text, trimmed, not empty, up to `Comments:MaxLength` characters.
    ///
    /// Send a new UUID in the `Idempotency-Key` header for each comment and reuse it when retrying:
    /// a repeated request returns the comment created the first time instead of creating a duplicate.
    ///
    /// Sample request:
    ///
    ///     POST /api/tasks/{taskId}/comments
    ///     Idempotency-Key: 6f1c2f1e-8c1a-4d55-9a3e-0b8f2d7c4a10
    ///     {
    ///         "body": "Blocked until the API change is merged."
    ///     }
    ///
    /// A missing `body` or a key that isn't a UUID is rejected by ASP.NET Core before validation, so that 400 has its
    /// standard format (`title`, `status`, `errors`) instead of `message` and `errors`.
    /// </remarks>
    /// <param name="taskId">The task.</param>
    /// <param name="request">The comment text.</param>
    /// <param name="idempotencyKey">Client-generated UUID that identifies this submission.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="201">The comment (newly created, or the original one for a repeated request).</response>
    /// <response code="400">Validation failed (empty, too long, or invalid Idempotency-Key).</response>
    /// <response code="401">User is not authenticated.</response>
    /// <response code="404">Task not found or not accessible.</response>
    [HttpPost]
    [ProducesResponseType(typeof(CommentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateComment(
        Guid taskId,
        CreateCommentRequest request,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await _sender.Send(new CreateCommentCommand(taskId, request.Body, idempotencyKey), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    /// <summary>
    /// Edit your own comment.
    /// </summary>
    /// <remarks>
    /// Only the author can edit. Send the `rowVersion` from the comment you are editing:
    /// if the comment was changed or deleted since then (e.g. in another tab or on another device)
    /// the API returns 409 and the client should reload.
    ///
    /// Sample request:
    ///
    ///     PUT /api/tasks/{taskId}/comments/{commentId}
    ///     {
    ///         "body": "Blocked until the API change is merged (ETA Friday).",
    ///         "rowVersion": "AAAAAAAAB+s="
    ///     }
    ///
    /// A missing `body` or `rowVersion` is rejected by ASP.NET Core before validation, so that 400 has its
    /// standard format (`title`, `status`, `errors`) instead of `message` and `errors`.
    /// </remarks>
    /// <param name="taskId">The task.</param>
    /// <param name="commentId">The comment.</param>
    /// <param name="request">New text and the last seen row version.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The updated comment (with a new rowVersion).</response>
    /// <response code="400">Validation failed.</response>
    /// <response code="401">User is not authenticated.</response>
    /// <response code="403">User is not the author.</response>
    /// <response code="404">Task or comment not found, not accessible, or deleted.</response>
    /// <response code="409">The comment was changed since it was loaded.</response>
    [HttpPut("{commentId:guid}")]
    [ProducesResponseType(typeof(CommentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateComment(
        Guid taskId,
        Guid commentId,
        UpdateCommentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _sender.Send(
            new UpdateCommentCommand(taskId, commentId, request.Body, request.RowVersion), cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Delete a comment (author or Admin).
    /// </summary>
    /// <remarks>
    /// Soft delete: the thread shows "Comment deleted" in its place and the text is never returned again
    /// (it is kept in the database for audit). Deleting an already deleted comment succeeds (204).
    /// Send the `rowVersion` from the comment; 409 if it was edited since it was loaded.
    ///
    /// A missing `rowVersion` is rejected by ASP.NET Core before validation, so that 400 has its
    /// standard format (`title`, `status`, `errors`) instead of `message` and `errors`.
    /// </remarks>
    /// <param name="taskId">The task.</param>
    /// <param name="commentId">The comment.</param>
    /// <param name="rowVersion">The comment's rowVersion as last seen by the client.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="204">Comment deleted.</response>
    /// <response code="400">Missing or invalid rowVersion.</response>
    /// <response code="401">User is not authenticated.</response>
    /// <response code="403">User is neither the author nor an Admin.</response>
    /// <response code="404">Task or comment not found, or not accessible.</response>
    /// <response code="409">The comment was changed since it was loaded.</response>
    [HttpDelete("{commentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteComment(
        Guid taskId,
        Guid commentId,
        [FromQuery, Required] string rowVersion,
        CancellationToken cancellationToken)
    {
        await _sender.Send(new DeleteCommentCommand(taskId, commentId, rowVersion), cancellationToken);
        return NoContent();
    }
}

/// <summary>Request body for editing a comment.</summary>
/// <param name="Body" example="Blocked until the API change is merged (ETA Friday).">The new text (plain text).</param>
/// <param name="RowVersion" example="AAAAAAAAB+s=">The comment's rowVersion as last seen by the client.</param>
public record UpdateCommentRequest(string Body, string RowVersion);

/// <summary>Request body for adding a comment.</summary>
/// <param name="Body" example="Blocked until the API change is merged.">The comment text (plain text).</param>
public record CreateCommentRequest(string Body);
