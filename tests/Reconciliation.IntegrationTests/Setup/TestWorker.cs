using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reconciliation.Application;
using Reconciliation.Infrastructure;

namespace Reconciliation.IntegrationTests.Setup;

/// <summary>
/// A worker inside the test process: the registrations of the real one, with short pauses. Its log goes to the output
/// of the test, which is shown when the test fails.
/// </summary>
public sealed class TestWorker : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly LogLines _log;

    private TestWorker(IHost host, LogLines log)
    {
        _host = host;
        _log = log;
    }

    public IEnumerable<string> Log => _log.Lines;

    /// <summary>What every worker of the tests uses: three attempts, short pauses, small batches.</summary>
    public static Dictionary<string, string?> Settings(TestSystem system, params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Reconciliation"] = system.DatabaseConnectionString,
            ["ConnectionStrings:RabbitMq"] = system.RabbitMqConnectionString,
            ["Reconciliation:BatchSize"] = "50",
            ["Reconciliation:RetryDelays:0"] = "00:00:01",
            ["Reconciliation:RetryDelays:1"] = "00:00:02",
        };
        foreach (var (key, value) in settings)
        {
            values[$"Reconciliation:{key}"] = value;
        }

        return values;
    }

    public static async Task<TestWorker> StartAsync(TestSystem system, params (string Key, string Value)[] settings)
    {
        var builder = Host.CreateEmptyApplicationBuilder(settings: null);
        var log = new LogLines(TestContext.Current.TestOutputHelper);
        builder.Configuration.AddInMemoryCollection(Settings(system, settings));
        builder.Logging.AddProvider(log).AddFilter("Microsoft", LogLevel.Warning);

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddMessaging(builder.Configuration);

        var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        return new TestWorker(host, log);
    }

    /// <summary>A normal shutdown, as in a deployment.</summary>
    public Task StopAsync() => _host.StopAsync(CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _host.Dispose();
    }

    private sealed class LogLines(ITestOutputHelper? output) : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = $"{logLevel}: {formatter(state, exception)} {exception?.Message}";
            Lines.Enqueue(line);
            output?.WriteLine(line);
        }

        public void Dispose()
        {
        }
    }
}
