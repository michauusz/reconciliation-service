namespace Reconciliation.Application.Common;

/// <summary>The data was changed by someone else after it was read, so nothing was saved.</summary>
public sealed class ConcurrencyException(Exception innerException)
    : Exception("The data was changed by someone else after it was read.", innerException);
