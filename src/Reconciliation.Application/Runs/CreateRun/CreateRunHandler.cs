using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Reconciliation.Application.Suppliers;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.CreateRun;

public sealed class CreateRunHandler(
    IReconciliationRunRepository runs, ISupplierRepository suppliers, TimeProvider timeProvider)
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

        runs.Add(run);
        await runs.SaveChangesAsync(cancellationToken);

        return run.Id;
    }
}
