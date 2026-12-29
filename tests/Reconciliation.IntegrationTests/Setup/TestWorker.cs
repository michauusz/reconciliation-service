using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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

    /// <summary>Every line starts with the id of its trace and the id of its run, if they are known.</summary>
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

    /// <summary>The real program in a process of its own, with the settings of the other test workers.</summary>
    public static ProcessStartInfo Program(TestSystem system, params (string Key, string Value)[] settings)
    {
        // Next to the tests lie only the files that ASP.NET Core does not bring, so the worker runs with the framework of the tests.
        const string tests = "Reconciliation.IntegrationTests";
        var start = new ProcessStartInfo("dotnet",
        [
            "exec", "--runtimeconfig", InTestFolder($"{tests}.runtimeconfig.json"), "--depsfile", InTestFolder($"{tests}.deps.json"),
            InTestFolder("Reconciliation.Worker.dll"),
        ])
        {
            WorkingDirectory = Path.GetTempPath(), // away from appsettings.json: the settings below are complete
        };
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0"; // any free port for the health endpoints
        foreach (var (key, value) in Settings(system, settings))
        {
            start.Environment[key.Replace(":", "__")] = value;
        }

        return start;

        static string InTestFolder(string file) => Path.Combine(AppContext.BaseDirectory, file);
    }

    /// <summary>What /health/ready of the worker would answer.</summary>
    public async Task<bool> IsReadyAsync() =>
        (await _host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken)).Status
        == HealthStatus.Healthy;

    /// <summary>A normal shutdown, as in a deployment.</summary>
    public Task StopAsync() => _host.StopAsync(CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _host.Dispose();
    }

    private sealed class LogLines(ITestOutputHelper? output) : ILoggerProvider, ILogger, ISupportExternalScope
    {
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public ConcurrentQueue<string> Lines { get; } = [];

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => _scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = $"{Activity.Current?.TraceId} {RunId()} {logLevel}: {formatter(state, exception)} {exception?.Message}";
            Lines.Enqueue(line);
            output?.WriteLine(line);
        }

        private object? RunId()
        {
            object? runId = null;
            _scopes.ForEachScope((scope, _) => runId = (scope as IReadOnlyDictionary<string, object>)?.GetValueOrDefault("RunId") ?? runId, state: 0);
            return runId;
        }

        public void Dispose()
        {
        }
    }
}
