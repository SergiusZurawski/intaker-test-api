using FluentValidation.Results;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Enums;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Common.Security;

/// <summary>
/// Team-scoped access: Admins can use everything, members only what belongs to their own team.
/// Anything else throws <see cref="NotFoundException"/> (404, not 403), with the same message as for
/// an ID that does not exist, so the caller cannot find out which IDs are real.
/// </summary>
public interface ITeamAccessGuard
{
    Task<SprintTask> GetAccessibleTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    Task<Sprint> GetAccessibleSprintAsync(Guid sprintId, CancellationToken cancellationToken = default);

    Task EnsureCanAccessTeamAsync(Guid teamId, CancellationToken cancellationToken = default);

    /// <summary>
    /// A task can be assigned to a member of the sprint's team or to an Admin.
    /// Throws <see cref="ValidationException"/> (400) for anyone else, including unknown users.
    /// </summary>
    Task EnsureCanBeAssignedAsync(Guid assigneeId, Guid sprintId, CancellationToken cancellationToken = default);
}

public class TeamAccessGuard : ITeamAccessGuard
{
    private readonly ISprintTaskRepository _taskRepository;
    private readonly ISprintRepository _sprintRepository;
    private readonly IUserRepository _userRepository;
    private readonly ICurrentUserService _currentUserService;

    public TeamAccessGuard(
        ISprintTaskRepository taskRepository,
        ISprintRepository sprintRepository,
        IUserRepository userRepository,
        ICurrentUserService currentUserService)
    {
        _taskRepository = taskRepository;
        _sprintRepository = sprintRepository;
        _userRepository = userRepository;
        _currentUserService = currentUserService;
    }

    public async Task<SprintTask> GetAccessibleTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var task = await _taskRepository.GetByIdAsync(taskId, cancellationToken);
        var sprint = task is null ? null : await _sprintRepository.GetByIdAsync(task.SprintId, cancellationToken);

        if (task is null || sprint is null || !await CanAccessTeamAsync(sprint.TeamId, cancellationToken))
            throw new NotFoundException(nameof(SprintTask), taskId);

        return task;
    }

    public async Task<Sprint> GetAccessibleSprintAsync(Guid sprintId, CancellationToken cancellationToken = default)
    {
        var sprint = await _sprintRepository.GetByIdAsync(sprintId, cancellationToken);

        if (sprint is null || !await CanAccessTeamAsync(sprint.TeamId, cancellationToken))
            throw new NotFoundException(nameof(Sprint), sprintId);

        return sprint;
    }

    public async Task EnsureCanAccessTeamAsync(Guid teamId, CancellationToken cancellationToken = default)
    {
        if (!await CanAccessTeamAsync(teamId, cancellationToken))
            throw new NotFoundException(nameof(Team), teamId);
    }

    public async Task EnsureCanBeAssignedAsync(Guid assigneeId, Guid sprintId, CancellationToken cancellationToken = default)
    {
        var assignee = await _userRepository.GetByIdAsync(assigneeId, cancellationToken);
        var sprint = await _sprintRepository.GetByIdAsync(sprintId, cancellationToken);

        var allowed = assignee is not null && sprint is not null
            && (assignee.Role == TeamRole.Admin || assignee.TeamId == sprint.TeamId);

        if (!allowed)
            throw new ValidationException(
            [
                new ValidationFailure("AssigneeId", "The assignee must be a member of the sprint's team or an Admin.")
            ]);
    }

    private async Task<bool> CanAccessTeamAsync(Guid teamId, CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdmin)
            return true;

        // Read from the database, not from the token: moving a user to another team takes effect immediately.
        // A user without a team has null here, which never equals a team ID.
        return await _currentUserService.GetTeamIdAsync(cancellationToken) == teamId;
    }
}
