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

namespace TaskTrackingSystem.Application.Features.Comments.Commands.CreateComment;

/// <param name="ClientRequestId">Idempotency key from the Idempotency-Key header (optional).</param>
public record CreateCommentCommand(Guid TaskId, string Body, Guid? ClientRequestId) : IRequest<CommentDto>;

public class CreateCommentCommandValidator : AbstractValidator<CreateCommentCommand>
{
    public CreateCommentCommandValidator(IOptions<CommentsOptions> options)
    {
        var maxLength = options.Value.MaxLength;

        RuleFor(x => x.Body)
            .Must(body => !string.IsNullOrWhiteSpace(body))
            .WithMessage("Comment cannot be empty.");

        RuleFor(x => x.Body)
            .Must(body => body is null || body.Trim().Length <= maxLength)
            .WithMessage($"Comment cannot be longer than {maxLength} characters.");

        RuleFor(x => x.ClientRequestId)
            .NotEqual(Guid.Empty)
            .WithMessage("Idempotency-Key must be a non-empty UUID.");
    }
}

public class CreateCommentCommandHandler : IRequestHandler<CreateCommentCommand, CommentDto>
{
    private readonly ITaskAccessGuard _accessGuard;
    private readonly ITaskCommentRepository _commentRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;

    public CreateCommentCommandHandler(
        ITaskAccessGuard accessGuard,
        ITaskCommentRepository commentRepository,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService)
    {
        _accessGuard = accessGuard;
        _commentRepository = commentRepository;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
    }

    public async Task<CommentDto> Handle(CreateCommentCommand request, CancellationToken cancellationToken)
    {
        await _accessGuard.GetAccessibleTaskAsync(request.TaskId, cancellationToken);

        var userId = _currentUserService.UserId;
        var isAdmin = _currentUserService.IsAdmin;

        // Replay of a request we already processed (double click, client retry): return the original.
        if (request.ClientRequestId is { } key
            && await FindReplayAsync(userId, key, request.TaskId, cancellationToken) is { } existing)
        {
            return CommentMapper.ToDto(existing, userId, isAdmin);
        }

        var author = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new NotFoundException(nameof(User), userId);

        var comment = new TaskComment
        {
            Id = Guid.NewGuid(),
            TaskId = request.TaskId,
            AuthorId = userId,
            Author = author,
            Body = request.Body.Trim(),
            ClientRequestId = request.ClientRequestId
        };

        await _commentRepository.AddAsync(comment, cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintException) when (request.ClientRequestId is { } raceKey)
        {
            // A concurrent request with the same key won the race between our check and insert.
            var winner = await FindReplayAsync(userId, raceKey, request.TaskId, cancellationToken);
            if (winner is null)
                throw;

            return CommentMapper.ToDto(winner, userId, isAdmin);
        }

        return CommentMapper.ToDto(comment, userId, isAdmin);
    }

    private async Task<TaskComment?> FindReplayAsync(Guid userId, Guid key, Guid taskId, CancellationToken cancellationToken)
    {
        var existing = await _commentRepository.GetByClientRequestIdAsync(userId, key, cancellationToken);

        // The same key reused for a different task is a client bug, not a replay.
        if (existing is not null && existing.TaskId != taskId)
            throw new Common.Exceptions.ValidationException(
            [
                new FluentValidation.Results.ValidationFailure(
                    nameof(CreateCommentCommand.ClientRequestId),
                    "This Idempotency-Key was already used for another task.")
            ]);

        return existing;
    }
}
