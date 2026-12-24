namespace Reconciliation.Application.Messaging;

/// <summary>
/// Asks a worker to do a run. It carries only the id: the run in the database is the source of truth,
/// so a late or repeated message can never bring back old data.
/// </summary>
public sealed record ReconciliationRequested(Guid RunId);
