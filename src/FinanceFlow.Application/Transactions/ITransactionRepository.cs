using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Stores and loads transactions. Implemented by the Infrastructure layer.
/// </summary>
/// <remarks>
/// Writes throw <see cref="PersistenceConflictException"/> when the database rejects them.
/// </remarks>
public interface ITransactionRepository
{
    /// <summary>Adds the transaction and saves it.</summary>
    Task AddAsync(Transaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Adds all the transactions and saves them in a single unit of work: either every transaction is
    /// stored or, when saving fails, none is.
    /// </summary>
    Task AddRangeAsync(IReadOnlyCollection<Transaction> transactions, CancellationToken cancellationToken);

    /// <summary>Returns the transaction, or <see langword="null"/> when it does not exist.</summary>
    Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the transaction for changing, or <see langword="null"/> when it does not exist.
    /// Changes made to it are saved by <see cref="SaveChangesAsync"/>.
    /// </summary>
    Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Saves changes made to transactions loaded with <see cref="GetForUpdateAsync"/>.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Deletes the transaction.</summary>
    /// <returns><see langword="true"/> when it was deleted; <see langword="false"/> when it did not exist.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of the transactions that match <paramref name="filter"/>, newest transaction date first,
    /// and how many transactions match in total. Filtering happens in the database, before paging and counting.
    /// </summary>
    Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
        TransactionFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken);
}
