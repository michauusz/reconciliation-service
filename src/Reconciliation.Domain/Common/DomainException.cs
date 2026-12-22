namespace Reconciliation.Domain.Common;

/// <summary>A business rule was broken, for example an invalid amount or a wrong status change.</summary>
public sealed class DomainException(string message) : Exception(message);
