using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Suppliers;

namespace Reconciliation.UnitTests.Api;

/// <summary>
/// The real API in memory: routing, JSON, validation, handlers and error responses all run.
/// Only the database is replaced. Tests with a real SQL Server come with the integration tests.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public IReconciliationRunRepository Runs { get; } = Substitute.For<IReconciliationRunRepository>();

    public IReconciliationRunQueries Queries { get; } = Substitute.For<IReconciliationRunQueries>();

    public ISupplierRepository Suppliers { get; } = Substitute.For<ISupplierRepository>();

    public LogCollector Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development, so the tests see the error responses that real clients get.
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Reconciliation", "Server=unused");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services => services
            .AddSingleton(Runs)
            .AddSingleton(Queries)
            .AddSingleton(Suppliers));
    }
}
