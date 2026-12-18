using Microsoft.Extensions.Options;
using TaskTrackingSystem.Domain.Entities;

namespace TaskTrackingSystem.Application.Common.Options;

/// <summary>Comment limits, bound from the "Comments" configuration section.</summary>
public class CommentsOptions
{
    public const string SectionName = "Comments";
    public const int MaxPageSize = 100;

    /// <summary>Maximum comment length. Can only be lowered: the DB column holds <see cref="TaskComment.BodyMaxLength"/>.</summary>
    public int MaxLength { get; set; } = TaskComment.BodyMaxLength;

    /// <summary>Number of comments returned per page.</summary>
    public int PageSize { get; set; } = 10;
}

/// <summary>Validated at startup (ValidateOnStart): a bad value stops the app instead of failing requests later.</summary>
public class CommentsOptionsValidator : IValidateOptions<CommentsOptions>
{
    public ValidateOptionsResult Validate(string? name, CommentsOptions options)
    {
        var errors = new List<string>();

        if (options.MaxLength < 1 || options.MaxLength > TaskComment.BodyMaxLength)
            errors.Add($"{CommentsOptions.SectionName}:MaxLength must be between 1 and {TaskComment.BodyMaxLength} (the database column size), but was {options.MaxLength}.");

        if (options.PageSize < 1 || options.PageSize > CommentsOptions.MaxPageSize)
            errors.Add($"{CommentsOptions.SectionName}:PageSize must be between 1 and {CommentsOptions.MaxPageSize}, but was {options.PageSize}.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
