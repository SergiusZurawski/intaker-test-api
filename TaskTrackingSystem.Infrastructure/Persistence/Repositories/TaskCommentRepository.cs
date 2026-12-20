using Microsoft.EntityFrameworkCore;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Infrastructure.Persistence.Repositories;

public class TaskCommentRepository : Repository<TaskComment>, ITaskCommentRepository
{
    public TaskCommentRepository(ApplicationDbContext context) : base(context) { }

    public async Task<IReadOnlyList<TaskComment>> GetPageAsync(
        Guid taskId,
        DateTime? beforeCreatedAtUtc,
        Guid? beforeId,
        int take,
        CancellationToken cancellationToken = default)
    {
        var query = DbSet
            .AsNoTracking()
            .Include(c => c.Author)
            .Where(c => c.TaskId == taskId);

        if (beforeCreatedAtUtc.HasValue && beforeId.HasValue)
        {
            var createdAt = beforeCreatedAtUtc.Value;
            var id = beforeId.Value;
            // Keyset pagination: strictly older than the cursor, Id breaks ties.
            query = query.Where(c => c.CreatedAtUtc < createdAt
                                     || (c.CreatedAtUtc == createdAt && c.Id.CompareTo(id) < 0));
        }

        return await query
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<TaskComment?> GetByClientRequestIdAsync(Guid authorId, Guid clientRequestId, CancellationToken cancellationToken = default)
    {
        return await DbSet
            .Include(c => c.Author)
            .FirstOrDefaultAsync(c => c.AuthorId == authorId && c.ClientRequestId == clientRequestId, cancellationToken);
    }

    public async Task<TaskComment?> GetForTaskAsync(Guid taskId, Guid commentId, CancellationToken cancellationToken = default)
    {
        return await DbSet
            .Include(c => c.Author)
            .FirstOrDefaultAsync(c => c.Id == commentId && c.TaskId == taskId, cancellationToken);
    }

    public void SetExpectedRowVersion(TaskComment comment, byte[] rowVersion)
    {
        // EF puts the ORIGINAL value in "WHERE RowVersion = @original"; using the client's version
        // makes a stale edit (other tab/device) update 0 rows -> DbUpdateConcurrencyException.
        Context.Entry(comment).Property(c => c.RowVersion).OriginalValue = rowVersion;
    }

    public async Task<int> CountActiveAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        return await DbSet.CountAsync(c => c.TaskId == taskId && !c.IsDeleted, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveByTaskAsync(IReadOnlyCollection<Guid> taskIds, CancellationToken cancellationToken = default)
    {
        if (taskIds.Count == 0)
            return new Dictionary<Guid, int>();

        // SELECT TaskId, COUNT(*) ... WHERE TaskId IN (...) AND IsDeleted = 0 GROUP BY TaskId
        return await DbSet
            .Where(c => taskIds.Contains(c.TaskId) && !c.IsDeleted)
            .GroupBy(c => c.TaskId)
            .Select(g => new { TaskId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TaskId, x => x.Count, cancellationToken);
    }
}
