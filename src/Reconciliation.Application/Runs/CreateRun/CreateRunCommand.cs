using MediatR;

namespace Reconciliation.Application.Runs.CreateRun;

/// <summary>Asks for a reconciliation of one period. Returns the id of the new run.</summary>
/// <param name="PeriodFrom">First day of the period.</param>
/// <param name="PeriodTo">Last day of the period, included.</param>
/// <param name="SupplierId">One supplier only; null means all suppliers.</param>
public sealed record CreateRunCommand(DateOnly PeriodFrom, DateOnly PeriodTo, Guid? SupplierId) : IRequest<Guid>;
