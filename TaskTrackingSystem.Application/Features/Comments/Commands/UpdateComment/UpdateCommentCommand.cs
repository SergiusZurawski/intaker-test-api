using FluentValidation;
using MediatR;
using Microsoft.Extensions.Options;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Application.Common.Options;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Comments.DTOs;
using TaskTrackingSystem.Domain.Entities;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Features.Comments.Commands.UpdateComment;

/// <param name="RowVersion">The comment's rowVersion as last seen by the client.</param>
public record UpdateCommentCommand(Guid TaskId, Guid CommentId, string Body, string RowVersion) : IRequest<CommentDto>;

public class UpdateCommentCommandValidator : AbstractValidator<UpdateCommentCommand>
{
    public UpdateCommentCommandValidator(IOptions<CommentsOptions> options)
    {
        var maxLength = options.Value.MaxLength;

        RuleFor(x => x.Body)
            .Must(body => !string.IsNullOrWhiteSpace(body))
            .WithMessage("Comment cannot be empty.");

        RuleFor(x => x.Body)
            .Must(body => body is null || body.Trim().Length <= maxLength)
            .WithMessage($"Comment cannot be longer than {maxLength} characters.");

        RuleFor(x => x.RowVersion)
            .Must(value => RowVersionToken.TryParse(value, out _))
            .WithMessage("rowVersion is required and must be the value returned by the API.");
    }
}

public class UpdateCommentCommandHandler : IRequestHandler<UpdateCommentCommand, CommentDto>
{
    private readonly ITaskAccessGuard _accessGuard;
    private readonly ITaskCommentRepository _commentRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;

    public UpdateCommentCommandHandler(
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

    public async Task<CommentDto> Handle(UpdateCommentCommand request, CancellationToken cancellationToken)
    {
        await _accessGuard.GetAccessibleTaskAsync(request.TaskId, cancellationToken);

        var comment = await _commentRepository.GetForTaskAsync(request.TaskId, request.CommentId, cancellationToken);
        if (comment is null || comment.IsDeleted)
            throw new NotFoundException(nameof(TaskComment), request.CommentId);

        var userId = _currentUserService.UserId;
        if (comment.AuthorId != userId)
            throw new ForbiddenException("Only the author can edit a comment.");

        var body = request.Body.Trim();
        if (body == comment.Body)
            return CommentMapper.ToDto(comment, userId, _currentUserService.IsAdmin); // nothing changed

        RowVersionToken.TryParse(request.RowVersion, out var expectedRowVersion);
        _commentRepository.SetExpectedRowVersion(comment, expectedRowVersion);

        comment.Edit(body, _timeProvider.GetUtcNow().UtcDateTime);
        await _unitOfWork.SaveChangesAsync(cancellationToken); // 409 if the row changed meanwhile

        return CommentMapper.ToDto(comment, userId, _currentUserService.IsAdmin);
    }
}
