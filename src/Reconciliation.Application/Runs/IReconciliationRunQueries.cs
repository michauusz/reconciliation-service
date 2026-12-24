using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Application.Runs.GetRun;

namespace Reconciliation.Application.Runs;

/// <summary>Read side: returns exactly what the API shows, without building domain entities.</summary>
public interface IReconciliationRunQueries
{
    /// <summary>Returns null if there is no such run.</summary>
    Task<RunDetails?> GetRunAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Returns null if there is no such run.</summary>
    Task<RunResults?> GetResultsAsync(GetResultsQuery query, CancellationToken cancellationToken);
}
