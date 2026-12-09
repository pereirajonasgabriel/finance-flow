using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceFlow.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Name of the connection string read from configuration.</summary>
    public const string ConnectionStringName = "FinanceFlow";

    /// <summary>
    /// Registers the infrastructure services, including the PostgreSQL <see cref="FinanceFlowDbContext"/>.
    /// </summary>
    /// <remarks>
    /// The connection string is read from <c>ConnectionStrings:FinanceFlow</c>. It is intentionally not
    /// stored in appsettings files: provide it through user secrets or the
    /// <c>ConnectionStrings__FinanceFlow</c> environment variable.
    /// </remarks>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. Set it with user secrets "
                + $"or the 'ConnectionStrings__{ConnectionStringName}' environment variable. See README.md.");
        }

        services.AddDbContext<FinanceFlowDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();

        return services;
    }
}
