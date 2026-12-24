namespace Reconciliation.Application.Runs;

/// <summary>Texts for the caller of the API. What exactly went wrong is in the log.</summary>
internal static class FailureReasons
{
    public static string TooManyAttempts(int attempts) =>
        $"The reconciliation could not be finished because of an internal error. It was tried {attempts} times.";
}
