using System.Diagnostics;

namespace Reconciliation.Infrastructure.Messaging;

/// <summary>
/// Takes the trace of an HTTP request along to the worker, so that one id finds the log lines of both. Works like it does
/// between two web services: the W3C header "traceparent" with the id of the trace, here in the outbox and then in the message.
/// </summary>
internal static class TraceContext
{
    public const string Header = "traceparent";

    public static string? Current => Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;

    /// <summary>Starts a step of the given trace, or of a new one if there is none. The step ends when it is disposed.</summary>
    public static Activity Continue(string step, string? traceParent)
    {
        var activity = new Activity(step);

        // The value comes from outside. Anything but a W3C id would silently switch to an old format without a trace id.
        if (ActivityContext.TryParse(traceParent, traceState: null, out _))
        {
            activity.SetParentId(traceParent!);
        }

        return activity.Start();
    }
}
