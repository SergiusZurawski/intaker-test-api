namespace TaskTrackingSystem.Application.Features.Comments.DTOs;

/// <summary>
/// A comment as shown in the thread. For deleted comments <see cref="Body"/> is null
/// (the text is kept in the DB for audit only) and the UI shows a placeholder.
/// </summary>
/// <param name="RowVersion">Concurrency token (base64); send it back when editing or deleting.</param>
/// <param name="CanEdit">True for the author of a comment that is not deleted.</param>
/// <param name="CanDelete">True for the author or an Admin, when the comment is not deleted.</param>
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
public record CommentPageDto(IReadOnlyList<CommentDto> Items, string? NextCursor);
