using MediatR;
using Microsoft.Extensions.Options;
using Reconciliation.Application.Common;

namespace Reconciliation.Application.Runs.ReleaseRun;

/// <summary>
/// Gives back a run whose attempt did not finish, so the next attempt can start at once. Send it in a new scope:
/// the scope of the broken attempt still holds the changes that could not be saved, and would try to save them again.
/// </summary>
/// <param name="AttemptFailed">False if the worker was only shut down.</param>
public sealed record ReleaseRunCommand(Guid RunId, Guid LeaseId, bool AttemptFailed) : IRequest<ReleasedRun>;

/// <param name="FailedAttempts">How many attempts have failed so far.</param>
/// <param name="GaveUp">That was the last allowed attempt. The run is now Failed.</param>
public sealed record ReleasedRun(int FailedAttempts, bool GaveUp);

public sealed class ReleaseRunHandler(
    IReconciliationRunRepository runs, IOptions<ReconciliationOptions> options, TimeProvider timeProvider)
    : IRequestHandler<ReleaseRunCommand, ReleasedRun>
{
    public async Task<ReleasedRun> Handle(ReleaseRunCommand command, CancellationToken cancellationToken)
    {
        var run = await runs.FindAsync(command.RunId, cancellationToken);

        // The attempt broke before it got the run, or another worker has it by now.
        if (run?.LeaseId != command.LeaseId)
        {
            return new ReleasedRun(run?.FailedAttempts ?? 0, GaveUp: false);
        }

        run.Release(command.AttemptFailed);
        var gaveUp = run.FailedAttempts >= options.Value.MaxFailedAttempts;

        if (gaveUp)
        {
            run.Fail(FailureReasons.TooManyAttempts(run.FailedAttempts), timeProvider.GetUtcNow());
        }

        try
        {
            await runs.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyException)
        {
            return new ReleasedRun(run.FailedAttempts, GaveUp: false); // another worker was faster and has the run now
        }

        return new ReleasedRun(run.FailedAttempts, gaveUp);
    }
}
