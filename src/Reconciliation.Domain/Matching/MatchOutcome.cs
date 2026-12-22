using Reconciliation.Domain.Runs;

namespace Reconciliation.Domain.Matching;

/// <summary>What a rule decided, with a short reason a person can read in a report.</summary>
public sealed record MatchOutcome(ResultStatus Status, decimal? Difference, string Reason);
