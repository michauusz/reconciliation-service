using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reconciliation.Application.Documents;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Suppliers;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Reconciliation";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = RequiredConnectionString(configuration, ConnectionStringName);

        // Writes go through EF Core and the domain model, reads through Dapper and plain SQL.
        services.AddDbContext<ReconciliationDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IReconciliationRunRepository, ReconciliationRunRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IDocumentReader, DocumentReader>();
        services.TryAddSingleton(TimeProvider.System); // for the outbox; the data generator does not call AddApplication
        services.AddScoped<IOutbox, Outbox>();
        services.AddSingleton<IReconciliationRunQueries>(new ReconciliationRunQueries(connectionString));

        return services;
    }

    private static string RequiredConnectionString(IConfiguration configuration, string name)
    {
        var connectionString = configuration.GetConnectionString(name);

        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException($"Connection string '{name}' is missing. Set ConnectionStrings__{name}.")
            : connectionString;
    }
}
