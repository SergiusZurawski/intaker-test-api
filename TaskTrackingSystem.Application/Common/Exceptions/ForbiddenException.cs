namespace TaskTrackingSystem.Application.Common.Exceptions;

/// <summary>The user can see the resource but is not allowed to perform this action on it (HTTP 403).</summary>
public class ForbiddenException : Exception
{
    public ForbiddenException(string message) : base(message) { }
}
