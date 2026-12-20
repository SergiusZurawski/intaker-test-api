using MediatR;
using Microsoft.Extensions.Options;
using TaskTrackingSystem.Application.Common.Options;
using TaskTrackingSystem.Application.Features.Settings.DTOs;

namespace TaskTrackingSystem.Application.Features.Settings.Queries.GetUiSettings;

public record GetUiSettingsQuery : IRequest<UiSettingsDto>;

public class GetUiSettingsQueryHandler : IRequestHandler<GetUiSettingsQuery, UiSettingsDto>
{
    private readonly CommentsOptions _commentsOptions;

    public GetUiSettingsQueryHandler(IOptions<CommentsOptions> commentsOptions)
    {
        _commentsOptions = commentsOptions.Value;
    }

    public Task<UiSettingsDto> Handle(GetUiSettingsQuery request, CancellationToken cancellationToken)
    {
        var settings = new UiSettingsDto(
            new CommentUiSettingsDto(_commentsOptions.MaxLength, _commentsOptions.PageSize));

        return Task.FromResult(settings);
    }
}
