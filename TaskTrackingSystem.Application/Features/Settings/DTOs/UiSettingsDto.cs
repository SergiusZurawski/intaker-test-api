namespace TaskTrackingSystem.Application.Features.Settings.DTOs;

/// <summary>Settings the web UI needs, grouped by UI area so more areas can be added later.</summary>
public record UiSettingsDto(CommentUiSettingsDto Comments);

/// <summary>Comment limits.</summary>
/// <param name="MaxLength" example="2000">Maximum comment length.</param>
/// <param name="PageSize" example="10">Comments per page.</param>
public record CommentUiSettingsDto(int MaxLength, int PageSize);
