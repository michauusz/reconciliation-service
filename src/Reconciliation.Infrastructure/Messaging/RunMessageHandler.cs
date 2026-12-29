using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reconciliation.Application.Runs;
using Reconciliation.Application.Runs.ProcessRun;
using Reconciliation.Application.Runs.ReleaseRun;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// Turns one ReconciliationRequested message into one attempt at the run and decides what happens to the message.
/// Knows nothing about RabbitMQ, so it can be tested without it.
/// </summary>
internal sealed class RunMessageHandler(
    IServiceScopeFactory scopes, IOptions<ReconciliationOptions> options, ILogger<RunMessageHandler> logger)
{
    private readonly TimeSpan[] _retryDelays = options.Value.RetryDelays;

    /// <exception cref="OperationCanceledException">The worker is shutting down. The message must stay in the queue.</exception>
    public async Task<MessageAction> HandleAsync(Guid runId, CancellationToken stoppingToken)
    {
        using var scope = logger.BeginRunScope(runId);
        var leaseId = Guid.NewGuid();

        try
        {
            logger.LogInformation("Run {RunId}: starting an attempt.", runId);
            var outcome = await SendAsync(new ProcessRunCommand(runId, leaseId), stoppingToken);
            return Decide(runId, outcome);
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Any exception: SqlClient reports a cancelled command as a SqlException.
            logger.LogInformation("Run {RunId}: interrupted by the shutdown of the worker.", runId);
            await ReleaseAsync(runId, leaseId, attemptFailed: false);
            throw new OperationCanceledException(stoppingToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Run {RunId}: the attempt failed.", runId);
            return await ReleaseAsync(runId, leaseId, attemptFailed: true);
        }
    }

    private MessageAction Decide(Guid runId, ProcessRunOutcome outcome)
    {
        switch (outcome)
        {
            case ProcessRunOutcome.Completed:
                logger.LogInformation("Run {RunId}: completed.", runId);
                return new MessageAction.Acknowledge();

            case ProcessRunOutcome.AlreadyFinished:
                logger.LogInformation("Run {RunId}: already finished, the message was a repeat.", runId);
                return new MessageAction.Acknowledge();

            case ProcessRunOutcome.HeldByAnotherWorker:
                // Not acknowledged for good: if the other worker has crashed, this may be the only message left.
                logger.LogInformation("Run {RunId}: held by another worker, checking again later.", runId);
                return new MessageAction.Retry(_retryDelays[0]);

            case ProcessRunOutcome.GaveUp:
                logger.LogError("Run {RunId}: failed for good, the last worker crashed too.", runId);
                return new MessageAction.DeadLetter();

            case ProcessRunOutcome.RunNotFound:
                logger.LogError("Run {RunId}: does not exist.", runId);
                return new MessageAction.DeadLetter();

            default:
                throw new InvalidOperationException($"Unknown outcome {outcome}.");
        }
    }

    // Not cancelled by the shutdown: giving the run back is the last thing a stopping worker does.
    private async Task<MessageAction> ReleaseAsync(Guid runId, Guid leaseId, bool attemptFailed)
    {
        try
        {
            var released = await SendAsync(new ReleaseRunCommand(runId, leaseId, attemptFailed), CancellationToken.None);

            if (released.GaveUp)
            {
                logger.LogError("Run {RunId}: failed for good after {Attempts} attempts.", runId, released.FailedAttempts);
                return new MessageAction.DeadLetter();
            }

            return new MessageAction.Retry(_retryDelays[Math.Clamp(released.FailedAttempts - 1, 0, _retryDelays.Length - 1)]);
        }
        catch (Exception exception)
        {
            // Probably no database. A leased run stays leased; when the lease runs out, the next attempt counts it as a crash.
            // An attempt that did not even get the lease is not counted anywhere and is repeated without a limit:
            // a long outage of the database must not turn waiting runs into failed ones.
            logger.LogError(exception, "Run {RunId}: could not be released.", runId);
            return new MessageAction.Retry(_retryDelays[^1]);
        }
    }

    // A new scope, and so a new DbContext, for every command. See ReleaseRunCommand.
    private async Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> command, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(command, cancellationToken);
    }
}
