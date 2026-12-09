using FinanceFlow.Application.Categories;
using FinanceFlow.Application.Transactions;
using FinanceFlow.Application.Transactions.Import;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinanceFlow.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the application use cases.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<CategoryService>();
        services.AddScoped<TransactionService>();
        services.AddScoped<TransactionImportService>();

        return services;
    }
}
