using System.Text.Json;
using Reconciliation.Application.Messaging;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.Infrastructure.Messaging;

internal sealed class Outbox(ReconciliationDbContext db, TimeProvider timeProvider) : IOutbox
{
    public void Add(ReconciliationRequested message)
    {
        var now = timeProvider.GetUtcNow();

        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = MessageTypes.ReconciliationRequested,
            Payload = JsonSerializer.Serialize(message, JsonSerializerOptions.Web),
            CreatedAt = now,
            PublishAfter = now,
            TraceParent = TraceContext.Current,
        });
    }
}
