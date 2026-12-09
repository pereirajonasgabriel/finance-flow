using FinanceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FinanceFlow.IntegrationTests;

/// <summary>
/// A database of its own, so migrations can be applied step by step without affecting other tests.
/// </summary>
public sealed class MigrationDatabase : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>
/// Checks that the AddCategories migration keeps the categories already stored as free text.
/// </summary>
public class AddCategoriesMigrationTests(MigrationDatabase database) : IClassFixture<MigrationDatabase>
{
    private const string InitialCreate = "InitialCreate";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Up_CreatesOneCategoryPerDistinctNameAndLinksTransactions_Down_RestoresText()
    {
        await using var dbContext = CreateDbContext();
        var migrator = dbContext.GetService<IMigrator>();
        await migrator.MigrateAsync(InitialCreate, CancellationToken);

        // Old schema: free-text category. "Food" is the spelling of the oldest transaction of that group.
        await ExecuteAsync(
            """
            INSERT INTO transactions (id, description, amount, currency, transaction_date, category, created_at) VALUES
              ('00000000-0000-0000-0000-000000000001', 'Market',   10, 'BRL', '2026-12-01', 'Food',   '2026-12-01T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000002', 'Bakery',   20, 'BRL', '2026-12-02', 'food ',  '2026-12-02T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000003', 'Lunch',    30, 'BRL', '2026-12-03', ' FOOD',  '2026-12-03T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000004', 'Landlord', 40, 'BRL', '2026-12-04', 'Rent',   '2026-12-04T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000005', 'Empty',    50, 'BRL', '2026-12-05', '',       '2026-12-05T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000006', 'Blank',    60, 'BRL', '2026-12-06', '   ',    '2026-12-06T10:00:00Z'),
              ('00000000-0000-0000-0000-000000000007', 'None',     70, 'BRL', '2026-12-07', NULL,     '2026-12-07T10:00:00Z');
            """);

        await migrator.MigrateAsync(cancellationToken: CancellationToken);

        var categories = await QueryAsync("SELECT name FROM categories ORDER BY name");
        Assert.Equal(["Food", "Rent"], categories);

        var links = await QueryAsync(
            """
            SELECT t.description || '=' || coalesce(c.name, '(none)')
            FROM transactions t LEFT JOIN categories c ON c.id = t.category_id
            ORDER BY t.id
            """);
        Assert.Equal(
            ["Market=Food", "Bakery=Food", "Lunch=Food", "Landlord=Rent", "Empty=(none)", "Blank=(none)", "None=(none)"],
            links);

        // Down: the text column comes back, holding each transaction's category name.
        await migrator.MigrateAsync(InitialCreate, CancellationToken);

        var restored = await QueryAsync(
            "SELECT description || '=' || coalesce(category, '(null)') FROM transactions ORDER BY id");
        Assert.Equal(
            ["Market=Food", "Bakery=Food", "Lunch=Food", "Landlord=Rent", "Empty=(null)", "Blank=(null)", "None=(null)"],
            restored);
    }

    private FinanceFlowDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<FinanceFlowDbContext>().UseNpgsql(database.ConnectionString).Options);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);

        var values = new List<string>();
        while (await reader.ReadAsync(CancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
