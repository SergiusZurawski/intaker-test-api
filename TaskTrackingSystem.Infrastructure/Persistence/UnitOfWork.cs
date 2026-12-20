using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TaskTrackingSystem.Application.Common.Exceptions;
using TaskTrackingSystem.Domain.Repositories;

namespace TaskTrackingSystem.Infrastructure.Persistence;

public class UnitOfWork : IUnitOfWork
{
    // SQL Server: 2601 = duplicate key in unique index, 2627 = unique constraint violation.
    private static readonly int[] UniqueViolationErrorNumbers = [2601, 2627];

    private readonly ApplicationDbContext _context;

    public UnitOfWork(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // The UPDATE/DELETE matched no row: its rowversion changed since the client read it.
            throw new ConcurrencyConflictException(
                "This item was changed by someone else since you loaded it. Reload and try again.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && UniqueViolationErrorNumbers.Contains(sql.Number))
        {
            throw new UniqueConstraintException(ex);
        }
    }
}
