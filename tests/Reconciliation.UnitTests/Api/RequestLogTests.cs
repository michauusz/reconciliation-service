using System.Collections.Concurrent;
using System.Net;
using System.Text;
using AwesomeAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Reconciliation.Domain.Runs;
using Serilog.Core;
using Serilog.Events;

namespace Reconciliation.UnitTests.Api;

/// <summary>What Serilog gets to write, with all its properties.</summary>
public sealed class RequestLogTests : IDisposable
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";

    private readonly ApiFactory _factory = new();
    private readonly Sink _log = new();
    private readonly HttpClient _client;

    public RequestLogTests() => _client = _factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(_log)))
        .CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Request_that_creates_a_run_is_logged_with_the_run_and_the_trace_of_the_caller()
    {
        ReconciliationRun? saved = null;
        _factory.Runs.Add(Arg.Do<ReconciliationRun>(run => saved = run));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/reconciliation-runs");
        request.Headers.Add("traceparent", $"00-{TraceId}-b7ad6b7169203331-01");
        request.Content = new StringContent("""{ "periodFrom": "2026-03-01", "periodTo": "2026-03-31" }""", Encoding.UTF8, "application/json");

        await SendAsync(request);

        var line = await RequestLineAsync();
        line.TraceId.ToString().Should().Be(TraceId);
        line.Properties["RunId"].ToString().Should().Be(saved!.Id.ToString());
        line.Properties["Application"].ToString().Should().Be("\"Reconciliation.Api\"");
        line.Level.Should().Be(LogEventLevel.Information);
    }

    [Fact]
    public async Task Our_own_errors_are_logged_as_errors_with_the_run_that_was_asked_for()
    {
        var runId = Guid.NewGuid();
        _factory.Queries.GetRunAsync(runId, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException());

        await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/reconciliation-runs/{runId}"));

        var line = await RequestLineAsync();
        line.Level.Should().Be(LogEventLevel.Error);
        line.Properties["StatusCode"].ToString().Should().Be("500");
        line.Properties["RunId"].ToString().Should().Be(runId.ToString());
    }

    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/health/ready", HttpStatusCode.ServiceUnavailable)]
    public async Task Questions_about_health_do_not_fill_the_log(string path, HttpStatusCode status)
    {
        (await SendAsync(new HttpRequestMessage(HttpMethod.Get, path))).Should().Be(status, "there is no database in this test");

        await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/unknown")); // when this one is logged, the first one would be too

        (await RequestLineAsync()).Properties["RequestPath"].ToString().Should().Be("\"/unknown\"");
        _log.Events.Should().OnlyContain(e => e.Exception == null);
    }

    // The line is written after the client has its answer.
    private async Task<LogEvent> RequestLineAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!_log.Events.Any(IsRequest))
        {
            await Task.Delay(10, timeout.Token);
        }

        return _log.Events.Should().ContainSingle(e => IsRequest(e)).Subject;
    }

    private static bool IsRequest(LogEvent line) => line.Properties.ContainsKey("StatusCode");

    private async Task<HttpStatusCode> SendAsync(HttpRequestMessage request)
    {
        using var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private sealed class Sink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}
