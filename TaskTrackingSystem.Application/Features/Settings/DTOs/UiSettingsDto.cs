namespace TaskTrackingSystem.Application.Features.Settings.DTOs;

/// <summary>Settings the web UI needs, grouped by UI area so more areas can be added later.</summary>
public record UiSettingsDto(CommentUiSettingsDto Comments);

public record CommentUiSettingsDto(int MaxLength, int PageSize);
