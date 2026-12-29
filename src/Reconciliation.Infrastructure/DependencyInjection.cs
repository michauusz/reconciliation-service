using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbitMQ.Client;
using Reconciliation.Application.Documents;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Reports;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Suppliers;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Reconciliation";
    public const string RabbitMqConnectionStringName = "RabbitMq";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = RequiredConnectionString(configuration, ConnectionStringName);

        // EF Core for the domain model, in the worker and for new runs. Dapper and plain SQL for what the API shows.
        services.AddDbContext<ReconciliationDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IReconciliationRunRepository, ReconciliationRunRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IDocumentReader, DocumentReader>();
        services.TryAddSingleton(TimeProvider.System); // for the outbox; the data generator does not call AddApplication
        services.AddScoped<IOutbox, Outbox>();
        services.AddSingleton<IReconciliationRunQueries>(new ReconciliationRunQueries(connectionString));
        services.AddSingleton<IReportQueries>(new ReportQueries(connectionString));
        services.AddHealthChecks().AddCheck("sql-server", new SqlServerHealthCheck(connectionString));

        return services;
    }

    /// <summary>
    /// Only for the worker. The API writes its messages to the outbox table and never talks to RabbitMQ,
    /// so it keeps accepting requests while RabbitMQ is down. That is why RabbitMQ counts only for the health of the worker.
    /// </summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IConnectionFactory>(new ConnectionFactory
        {
            Uri = new Uri(RequiredConnectionString(configuration, RabbitMqConnectionStringName)),
            AutomaticRecoveryEnabled = false, // see RabbitMqService
            // A connection that hangs is noticed after about three times as long. By default that would be three minutes,
            // in which the worker does nothing and still calls itself ready.
            RequestedHeartbeat = TimeSpan.FromSeconds(10),
            ClientProvidedName = "reconciliation-worker",
        });

        services.AddOptions<ReconciliationOptions>().ValidateOnStart();
        services.AddSingleton<RunMessageHandler>();
        services.AddHostedService<OutboxPublisher>();
        services.AddHostedService<ReconciliationRequestedConsumer>();
        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq");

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
