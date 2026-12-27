using System.Net.Http.Headers;
using System.Text;
using Reconciliation.IntegrationTests.Setup;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Containers))]

namespace Reconciliation.IntegrationTests.Setup;

/// <summary>
/// One SQL Server and one RabbitMQ for all tests, removed when the tests end. Starting them takes most of the time,
/// so the tests share them, but every test has its own database and its own virtual host. See TestSystem.
/// </summary>
public sealed class Containers : IAsyncLifetime
{
    private const int ManagementPort = 15672;
    private const string RabbitMqUser = "test";
    private const string RabbitMqPassword = "test";

    // The same versions as in docker-compose.yml.
    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04").Build();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.4.2-management")
        .WithUsername(RabbitMqUser)
        .WithPassword(RabbitMqPassword)
        .WithPortBinding(ManagementPort, assignRandomHostPort: true)
        .Build();

    public string SqlServerConnectionString => _sqlServer.GetConnectionString();

    /// <summary>The management API of RabbitMQ.</summary>
    public HttpClient RabbitMqManagement { get; } = new();

    public string RabbitMqConnectionString(string virtualHost) =>
        $"amqp://{RabbitMqUser}:{RabbitMqPassword}@{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(5672)}/{virtualHost}";

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_sqlServer.StartAsync(), _rabbitMq.StartAsync());

        RabbitMqManagement.BaseAddress = new Uri($"http://{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(ManagementPort)}/api/");
        RabbitMqManagement.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{RabbitMqUser}:{RabbitMqPassword}")));
    }

    public async ValueTask DisposeAsync()
    {
        RabbitMqManagement.Dispose();
        await _sqlServer.DisposeAsync();
        await _rabbitMq.DisposeAsync();
    }
}
