using FluentValidation;
using MediatR;
using Microsoft.Extensions.Options;
using TaskTrackingSystem.Application.Common.Interfaces;
using TaskTrackingSystem.Application.Common.Options;
using TaskTrackingSystem.Application.Common.Security;
using TaskTrackingSystem.Application.Features.Comments.DTOs;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Application.Features.Comments.Queries.GetTaskComments;

/// <param name="Before">Cursor from a previous page's NextCursor; null for the newest page.</param>
public record GetTaskCommentsQuery(Guid TaskId, string? Before) : IRequest<CommentPageDto>;

public class GetTaskCommentsQueryValidator : AbstractValidator<GetTaskCommentsQuery>
{
    public GetTaskCommentsQueryValidator()
    {
        RuleFor(x => x.Before)
            .Must(before => CommentCursor.TryDecode(before, out _))
            .When(x => x.Before is not null)
            .WithMessage("Invalid cursor.");
    }
}

public class GetTaskCommentsQueryHandler : IRequestHandler<GetTaskCommentsQuery, CommentPageDto>
{
    private readonly ITaskAccessGuard _accessGuard;
    private readonly ITaskCommentRepository _commentRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly CommentsOptions _options;

    public GetTaskCommentsQueryHandler(
        ITaskAccessGuard accessGuard,
        ITaskCommentRepository commentRepository,
        ICurrentUserService currentUserService,
        IOptions<CommentsOptions> options)
    {
        _accessGuard = accessGuard;
        _commentRepository = commentRepository;
        _currentUserService = currentUserService;
        _options = options.Value;
    }

    public async Task<CommentPageDto> Handle(GetTaskCommentsQuery request, CancellationToken cancellationToken)
    {
        await _accessGuard.GetAccessibleTaskAsync(request.TaskId, cancellationToken);

        CommentCursor? cursor = CommentCursor.TryDecode(request.Before, out var decoded) ? decoded : null;

        // Fetch one extra row to know whether earlier comments exist.
        var comments = await _commentRepository.GetPageAsync(
            request.TaskId,
            cursor?.CreatedAtUtc,
            cursor?.Id,
            _options.PageSize + 1,
            cancellationToken);

        var hasMore = comments.Count > _options.PageSize;
        var page = comments.Take(_options.PageSize).ToList(); // newest first

        var nextCursor = hasMore
            ? new CommentCursor(page[^1].CreatedAtUtc, page[^1].Id).Encode()
            : null;

        var userId = _currentUserService.UserId;
        var isAdmin = _currentUserService.IsAdmin;

        var items = page
            .AsEnumerable()
            .Reverse() // the thread reads oldest first
            .Select(c => CommentMapper.ToDto(c, userId, isAdmin))
            .ToList();

        return new CommentPageDto(items, nextCursor);
    }
}
