using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="ITransactionRepository"/>.
/// </summary>
internal sealed class TransactionRepository(FinanceFlowDbContext dbContext) : ITransactionRepository
{
    public async Task AddAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        dbContext.Transactions.Add(transaction);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Transactions
            .AsNoTracking()
            .FirstOrDefaultAsync(transaction => transaction.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var totalCount = await dbContext.Transactions.CountAsync(cancellationToken).ConfigureAwait(false);

        // Id is a time-ordered UUID v7, so it makes the order stable when dates are equal.
        var items = await dbContext.Transactions
            .AsNoTracking()
            .OrderByDescending(transaction => transaction.TransactionDate)
            .ThenByDescending(transaction => transaction.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return (items, totalCount);
    }
}
