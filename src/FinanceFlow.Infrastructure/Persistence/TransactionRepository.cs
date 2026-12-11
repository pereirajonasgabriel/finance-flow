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
        TransactionFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // Each filter adds a WHERE condition only when it is set. Nothing runs until CountAsync/ToListAsync, so
        // both the count and the page are computed by PostgreSQL on the filtered rows.
        var query = dbContext.Transactions.AsQueryable();

        if (filter.From is { } from)
        {
            query = query.Where(transaction => transaction.TransactionDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(transaction => transaction.TransactionDate <= to);
        }

        if (filter.CategoryId is { } categoryId)
        {
            query = query.Where(transaction => transaction.CategoryId == categoryId);
        }

        // Currencies are stored upper-case (the domain normalizes them), and the filter is upper-cased too,
        // so a plain equality is case-insensitive for the caller.
        if (filter.Currency is { } currency)
        {
            query = query.Where(transaction => transaction.Currency == currency);
        }

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        // Id is a time-ordered UUID v7, so it makes the order stable when dates are equal.
        var items = await query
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
