using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.DataGenerator;
using Reconciliation.Domain.Runs;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.IntegrationTests.Setup;

namespace Reconciliation.IntegrationTests;

/// <summary>What happens to a run and its message when something breaks.</summary>
public sealed class FailureTests(Containers containers) : IntegrationTest(containers)
{
    private readonly Dataset _dataset = DatasetGenerator.Generate(supplierCount: 5, orderCount: 300, seed: 1);

    [Fact]
    public async Task Run_that_always_breaks_fails_and_its_message_is_kept_aside()
    {
        await App.SaveAsync(_dataset);
        await RefuseResultsAsync(ResultStatus.Matched);
        await App.StartWorkerAsync();

        var runId = await App.RequestRunAsync();
        var run = await App.WaitForEndAsync(runId);

        run.Status.Should().Be(RunStatus.Failed);
        run.FailureReason.Should().Contain("tried 3 times").And.NotContain("constraint", "details belong in the log");
        (await App.TakeDeadLettersAsync(1)).Should().ContainSingle().Which.Should().Contain(runId.ToString());
    }

    [Fact]
    public async Task Run_that_broke_continues_with_the_missing_results_only()
    {
        await App.SaveAsync(_dataset);
        await RefuseResultsAsync(ResultStatus.MissingInvoice); // these come last, so all invoices are saved before
        await App.StartWorkerAsync(("RetryDelays:0", "00:00:03"));

        var runId = await App.RequestRunAsync();
        await TestSystem.WaitUntilAsync("the first attempt has failed", async () => (await StoredRunAsync(runId)).FailedAttempts == 1);
        var savedBefore = await App.GetAllResultsAsync(runId);
        await AcceptAllResultsAsync();
        var run = await App.WaitForEndAsync(runId);

        savedBefore.Should().HaveCount(_dataset.Invoices.Count);
        run.Status.Should().Be(RunStatus.Completed);
        var results = await App.GetAllResultsAsync(runId);
        results.CountBy(r => r.Status).Should().BeEquivalentTo(_dataset.ExpectedResults);
        results.Should().Contain(savedBefore);
    }

    [Fact]
    public async Task Hopeless_messages_are_kept_aside_and_do_not_stop_the_worker()
    {
        await App.StartWorkerAsync();
        var unknownRun = Guid.NewGuid();
        await TestSystem.WaitUntilAsync("the worker has declared the queues", App.RequestQueueExistsAsync);

        await App.PublishAsync("not json");
        await App.PublishAsync(unknownRun);
        var runId = await App.RequestRunAsync();

        (await App.WaitForEndAsync(runId)).Status.Should().Be(RunStatus.Completed);
        (await App.TakeDeadLettersAsync(2)).Should().BeEquivalentTo("not json", $$"""{"runId":"{{unknownRun}}"}""");
    }

    [Fact]
    public async Task Run_of_a_killed_worker_is_finished_by_another_one()
    {
        await App.SaveAsync(_dataset);
        var runId = await App.RequestRunAsync();
        (string, string)[] slowWithShortLease = [("BatchSize", "1"), ("LeaseDuration", "00:00:05")];

        // The real program in its own process, because a crash means that nothing gets the chance to clean up.
        using (var process = StartWorkerProcess(slowWithShortLease))
        {
            try
            {
                await TestSystem.WaitUntilAsync("the worker is in the middle", async () =>
                {
                    process.HasExited.Should().BeFalse("the test kills it, nobody else");
                    return (await App.GetRunAsync(runId)).Progress >= 10;
                });
            }
            finally
            {
                process.Kill(); // also when the test fails: a worker left behind would lock the files of the next build
            }

            await process.WaitForExitAsync(Token);
        }

        var interrupted = await StoredRunAsync(runId);
        interrupted.Status.Should().Be(RunStatus.Running);
        interrupted.LeaseId.Should().NotBeNull("a killed worker cannot give the run back");
        await App.StartWorkerAsync(("LeaseDuration", "00:00:05"));
        var run = await App.WaitForEndAsync(runId);

        run.Status.Should().Be(RunStatus.Completed);
        (await App.GetAllResultsAsync(runId)).CountBy(r => r.Status).Should().BeEquivalentTo(_dataset.ExpectedResults);
        (await StoredRunAsync(runId)).FailedAttempts.Should().Be(1);
    }

