using FinanceFlow.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinanceFlow.Infrastructure.Persistence;

/// <summary>
/// The EF Core unit of work and entry point to the FinanceFlow PostgreSQL database.
/// </summary>
public sealed class FinanceFlowDbContext(DbContextOptions<FinanceFlowDbContext> options) : DbContext(options)
{
    public DbSet<Transaction> Transactions => Set<Transaction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceFlowDbContext).Assembly);
    }
}
