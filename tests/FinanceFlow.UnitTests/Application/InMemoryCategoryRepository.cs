using FinanceFlow.Application;
using FinanceFlow.Application.Categories;
using FinanceFlow.Domain.Categories;

namespace FinanceFlow.UnitTests.Application;

/// <summary>
/// Keeps categories in a list. Compares names ignoring case, like the database collation.
/// </summary>
internal sealed class InMemoryCategoryRepository : ICategoryRepository
{
    public List<Category> Items { get; } = [];

    /// <summary>Ids treated as referenced by transactions.</summary>
    public HashSet<Guid> InUse { get; } = [];

    /// <summary>
    /// When set, the next write throws this conflict, as if a concurrent request had won the race
    /// after the service's own check passed.
    /// </summary>
    public PersistenceConflict? ConflictOnNextWrite { get; set; }

    public int SaveCount { get; private set; }

    public Category Seed(string name)
    {
        var category = Category.Create(name, DateTimeOffset.UnixEpoch);
        Items.Add(category);
        return category;
    }

    public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(category => category.Id == id));

    public Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Category>>(
            [.. Items.OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase)]);

    public Task<bool> NameExistsAsync(string name, Guid? excludingId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.Any(category =>
            string.Equals(category.Name, name, StringComparison.OrdinalIgnoreCase) && category.Id != excludingId));

    public Task<bool> IsInUseAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(InUse.Contains(id));

    public Task AddAsync(Category category, CancellationToken cancellationToken)
    {
        ThrowConflictIfRequested();
        Items.Add(category);
        SaveCount++;
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        ThrowConflictIfRequested();
        SaveCount++;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Category category, CancellationToken cancellationToken)
    {
        ThrowConflictIfRequested();
        Items.Remove(category);
        SaveCount++;
        return Task.CompletedTask;
    }

    private void ThrowConflictIfRequested()
    {
        if (ConflictOnNextWrite is { } conflict)
        {
            ConflictOnNextWrite = null;
            throw new PersistenceConflictException(conflict);
        }
    }
}
