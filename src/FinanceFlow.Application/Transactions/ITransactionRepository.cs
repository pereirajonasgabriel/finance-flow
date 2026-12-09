using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.Application.Transactions;

/// <summary>
/// Stores and loads transactions. Implemented by the Infrastructure layer.
/// </summary>
public interface ITransactionRepository
{
    /// <summary>Adds the transaction and saves it.</summary>
    Task AddAsync(Transaction transaction, CancellationToken cancellationToken);

    /// <summary>Returns the transaction, or <see langword="null"/> when it does not exist.</summary>
    Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of transactions, newest transaction date first, and the total count.
    /// </summary>
    Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
        int skip,
        int take,
        CancellationToken cancellationToken);
}
