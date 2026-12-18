using TaskTrackingSystem.Domain.Common;

namespace TaskTrackingSystem.Domain.Entities;

/// <summary>
/// A comment written by a user on a task. Deleting is soft: the text is kept for audit
/// but never returned by the API.
/// </summary>
public class TaskComment : BaseEntity
{
    public const int BodyMaxLength = 2000;

    public Guid TaskId { get; set; }
    public SprintTask Task { get; set; } = null!;

    public Guid AuthorId { get; set; }
    public User Author { get; set; } = null!;

    public string Body { get; set; } = string.Empty;

    /// <summary>Client-generated idempotency key (Idempotency-Key header); unique per author.</summary>
    public Guid? ClientRequestId { get; set; }

    /// <summary>Set when the author changes the text; drives the "edited" marker.</summary>
    public DateTime? EditedAtUtc { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }

    /// <summary>SQL Server rowversion used for optimistic concurrency.</summary>
    public byte[] RowVersion { get; set; } = [];

    public void Edit(string body, DateTime utcNow)
    {
        Body = body;
        EditedAtUtc = utcNow;
    }

    public void MarkDeleted(Guid deletedByUserId, DateTime utcNow)
    {
        IsDeleted = true;
        DeletedAtUtc = utcNow;
        DeletedByUserId = deletedByUserId;
    }
}
