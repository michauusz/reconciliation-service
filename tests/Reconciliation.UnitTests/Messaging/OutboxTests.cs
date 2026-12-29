using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.Application.Messaging;
using Reconciliation.Infrastructure.Messaging;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.UnitTests.Messaging;

public sealed class OutboxTests
{
    [Fact]
    public void Message_joins_the_other_changes_of_the_scope_in_the_agreed_format()
    {
        var now = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var options = new DbContextOptionsBuilder<ReconciliationDbContext>().UseSqlServer("Server=unused").Options;
        using var db = new ReconciliationDbContext(options);
        var message = new ReconciliationRequested(Guid.NewGuid());

        using var request = TraceContext.Continue("request", traceParent: null);
        new Outbox(db, new FixedTime(now)).Add(message);

        var saved = db.ChangeTracker.Entries<OutboxMessage>().Should().ContainSingle().Subject;
        saved.State.Should().Be(EntityState.Added);
        saved.Entity.Type.Should().Be("ReconciliationRequested");
        saved.Entity.CreatedAt.Should().Be(now);
        saved.Entity.PublishAfter.Should().Be(now, "nothing should delay a new message");
        saved.Entity.TraceParent.Should().Be(request.Id, "the worker continues the trace of the request");
        saved.Entity.Payload.Should().Be($$"""{"runId":"{{message.RunId}}"}""");
        JsonSerializer.Deserialize<ReconciliationRequested>(saved.Entity.Payload, JsonSerializerOptions.Web).Should().Be(message);
    }
}
