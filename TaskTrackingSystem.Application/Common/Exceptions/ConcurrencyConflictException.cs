namespace TaskTrackingSystem.Application.Common.Exceptions;

/// <summary>
/// The record was changed by someone else since the client read it (optimistic concurrency, HTTP 409).
/// Raised by the persistence layer when the row version sent by the client no longer matches.
/// </summary>
public class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message, Exception? innerException = null)
        : base(message, innerException) { }
}
