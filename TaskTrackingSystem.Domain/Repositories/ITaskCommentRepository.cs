using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.Domain.Repositories;

public interface ITaskCommentRepository : IRepository<TaskComment>
{
    /// <summary>
    /// Returns up to <paramref name="take"/> comments of a task (soft-deleted included, as placeholders),
    /// newest first, older than the given cursor when one is supplied. Author is loaded.
    /// </summary>
    Task<IReadOnlyList<TaskComment>> GetPageAsync(
        Guid taskId,
        DateTime? beforeCreatedAtUtc,
        Guid? beforeId,
        int take,
        CancellationToken cancellationToken = default);

    Task<TaskComment?> GetByClientRequestIdAsync(Guid authorId, Guid clientRequestId, CancellationToken cancellationToken = default);

    /// <summary>Gets a comment of the given task with its author loaded.</summary>
    Task<TaskComment?> GetForTaskAsync(Guid taskId, Guid commentId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tells the persistence layer which row version the client last saw. Saving then only succeeds
    /// if the row still has that version (otherwise a concurrency conflict is raised).
    /// </summary>
    void SetExpectedRowVersion(TaskComment comment, byte[] rowVersion);

    /// <summary>Number of comments of a task that are not deleted.</summary>
    Task<int> CountActiveAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Number of non-deleted comments per task, in one grouped query (for the board).
    /// Tasks without comments are not in the result.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, int>> CountActiveByTaskAsync(IReadOnlyCollection<Guid> taskIds, CancellationToken cancellationToken = default);
}
