using FinanceFlow.Application;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Transactions;

namespace FinanceFlow.UnitTests.Application;

/// <summary>
/// Keeps transactions in a list. Mirrors the ordering of the real repository: newest date first.
/// </summary>
internal sealed class InMemoryTransactionRepository : ITransactionRepository
{
    public List<Transaction> Items { get; } = [];

    /// <summary>The offset received by the last <see cref="ListAsync"/> call.</summary>
    public int LastSkip { get; private set; }

    /// <summary>When set, the next <see cref="AddAsync"/> throws this conflict, as the database would.</summary>
    public PersistenceConflict? ConflictOnNextAdd { get; set; }

    public Transaction Seed(string description, DateOnly date)
    {
        var transaction = Transaction.Create(description, 10m, "BRL", date, null, SeedCreatedAt);
        Items.Add(transaction);
        return transaction;
    }

    public Task AddAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        if (ConflictOnNextAdd is { } conflict)
        {
            ConflictOnNextAdd = null;
            throw new PersistenceConflictException(conflict);
        }

        Items.Add(transaction);
        return Task.CompletedTask;
    }

    public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(transaction => transaction.Id == id));

    /// <summary>When set, the next <see cref="SaveChangesAsync"/> throws this conflict, as the database would.</summary>
    public PersistenceConflict? ConflictOnNextSave { get; set; }

    public int SaveCount { get; private set; }

    public Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        GetByIdAsync(id, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (ConflictOnNextSave is { } conflict)
        {
            ConflictOnNextSave = null;
            throw new PersistenceConflictException(conflict);
        }

        SaveCount++;
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.RemoveAll(transaction => transaction.Id == id) > 0);

    /// <summary>The filter received by the last <see cref="ListAsync"/> call.</summary>
    public TransactionFilter? LastFilter { get; private set; }

    public Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListAsync(
        TransactionFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        // EF Core rejects a negative offset; LINQ to Objects would silently treat it as 0 and hide the bug.
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        LastSkip = skip;
        LastFilter = filter;

        // Mirrors the filters of the real repository, which applies them in SQL before counting and paging.
        var matching = Items
            .Where(transaction => filter.From is not { } from || transaction.TransactionDate >= from)
            .Where(transaction => filter.To is not { } to || transaction.TransactionDate <= to)
            .Where(transaction => filter.CategoryId is not { } categoryId || transaction.CategoryId == categoryId)
            .Where(transaction => filter.Currency is not { } currency || transaction.Currency == currency)
            .ToList();

        IReadOnlyList<Transaction> page =
        [
            .. matching
                .OrderByDescending(transaction => transaction.TransactionDate)
                .ThenByDescending(transaction => transaction.Id)
                .Skip(skip)
                .Take(take),
        ];

        return Task.FromResult((page, matching.Count));
    }

    /// <summary>Number of <see cref="AddRangeAsync"/> calls: an import must save everything in one call.</summary>
    public int AddRangeCount { get; private set; }

    /// <summary>When set, the next <see cref="AddRangeAsync"/> throws this, as a failing database would.</summary>
    public Exception? FailOnNextAddRange { get; set; }

    public Task AddRangeAsync(IReadOnlyCollection<Transaction> transactions, CancellationToken cancellationToken)
    {
        if (FailOnNextAddRange is { } failure)
        {
            FailOnNextAddRange = null;
            throw failure;
        }

        AddRangeCount++;
        Items.AddRange(transactions);
        return Task.CompletedTask;
    }

    private static readonly DateTimeOffset SeedCreatedAt = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
}
