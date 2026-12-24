using MediatR;

namespace Reconciliation.Application.Runs.ProcessRun;

/// <summary>Does a run, or continues one that an earlier attempt left unfinished.</summary>
/// <param name="LeaseId">Identifies this attempt. If it fails, <c>ReleaseRunCommand</c> needs the same id.</param>
public sealed record ProcessRunCommand(Guid RunId, Guid LeaseId) : IRequest<ProcessRunOutcome>;

public enum ProcessRunOutcome
{
    Completed,

    /// <summary>The message was delivered again. There is nothing left to do.</summary>
    AlreadyFinished,

    /// <summary>Another worker holds the run, or took it over during this attempt.</summary>
    HeldByAnotherWorker,

    /// <summary>The last allowed attempt has failed or crashed. The run is now Failed.</summary>
    GaveUp,

    RunNotFound,
}
