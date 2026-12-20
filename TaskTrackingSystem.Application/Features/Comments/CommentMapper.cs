using TaskTrackingSystem.Application.Features.Comments.DTOs;
using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.Application.Features.Comments;

internal static class CommentMapper
{
    /// <summary>Maps a comment (with Author loaded) for the given viewer. Never exposes the text of deleted comments.</summary>
    public static CommentDto ToDto(TaskComment comment, Guid currentUserId, bool isAdmin)
    {
        var isAuthor = comment.AuthorId == currentUserId;

        return new CommentDto(
            comment.Id,
            comment.TaskId,
            comment.AuthorId,
            $"{comment.Author.FirstName} {comment.Author.LastName}",
            comment.IsDeleted ? null : comment.Body,
            AsUtc(comment.CreatedAtUtc),
            comment.IsDeleted || comment.EditedAtUtc is null ? null : AsUtc(comment.EditedAtUtc.Value),
            comment.IsDeleted,
            Convert.ToBase64String(comment.RowVersion),
            CanEdit: isAuthor && !comment.IsDeleted,
            CanDelete: (isAuthor || isAdmin) && !comment.IsDeleted);
    }

    // SQL Server datetime2 has no time zone, so EF reads values back as Kind=Unspecified and they
    // serialize without "Z"; browsers would then treat them as local time. The values are UTC.
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
