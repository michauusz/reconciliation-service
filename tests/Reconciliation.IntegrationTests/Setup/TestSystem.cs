using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Application.Runs.GetRun;
using Reconciliation.DataGenerator;
using Reconciliation.Domain.Runs;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.IntegrationTests.Setup;

/// <summary>
/// The whole system for one test: an empty database, an empty virtual host, the real API and as many workers as
/// the test starts.
/// </summary>
public sealed class TestSystem : IAsyncDisposable
{
    public const string RequestQueue = "reconciliation-requested";
    public const string DeadLetterQueue = "reconciliation-requested.dead";

    private const string RunsPath = "/api/reconciliation-runs";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _rabbitMqManagement;
    private readonly string _virtualHost;
    private readonly WebApplicationFactory<Program> _api;
    private readonly List<TestWorker> _workers = [];

    private TestSystem(string name, string databaseConnectionString, Containers containers)
    {
        DatabaseConnectionString = databaseConnectionString;
        RabbitMqConnectionString = containers.RabbitMqConnectionString(name);
        _rabbitMqManagement = containers.RabbitMqManagement;
        _virtualHost = name;
        _api = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("ConnectionStrings:Reconciliation", databaseConnectionString));
        Api = _api.CreateClient();
    }

    public string DatabaseConnectionString { get; }

    public string RabbitMqConnectionString { get; }

    public HttpClient Api { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<TestSystem> CreateAsync(Containers containers)
    {
        var name = $"test-{Guid.NewGuid():N}";
        var database = new SqlConnectionStringBuilder(containers.SqlServerConnectionString) { InitialCatalog = name };

        var system = new TestSystem(name, database.ConnectionString, containers);
        await system.CreateVirtualHostAsync();
        await using var db = system.OpenDatabase();
        await db.Database.MigrateAsync(Token);

        return system;
    }

    public async Task CreateVirtualHostAsync() =>
        (await _rabbitMqManagement.PutAsync($"vhosts/{_virtualHost}", content: null, Token)).EnsureSuccessStatusCode();

    /// <summary>For this test it is as if RabbitMQ was gone: all connections end, and there can be no new ones.</summary>
    public async Task DeleteVirtualHostAsync() =>
        (await _rabbitMqManagement.DeleteAsync($"vhosts/{_virtualHost}", Token)).EnsureSuccessStatusCode();

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.DisposeAsync();
        }

        Api.Dispose();
        await _api.DisposeAsync();
    }

    public ReconciliationDbContext OpenDatabase() =>
        new(new DbContextOptionsBuilder<ReconciliationDbContext>().UseSqlServer(DatabaseConnectionString).Options);

    /// <param name="settings">Settings of the section "Reconciliation" that differ from the defaults for tests.</param>
    public async Task<TestWorker> StartWorkerAsync(params (string Key, string Value)[] settings)
    {
        var worker = await TestWorker.StartAsync(this, settings);
        _workers.Add(worker);
        return worker;
    }

    public async Task SaveAsync(params IEnumerable<object> entities)
    {
        await using var db = OpenDatabase();
        db.AddRange(entities);
        await db.SaveChangesAsync(Token);
    }

    public Task SaveAsync(Dataset dataset) => SaveAsync([.. dataset.Suppliers, .. dataset.Orders, .. dataset.Invoices]);

    /// <summary>Requests a run over HTTP, like a client does.</summary>
    public async Task<Guid> RequestRunAsync(DateOnly from, DateOnly to, Guid? supplierId = null)
    {
        var response = await Api.PostAsJsonAsync(RunsPath, new { periodFrom = from, periodTo = to, supplierId }, Token);
        response.EnsureSuccessStatusCode();
        return Guid.Parse(response.Headers.Location!.ToString().Split('/')[^1]);
    }

    public Task<Guid> RequestRunAsync() => RequestRunAsync(DatasetGenerator.PeriodFrom, DatasetGenerator.PeriodTo);

    public async Task<T> GetAsync<T>(string url) => (await Api.GetFromJsonAsync<T>(url, _json, Token))!;

    public Task<RunDetails> GetRunAsync(Guid runId) => GetAsync<RunDetails>($"{RunsPath}/{runId}");

    public Task<RunResults> GetResultsAsync(Guid runId, string query = "") => GetAsync<RunResults>($"{RunsPath}/{runId}/results{query}");

    public async Task<IReadOnlyList<ResultDetails>> GetAllResultsAsync(Guid runId)
    {
        var results = new List<ResultDetails>();
        for (var page = 1; ; page++)
        {
            var next = await GetResultsAsync(runId, $"?page={page}&pageSize=200");
            results.AddRange(next.Results.Items);
            if (next.Results.Items.Count == 0)
            {
                return results;
            }
        }
    }

    /// <summary>Asks for the status until the run is Completed or Failed, like a client does.</summary>
    public async Task<RunDetails> WaitForEndAsync(Guid runId)
    {
        await WaitUntilAsync($"run {runId} ends", async () => (await GetRunAsync(runId)).Status is RunStatus.Completed or RunStatus.Failed);
        return await GetRunAsync(runId);
    }

    /// <summary>Puts a message straight into the request queue, past the outbox. The queue must exist.</summary>
    public async Task PublishAsync(string body)
    {
        await using var connection = await ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Token);
        await channel.BasicPublishAsync(exchange: "", RequestQueue, Encoding.UTF8.GetBytes(body), Token);
    }

    public Task PublishAsync(Guid runId) => PublishAsync($$"""{"runId":"{{runId}}"}""");

    /// <summary>Takes the messages out of the dead letter queue, waiting for the first <paramref name="count"/> of them.</summary>
    public async Task<IReadOnlyList<string>> TakeDeadLettersAsync(int count)
    {
        await using var connection = await ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Token);
        var messages = new List<string>();

        await WaitUntilAsync($"there are {count} dead letters", async () =>
        {
            while (await channel.BasicGetAsync(DeadLetterQueue, autoAck: true, Token) is { } message)
            {
                messages.Add(Encoding.UTF8.GetString(message.Body.Span));
            }

            return messages.Count >= count;
        });

        return messages;
    }

    public async Task DeleteQueueAsync(string queue)
    {
        await using var connection = await ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Token);
        await channel.QueueDeleteAsync(queue, cancellationToken: Token);
    }

    public async Task<bool> RequestQueueExistsAsync()
    {
        await using var connection = await ConnectToRabbitMqAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Token);
        try
        {
            await channel.QueueDeclarePassiveAsync(RequestQueue, Token);
            return true;
        }
        catch (OperationInterruptedException)
        {
            return false; // RabbitMQ answers with an error and closes the channel
        }
    }

    /// <summary>What RabbitMQ says about a queue.</summary>
    public Task<JsonElement> GetQueueAsync(string queue) =>
        _rabbitMqManagement.GetFromJsonAsync<JsonElement>($"queues/{_virtualHost}/{queue}", Token);

    public Task<JsonElement> GetConsumersAsync() => _rabbitMqManagement.GetFromJsonAsync<JsonElement>($"consumers/{_virtualHost}", Token);

    public static async Task WaitUntilAsync(string what, Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        while (!await condition())
        {
            Assert.False(timeout.IsCancellationRequested, $"Waited {_timeout.TotalSeconds} seconds until {what}.");
            await Task.Delay(100, Token);
        }
    }

    private Task<IConnection> ConnectToRabbitMqAsync() =>
        new ConnectionFactory { Uri = new Uri(RabbitMqConnectionString) }.CreateConnectionAsync(Token);
}
