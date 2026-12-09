using FinanceFlow.Application;
using FinanceFlow.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// Translates PostgreSQL constraint violations into <see cref="PersistenceConflictException"/>.
/// </summary>
internal static class DatabaseConstraintErrors
{
    /// <summary>
    /// Saves the changes, turning a violation of a known constraint into a <see cref="PersistenceConflictException"/>.
    /// Any other error is rethrown unchanged.
    /// </summary>
    public static async Task SaveChangesTranslatingConflictsAsync(this DbContext dbContext, CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // The UPDATE or DELETE affected no row: someone else deleted it after it was loaded.
            throw new PersistenceConflictException(PersistenceConflict.RecordNotFound, exception);
        }
        catch (DbUpdateException exception) when (TryGetConflict(exception) is { } conflict)
        {
            throw new PersistenceConflictException(conflict, exception);
        }
    }

    private static PersistenceConflict? TryGetConflict(DbUpdateException exception) =>
        exception.InnerException switch
        {
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: CategoryConfiguration.NameUniqueIndex }
                => PersistenceConflict.DuplicateCategoryName,

            // ON DELETE RESTRICT reports 23001 when a category that transactions reference is deleted.
            PostgresException { SqlState: PostgresErrorCodes.RestrictViolation, ConstraintName: TransactionConfiguration.CategoryForeignKey }
                => PersistenceConflict.CategoryInUse,

            // 23503 on INSERT/UPDATE of a transaction: the referenced category does not exist.
            PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation, ConstraintName: TransactionConfiguration.CategoryForeignKey }
                => PersistenceConflict.CategoryNotFound,

            _ => null,
        };
}
