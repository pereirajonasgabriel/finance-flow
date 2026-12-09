using FinanceFlow.Application;
using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Domain.Categories;
using FinanceFlow.Domain.Transactions;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Proves that PostgreSQL itself enforces the category rules, even when the application's own checks
/// are skipped (as happens when two requests race), and that repositories translate the violations.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class CategoryDatabaseConstraintTests(FinanceFlowApiFactory factory)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Database_RejectsNamesDifferingOnlyByCase()
    {
        var name = $"Food {Guid.NewGuid():N}";
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>();
        dbContext.Categories.Add(Category.Create(name, Now));
        await dbContext.SaveChangesAsync(CancellationToken);

        dbContext.Categories.Add(Category.Create(name.ToUpperInvariant(), Now));
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync(CancellationToken));

        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgres.SqlState);
        Assert.Equal("ux_categories_name", postgres.ConstraintName);
    }

    [Fact]
    public async Task Repository_TranslatesDuplicateNameIntoConflict()
    {
        var name = $"Rent {Guid.NewGuid():N}";
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICategoryRepository>();
        await repository.AddAsync(Category.Create(name, Now), CancellationToken);

        // Skips NameExistsAsync, like a request that passed the check just before another one saved.
        var exception = await Assert.ThrowsAsync<PersistenceConflictException>(
            () => repository.AddAsync(Category.Create(name.ToLowerInvariant(), Now), CancellationToken));

        Assert.Equal(PersistenceConflict.DuplicateCategoryName, exception.Conflict);
    }

    [Fact]
    public async Task Repository_TranslatesDeletingCategoryInUseIntoConflict()
    {
        var categoryId = Guid.Empty;
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var category = Category.Create($"Bills {Guid.NewGuid():N}", Now);
            await setup.ServiceProvider.GetRequiredService<ICategoryRepository>().AddAsync(category, CancellationToken);
            await setup.ServiceProvider.GetRequiredService<ITransactionRepository>().AddAsync(
                Transaction.Create("Electricity", 90m, "BRL", new DateOnly(2026, 12, 3), category, Now),
                CancellationToken);
            categoryId = category.Id;
        }

        // A new scope, like a DELETE request: the transaction is not loaded in memory.
        await using var scope = factory.Services.CreateAsyncScope();
        var categories = scope.ServiceProvider.GetRequiredService<ICategoryRepository>();
        var loaded = (await categories.GetByIdAsync(categoryId, CancellationToken))!;

        // Skips IsInUseAsync: the restrictive foreign key is what refuses the delete.
        var exception = await Assert.ThrowsAsync<PersistenceConflictException>(
            () => categories.RemoveAsync(loaded, CancellationToken));

        Assert.Equal(PersistenceConflict.CategoryInUse, exception.Conflict);
    }

    [Fact]
    public async Task Repository_TranslatesTransactionWithDeletedCategoryIntoNotFound()
    {
        var categoryId = Guid.Empty;
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var category = Category.Create($"Temp {Guid.NewGuid():N}", Now);
            await setup.ServiceProvider.GetRequiredService<ICategoryRepository>().AddAsync(category, CancellationToken);
            categoryId = category.Id;
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var loaded = await scope.ServiceProvider.GetRequiredService<ICategoryRepository>()
            .GetByIdAsync(categoryId, CancellationToken);

        // Another request deletes the category after this one loaded it.
        await using (var other = factory.Services.CreateAsyncScope())
        {
            var otherRepository = other.ServiceProvider.GetRequiredService<ICategoryRepository>();
            await otherRepository.RemoveAsync((await otherRepository.GetByIdAsync(categoryId, CancellationToken))!, CancellationToken);
        }

        var exception = await Assert.ThrowsAsync<PersistenceConflictException>(
            () => scope.ServiceProvider.GetRequiredService<ITransactionRepository>().AddAsync(
                Transaction.Create("Late", 10m, "BRL", new DateOnly(2026, 12, 4), loaded, Now),
                CancellationToken));

        Assert.Equal(PersistenceConflict.CategoryNotFound, exception.Conflict);
    }
}
