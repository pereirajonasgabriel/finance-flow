using FinanceFlow.Domain.Categories;
using FinanceFlow.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// The EF Core unit of work and entry point to the FinanceFlow PostgreSQL database.
/// </summary>
public sealed class FinanceFlowDbContext(DbContextOptions<FinanceFlowDbContext> options) : DbContext(options)
{
    /// <summary>
    /// A PostgreSQL ICU collation that compares text ignoring letter casing ("Food" equals "food") but not
    /// accents. Used by category names so that the unique index treats names differing only by case as duplicates.
    /// </summary>
    public const string CaseInsensitiveCollation = "case_insensitive";

    public DbSet<Transaction> Transactions => Set<Transaction>();

    public DbSet<Category> Categories => Set<Category>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // "und-u-ks-level2": the root locale, compared at strength level 2 (letters and accents, not case).
        modelBuilder.HasCollation(CaseInsensitiveCollation, locale: "und-u-ks-level2", provider: "icu", deterministic: false);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceFlowDbContext).Assembly);
    }
}
