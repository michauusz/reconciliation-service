using Microsoft.Extensions.Logging;

namespace Reconciliation.Infrastructure.Messaging;

internal static class RunLog
{
    /// <summary>All lines until the end of the scope carry the id of the run, also those of libraries like EF Core.</summary>
    public static IDisposable? BeginRunScope(this ILogger logger, Guid runId) =>
        logger.BeginScope(new Dictionary<string, object> { ["RunId"] = runId });
}
