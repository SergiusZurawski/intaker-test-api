using MediatR;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Tasks.DTOs;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Features.Tasks.Commands.UpdateTask;

public class UpdateTaskCommandHandler : IRequestHandler<UpdateTaskCommand, TaskDto>
{
    private readonly ITeamAccessGuard _accessGuard;
    private readonly ISprintTaskRepository _taskRepository;
    private readonly IUnitOfWork _unitOfWork;

    public UpdateTaskCommandHandler(ITeamAccessGuard accessGuard, ISprintTaskRepository taskRepository, IUnitOfWork unitOfWork)
    {
        _accessGuard = accessGuard;
        _taskRepository = taskRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<TaskDto> Handle(UpdateTaskCommand request, CancellationToken cancellationToken)
    {
        var task = await _accessGuard.GetAccessibleTaskAsync(request.Id, cancellationToken);

        // Only a new assignee is checked: a task whose assignee has since left the team can still be edited.
        if (request.AssigneeId is { } assigneeId && assigneeId != task.AssigneeId)
            await _accessGuard.EnsureCanBeAssignedAsync(assigneeId, task.SprintId, cancellationToken);

        task.Title = request.Title;
        task.Description = request.Description;
        task.AssigneeId = request.AssigneeId;

        _taskRepository.Update(task);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new TaskDto(
            task.Id, task.Title, task.Description, task.Status.ToString(),
            task.AssigneeId, null, task.SprintId, task.CreatedByUserId,
            task.CreatedAtUtc, task.UpdatedAtUtc);
    }
}
