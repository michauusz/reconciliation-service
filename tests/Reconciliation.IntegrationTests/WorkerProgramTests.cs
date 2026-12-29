using System.Diagnostics;
using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Reconciliation.IntegrationTests.Setup;

namespace Reconciliation.IntegrationTests;

/// <summary>The other tests build a worker of their own. This one checks what only the real program has: its log and its health endpoints.</summary>
public sealed class WorkerProgramTests(Containers containers) : IntegrationTest(containers)
{
    [Fact]
    public async Task Worker_writes_its_log_as_json_and_says_when_it_is_ready()
    {
        var start = TestWorker.Program(App);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.RedirectStandardOutput = true;
        using var process = Process.Start(start)!;
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(await ReadAddressAsync(process.StandardOutput)) };
            _ = process.StandardOutput.ReadToEndAsync(Token); // or the program would stop when nobody takes its output

            (await http.GetAsync("/health/live", Token)).StatusCode.Should().Be(HttpStatusCode.OK);
            await TestSystem.WaitUntilAsync("the worker is ready", async () =>
                (await http.GetAsync("/health/ready", Token)).StatusCode == HttpStatusCode.OK);
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    // Every line has to be JSON, also the ones before the address.
    private static async Task<string> ReadAddressAsync(StreamReader log)
    {
        while (await log.ReadLineAsync(Token).AsTask().WaitAsync(TimeSpan.FromSeconds(30), Token) is { } text)
        {
            using var line = JsonDocument.Parse(text);
            line.RootElement.GetProperty("Application").GetString().Should().Be("Reconciliation.Worker");
            if (line.RootElement.TryGetProperty("address", out var address))
            {
                return address.GetString()!;
            }
        }

        throw new InvalidOperationException("The worker has ended without listening.");
    }
}
