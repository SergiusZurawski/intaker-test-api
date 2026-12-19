using MediatR;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Features.Tasks.Commands.UpdateTaskStatus;

public class UpdateTaskStatusCommandHandler : IRequestHandler<UpdateTaskStatusCommand, Unit>
{
    private readonly ITeamAccessGuard _accessGuard;
    private readonly ISprintTaskRepository _taskRepository;
    private readonly IUnitOfWork _unitOfWork;

    public UpdateTaskStatusCommandHandler(ITeamAccessGuard accessGuard, ISprintTaskRepository taskRepository, IUnitOfWork unitOfWork)
    {
        _accessGuard = accessGuard;
        _taskRepository = taskRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Unit> Handle(UpdateTaskStatusCommand request, CancellationToken cancellationToken)
    {
        var task = await _accessGuard.GetAccessibleTaskAsync(request.Id, cancellationToken);

        task.Status = request.Status;

        _taskRepository.Update(task);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Unit.Value;
    }
}
