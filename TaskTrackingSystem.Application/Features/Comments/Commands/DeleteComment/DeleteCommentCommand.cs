using FluentValidation;
using MediatR;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Features.Comments.Commands.DeleteComment;

/// <param name="RowVersion">The comment's rowVersion as last seen by the client.</param>
public record DeleteCommentCommand(Guid TaskId, Guid CommentId, string RowVersion) : IRequest<Unit>;

public class DeleteCommentCommandValidator : AbstractValidator<DeleteCommentCommand>
{
    public DeleteCommentCommandValidator()
    {
        RuleFor(x => x.RowVersion)
            .Must(value => RowVersionToken.TryParse(value, out _))
            .WithMessage("rowVersion is required and must be the value returned by the API.");
    }
}

/// <summary>
/// Soft delete: the text stays in the database for audit but is never returned again.
/// The author or an Admin may delete.
/// </summary>
public class DeleteCommentCommandHandler : IRequestHandler<DeleteCommentCommand, Unit>
{
    private readonly ITaskAccessGuard _accessGuard;
    private readonly ITaskCommentRepository _commentRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;

    public DeleteCommentCommandHandler(
        ITaskAccessGuard accessGuard,
        ITaskCommentRepository commentRepository,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider)
    {
        _accessGuard = accessGuard;
        _commentRepository = commentRepository;
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
    }

    public async Task<Unit> Handle(DeleteCommentCommand request, CancellationToken cancellationToken)
    {
        await _accessGuard.GetAccessibleTaskAsync(request.TaskId, cancellationToken);

        var comment = await _commentRepository.GetForTaskAsync(request.TaskId, request.CommentId, cancellationToken)
            ?? throw new NotFoundException(nameof(TaskComment), request.CommentId);

        var userId = _currentUserService.UserId;
        if (comment.AuthorId != userId && !_currentUserService.IsAdmin)
            throw new ForbiddenException("Only the author or an Admin can delete a comment.");

        // Already deleted (e.g. the client retried after a timeout): the outcome the caller wanted
        // is already true, so succeed instead of failing. DELETE stays idempotent.
        if (comment.IsDeleted)
            return Unit.Value;

        RowVersionToken.TryParse(request.RowVersion, out var expectedRowVersion);
        _commentRepository.SetExpectedRowVersion(comment, expectedRowVersion);

        comment.MarkDeleted(userId, _timeProvider.GetUtcNow().UtcDateTime);
        await _unitOfWork.SaveChangesAsync(cancellationToken); // 409 if the row changed meanwhile

        return Unit.Value;
    }
}
