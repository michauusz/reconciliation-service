namespace Reconciliation.Infrastructure.Messaging;

/// <summary>Names used as routing keys. They are part of the contract between API and worker, so they are not taken from class names.</summary>
internal static class MessageTypes
{
    public const string ReconciliationRequested = "ReconciliationRequested";
}
