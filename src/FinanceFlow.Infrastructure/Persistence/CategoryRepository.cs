using FinanceFlow.Application.Categories;
using FinanceFlow.Domain.Categories;
using Microsoft.EntityFrameworkCore;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="ICategoryRepository"/>.
/// </summary>
/// <remarks>
/// The <c>name</c> column uses a case-insensitive collation, so comparisons and ordering on it in SQL
/// already ignore letter casing.
/// </remarks>
internal sealed class CategoryRepository(FinanceFlowDbContext dbContext) : ICategoryRepository
{
    public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Categories.FirstOrDefaultAsync(category => category.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.Categories
            .AsNoTracking()
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> NameExistsAsync(string name, Guid? excludingId, CancellationToken cancellationToken) =>
        dbContext.Categories.AnyAsync(
            category => category.Name == name && (excludingId == null || category.Id != excludingId),
            cancellationToken);

    public Task<bool> IsInUseAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Transactions.AnyAsync(transaction => transaction.CategoryId == id, cancellationToken);

    public Task AddAsync(Category category, CancellationToken cancellationToken)
    {
        dbContext.Categories.Add(category);
        return dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);

    public Task RemoveAsync(Category category, CancellationToken cancellationToken)
    {
        dbContext.Categories.Remove(category);
        return dbContext.SaveChangesTranslatingConflictsAsync(cancellationToken);
    }
}
