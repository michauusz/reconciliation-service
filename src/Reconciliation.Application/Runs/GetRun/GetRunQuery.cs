using MediatR;

namespace Reconciliation.Application.Runs.GetRun;

/// <summary>Returns the status of a run, or null if it does not exist.</summary>
public sealed record GetRunQuery(Guid RunId) : IRequest<RunDetails?>;

public sealed class GetRunHandler(IReconciliationRunQueries queries) : IRequestHandler<GetRunQuery, RunDetails?>
{
    public Task<RunDetails?> Handle(GetRunQuery query, CancellationToken cancellationToken) =>
        queries.GetRunAsync(query.RunId, cancellationToken);
}
