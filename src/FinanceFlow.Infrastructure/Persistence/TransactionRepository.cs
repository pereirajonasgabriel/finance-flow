using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="ITransactionRepository"/>.
/// </summary>
internal sealed class TransactionRepository(FinanceFlowDbContext dbContext) : ITransactionRepository
{
    public Task AddAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        dbContext.Transactions.Add(transaction);
        return dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);
    }

    // One SaveChanges for the whole set: EF Core sends the INSERTs in batches inside one database transaction,
    // so a failure on any row rolls back every row of the set.
    public Task AddRangeAsync(IReadOnlyCollection<Transaction> transactions, CancellationToken cancellationToken)
    {
        dbContext.Transactions.AddRange(transactions);
        return dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);
    }

    public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Transactions
            .AsNoTracking()
            .Include(transaction => transaction.Category)
            .FirstOrDefaultAsync(transaction => transaction.Id == id, cancellationToken);

    // Tracked (no AsNoTracking): EF Core records the changes and SaveChanges issues an UPDATE of the
    // modified columns only. The category is included so the response can show its name.
    public Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Transactions
            .Include(transaction => transaction.Category)
            .FirstOrDefaultAsync(transaction => transaction.Id == id, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);

    // One "DELETE ... WHERE id = @id" without loading the row first. The number of deleted rows tells
    // whether the transaction existed. The category is never touched.
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await dbContext.Transactions
            .Where(transaction => transaction.Id == id)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        return deleted > 0;
    }

    public async Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var totalCount = await dbContext.Transactions.CountAsync(cancellationToken).ConfigureAwait(false);

        // Id is a time-ordered UUID v7, so it makes the order stable when dates are equal.
        var items = await dbContext.Transactions
            .AsNoTracking()
            .Include(transaction => transaction.Category)
            .OrderByDescending(transaction => transaction.TransactionDate)
            .ThenByDescending(transaction => transaction.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return (items, totalCount);
    }
}
