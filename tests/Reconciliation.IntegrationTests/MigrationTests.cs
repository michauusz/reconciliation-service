using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Reconciliation.Domain.Runs;
using Reconciliation.IntegrationTests.Setup;
using static Reconciliation.IntegrationTests.Setup.Documents;

namespace Reconciliation.IntegrationTests;

public sealed class MigrationTests(Containers containers) : IntegrationTest(containers)
{
    [Fact]
    public async Task Runs_that_waited_before_the_outbox_existed_get_a_message()
    {
        var pending = ReconciliationRun.Create(March1, March31, supplierId: null, DateTimeOffset.UtcNow);
        var failed = ReconciliationRun.Create(March1, March31, supplierId: null, DateTimeOffset.UtcNow);
        failed.Fail("test", DateTimeOffset.UtcNow);
        await App.SaveAsync(pending, failed);

        await using (var db = App.OpenDatabase())
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("InitialCreate", Token);
            await migrator.MigrateAsync(cancellationToken: Token);
            (await db.OutboxMessages.SingleAsync(Token)).Payload.Should().Be($$"""{"runId":"{{pending.Id}}"}""");
        }

        await App.StartWorkerAsync();
        (await App.WaitForEndAsync(pending.Id)).Status.Should().Be(RunStatus.Completed);
    }
}
