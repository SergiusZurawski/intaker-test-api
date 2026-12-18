using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Common.Security;

/// <summary>
/// Decides whether the current user may see a task (and therefore its comments).
/// </summary>
public interface ITaskAccessGuard
{
    /// <summary>
    /// Returns the task (with its sprint) when the current user is an Admin or a member of the
    /// team that owns the task's sprint. Otherwise throws <see cref="NotFoundException"/>, so a
    /// user from another team cannot tell whether the task exists.
    /// </summary>
    Task<SprintTask> GetAccessibleTaskAsync(Guid taskId, CancellationToken cancellationToken = default);
}

public class TaskAccessGuard : ITaskAccessGuard
{
    private readonly ISprintTaskRepository _taskRepository;
    private readonly ICurrentUserService _currentUserService;

    public TaskAccessGuard(ISprintTaskRepository taskRepository, ICurrentUserService currentUserService)
    {
        _taskRepository = taskRepository;
        _currentUserService = currentUserService;
    }

    public async Task<SprintTask> GetAccessibleTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await _taskRepository.GetWithSprintAsync(taskId, cancellationToken)
            ?? throw new NotFoundException(nameof(SprintTask), taskId);

        if (_currentUserService.IsAdmin)
            return task;

        var teamId = await _currentUserService.GetTeamIdAsync(cancellationToken);
        if (teamId is null || teamId != task.Sprint.TeamId)
            throw new NotFoundException(nameof(SprintTask), taskId);

        return task;
    }
}
