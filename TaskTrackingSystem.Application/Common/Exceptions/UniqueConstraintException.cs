namespace TaskTrackingSystem.Application.Common.Exceptions;

/// <summary>
/// A save was rejected by a unique index (e.g. two concurrent requests with the same idempotency key).
/// Raised by the persistence layer so handlers can react without depending on EF Core or SQL Server.
/// </summary>
public class UniqueConstraintException : Exception
{
    public UniqueConstraintException(Exception innerException)
        : base("A record with the same unique key already exists.", innerException) { }
}
