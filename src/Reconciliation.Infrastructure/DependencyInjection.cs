using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Suppliers;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Reconciliation";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is missing. Set ConnectionStrings__{ConnectionStringName}.");
        }

        // Writes go through EF Core and the domain model, reads through Dapper and plain SQL.
        services.AddDbContext<ReconciliationDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IReconciliationRunRepository, ReconciliationRunRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddSingleton<IReconciliationRunQueries>(new ReconciliationRunQueries(connectionString));

        return services;
    }
}
