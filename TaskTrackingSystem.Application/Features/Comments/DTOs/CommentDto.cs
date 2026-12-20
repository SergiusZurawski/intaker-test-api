namespace TaskTrackingSystem.Application.Features.Comments.DTOs;

/// <summary>
/// A comment as shown in the thread. For deleted comments <see cref="Body"/> is null
/// (the text is kept in the DB for audit only) and the UI shows a placeholder.
/// </summary>
/// <param name="Id" example="3f2b8c1e-7a4d-4e0f-9b6c-5d1a2e8f7c30">The comment.</param>
/// <param name="TaskId" example="d0000001-0000-0000-0000-000000000001">The task it belongs to.</param>
/// <param name="AuthorId" example="b0000001-0000-0000-0000-000000000005">The user who wrote it.</param>
/// <param name="AuthorName" example="Jake Morrison">The author's full name.</param>
/// <param name="Body" example="Blocked until the API change is merged.">The text; null for a deleted comment.</param>
/// <param name="CreatedAtUtc" example="2026-12-18T09:30:00Z">When it was added.</param>
/// <param name="EditedAtUtc" example="2026-12-18T09:45:00Z">When the author last changed the text; null if never, or if deleted.</param>
/// <param name="IsDeleted" example="false">True for a "Comment deleted" placeholder.</param>
/// <param name="RowVersion" example="AAAAAAAAB+s=">Concurrency token (base64); send it back when editing or deleting.</param>
/// <param name="CanEdit" example="true">True for the author of a comment that is not deleted.</param>
/// <param name="CanDelete" example="true">True for the author or an Admin, when the comment is not deleted.</param>
public record CommentDto(
    Guid Id,
    Guid TaskId,
    Guid AuthorId,
    string AuthorName,
    string? Body,
    DateTime CreatedAtUtc,
    DateTime? EditedAtUtc,
    bool IsDeleted,
    string RowVersion,
    bool CanEdit,
    bool CanDelete);

/// <summary>A page of comments, oldest first. <see cref="NextCursor"/> loads earlier comments; null when there are none.</summary>
/// <param name="Items">The comments on this page.</param>
/// <param name="NextCursor" example="NjM5MzMxODMwMDAwMDAwMDAwXzNmMmI4YzFlN2E0ZDRlMGY5YjZjNWQxYTJlOGY3YzMw">Send it as `before` to load earlier comments.</param>
public record CommentPageDto(IReadOnlyList<CommentDto> Items, string? NextCursor);
