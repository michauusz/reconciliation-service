using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Reconciliation.UnitTests.Api;

/// <summary>Remembers errors, and the first log entry that carries an exception, so a test can check how they were logged.</summary>
public sealed class LogCollector : ILoggerProvider, ILogger
{
    private readonly TaskCompletionSource<(LogLevel Level, Exception Exception)> _first =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The entry can be written after the client has its answer, so the caller waits for it.</summary>
    public Task<(LogLevel Level, Exception Exception)> FirstExceptionAsync(CancellationToken cancellationToken) =>
        _first.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

    public bool HasException => _first.Task.IsCompleted;

    public ConcurrentQueue<string> Errors { get; } = [];

    public bool HasError => !Errors.IsEmpty;

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Error)
        {
            Errors.Enqueue(formatter(state, exception));
        }

        if (exception is not null)
        {
            _first.TrySetResult((logLevel, exception));
        }
    }

    public void Dispose()
    {
    }
}
