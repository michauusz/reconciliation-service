using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Reconciliation";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is missing. Set ConnectionStrings__{ConnectionStringName}.");

        services.AddDbContext<ReconciliationDbContext>(options => options.UseSqlServer(connectionString));

        return services;
    }
}
