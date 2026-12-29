using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Reconciliation.Infrastructure.Persistence;

internal sealed class SqlServerHealthCheck(string connectionString) : IHealthCheck
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(3);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            // SqlClient can take 15 seconds to give up. It does not stop when it is cancelled, and sometimes it even blocks
            // the thread. So it gets a thread of its own, and only the waiting ends.
            await Task.Run(() => AskAsync(cancellationToken), cancellationToken).WaitAsync(_timeout, cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Only the message: with the exception, every question would write a whole stack trace to the log.
            return new HealthCheckResult(context.Registration.FailureStatus, exception.Message);
        }
    }

    private async Task AskAsync(CancellationToken cancellationToken)
    {
        // Opening is not enough: the pool hands out an old connection without looking whether the server is still there.
        await using var connection = new SqlConnection(connectionString);
        await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: cancellationToken));
    }
}
