using System.ComponentModel.DataAnnotations;

namespace Reconciliation.Application.Runs;

/// <summary>Section "Reconciliation" of the configuration.</summary>
public sealed class ReconciliationOptions : IValidatableObject
{
    public const string SectionName = "Reconciliation";

    private static readonly TimeSpan _shortestDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _longestDelay = TimeSpan.FromDays(1);

    /// <summary>An amount difference up to this value still counts as matched.</summary>
    [Range(0, 1_000_000)]
    public decimal AbsoluteTolerance { get; set; } = 0.01m;

    /// <summary>The same as a percentage of the order total. The larger of the two limits decides.</summary>
    [Range(0, 100)]
    public decimal PercentTolerance { get; set; } = 0.5m;

    /// <summary>Results saved in one transaction. A crash loses at most this much work.</summary>
    [Range(1, 10_000)]
    public int BatchSize { get; set; } = 500;

    /// <summary>
    /// A worker that saves nothing for this long is considered dead. Must be much longer than one batch and than
    /// the search for the documents before the first batch, otherwise a slow worker loses its run to another one.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:05", "01:00:00")]
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Pause after the first, second, ... failed attempt. When the list ends, the run fails for good.</summary>
    [Required, MinLength(1)]
    public TimeSpan[] RetryDelays { get; set; } = [];

    public int MaxFailedAttempts => RetryDelays.Length + 1;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Without a pause a worker would ask about a run that another one holds hundreds of times a second.
        if (RetryDelays.Any(delay => delay < _shortestDelay || delay > _longestDelay))
        {
            yield return new ValidationResult(
                $"Every retry delay must be between {_shortestDelay} and {_longestDelay}.", [nameof(RetryDelays)]);
        }
    }
}
