using MediatR;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Tasks.DTOs;

namespace TaskTrackingSystem.Application.Features.Tasks.Queries.GetTaskById;

public class GetTaskByIdQueryHandler : IRequestHandler<GetTaskByIdQuery, TaskDto>
{
    private readonly ITeamAccessGuard _accessGuard;

    public GetTaskByIdQueryHandler(ITeamAccessGuard accessGuard)
    {
        _accessGuard = accessGuard;
    }

    public async Task<TaskDto> Handle(GetTaskByIdQuery request, CancellationToken cancellationToken)
    {
        var task = await _accessGuard.GetAccessibleTaskAsync(request.Id, cancellationToken);

        return new TaskDto(
            task.Id, task.Title, task.Description, task.Status.ToString(),
            task.AssigneeId, task.Assignee is not null ? $"{task.Assignee.FirstName} {task.Assignee.LastName}" : null,
            task.SprintId, task.CreatedByUserId,
            task.CreatedAtUtc, task.UpdatedAtUtc);
    }
}
