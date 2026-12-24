using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Reconciliation.Application.Messaging;
using Reconciliation.Application.Suppliers;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.CreateRun;

public sealed class CreateRunHandler(
    IReconciliationRunRepository runs, ISupplierRepository suppliers, IOutbox outbox, TimeProvider timeProvider)
    : IRequestHandler<CreateRunCommand, Guid>
{
    public async Task<Guid> Handle(CreateRunCommand command, CancellationToken cancellationToken)
    {
        // Needs the database, so it is checked here and not in the validator.
        if (command.SupplierId is { } supplierId && !await suppliers.ExistsAsync(supplierId, cancellationToken))
        {
            throw new ValidationException(
                [new ValidationFailure(nameof(command.SupplierId), $"Supplier {supplierId} does not exist.")]);
        }

        var run = ReconciliationRun.Create(
            command.PeriodFrom, command.PeriodTo, command.SupplierId, timeProvider.GetUtcNow());

        // One transaction for both: a run that was accepted is a run that a worker will hear about.
        runs.Add(run);
        outbox.Add(new ReconciliationRequested(run.Id));
        await runs.SaveChangesAsync(cancellationToken);

        return run.Id;
    }
}
