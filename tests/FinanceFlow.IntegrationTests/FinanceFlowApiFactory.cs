using FinanceFlow.Infrastructure;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// Runs the real API in memory against a throwaway PostgreSQL container, with the migrations applied.
/// </summary>
/// <remarks>Requires Docker. The container is removed when the tests finish.</remarks>
public sealed class FinanceFlowApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();

        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    /// <summary>Deletes every transaction, for tests that need an empty table.</summary>
    public async Task ClearTransactionsAsync()
    {
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FinanceFlowDbContext>();
        await dbContext.Transactions.ExecuteDeleteAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(
            $"ConnectionStrings:{DependencyInjection.ConnectionStringName}",
            _database.GetConnectionString());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<FinanceFlowApiFactory>
{
    public const string Name = "API";
}