    [Fact]
    public async Task Worker_that_is_shut_down_gives_its_run_back_at_once()
    {
        await App.SaveAsync(_dataset);
        var runId = await App.RequestRunAsync();
        var worker = await App.StartWorkerAsync(("BatchSize", "1"), ("LeaseDuration", "01:00:00"));
        await TestSystem.WaitUntilAsync("the worker is in the middle", async () => (await App.GetRunAsync(runId)).Progress >= 10);

        await worker.StopAsync();

        var stopped = await StoredRunAsync(runId);
        stopped.Status.Should().Be(RunStatus.Running);
        stopped.LeaseId.Should().BeNull();
        stopped.FailedAttempts.Should().Be(0, "a deployment is not a failure");
        (await App.GetAllResultsAsync(runId)).Should().HaveCount(stopped.TotalResults);

        await App.StartWorkerAsync();
        (await App.WaitForEndAsync(runId)).Status.Should().Be(RunStatus.Completed);
        (await App.GetAllResultsAsync(runId)).CountBy(r => r.Status).Should().BeEquivalentTo(_dataset.ExpectedResults);
    }

    [Fact]
    public async Task Consumer_that_RabbitMQ_cancelled_comes_back()
    {
        await App.StartWorkerAsync();
        (await App.WaitForEndAsync(await App.RequestRunAsync())).Status.Should().Be(RunStatus.Completed);

        await App.DeleteRequestQueueAsync(); // cancels the consumer, but leaves its channel open
        await TestSystem.WaitUntilAsync("the queue is back", App.RequestQueueExistsAsync);

        (await App.WaitForEndAsync(await App.RequestRunAsync())).Status.Should().Be(RunStatus.Completed);
    }

    [Fact]
    public async Task Message_that_RabbitMQ_refuses_waits_and_does_not_block_the_others()
    {
        var now = DateTimeOffset.UtcNow;
        await App.SaveAsync(new OutboxMessage { Type = "Unknown", Payload = "{}", CreatedAt = now, PublishAfter = now });
        await App.StartWorkerAsync();

        (await App.WaitForEndAsync(await App.RequestRunAsync())).Status.Should().Be(RunStatus.Completed);

        await using var db = App.OpenDatabase();
        var waiting = await db.OutboxMessages.SingleAsync(Token);
        waiting.Type.Should().Be("Unknown");
        waiting.PublishAfter.Should().BeAfter(now);
    }

    private async Task<ReconciliationRun> StoredRunAsync(Guid runId)
    {
        await using var db = App.OpenDatabase();
        return await db.Runs.SingleAsync(r => r.Id == runId, Token);
    }

    // A database that refuses to save some results stands for any error that comes back on every attempt.
    private async Task RefuseResultsAsync(ResultStatus status)
    {
        await using var db = App.OpenDatabase();
#pragma warning disable EF1002 // the name of an enum value
        await db.Database.ExecuteSqlRawAsync(
            $"ALTER TABLE ReconciliationResults ADD CONSTRAINT CK_Test CHECK (Status <> '{status}')", Token);
#pragma warning restore EF1002
    }

    private async Task AcceptAllResultsAsync()
    {
        await using var db = App.OpenDatabase();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE ReconciliationResults DROP CONSTRAINT CK_Test", Token);
    }

    private Process StartWorkerProcess(params (string Key, string Value)[] settings)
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
        foreach (var (key, value) in TestWorker.Settings(App, settings))
        {
            start.Environment[key.Replace(":", "__")] = value;
        }

        return Process.Start(start)!;

        static string InTestFolder(string file) => Path.Combine(AppContext.BaseDirectory, file);
    }
}
