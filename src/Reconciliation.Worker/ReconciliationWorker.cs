namespace Reconciliation.Worker;

/// <summary>
/// Runs reconciliation in the background. For now it only starts and waits;
/// consuming ReconciliationRequested messages from RabbitMQ comes in a later stage.
/// </summary>
public sealed class ReconciliationWorker(ILogger<ReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Reconciliation worker started");

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }

        logger.LogInformation("Reconciliation worker stopped");
    }
}
