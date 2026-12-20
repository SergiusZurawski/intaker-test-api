using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.Domain.Repositories;

public interface ISprintTaskRepository : IRepository<SprintTask>
{
    Task<IReadOnlyList<SprintTask>> GetBySprintIdAsync(Guid sprintId, CancellationToken cancellationToken = default);

    /// <summary>Gets a task with its sprint loaded (needed to know which team owns it).</summary>
    Task<SprintTask?> GetWithSprintAsync(Guid taskId, CancellationToken cancellationToken = default);
}
