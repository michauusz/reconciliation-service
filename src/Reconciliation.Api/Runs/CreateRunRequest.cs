using System.Text.Json.Serialization;

namespace Reconciliation.Api.Runs;

// An unknown field must be an error. A misspelled "supplierId", if ignored, would start a run for all suppliers.
/// <param name="PeriodFrom">First day of the period.</param>
/// <param name="PeriodTo">Last day of the period, included.</param>
/// <param name="SupplierId">Reconcile one supplier only. Leave it out for all suppliers.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateRunRequest(DateOnly PeriodFrom, DateOnly PeriodTo, Guid? SupplierId = null);

/// <param name="StatusUrl">Where to ask for the status and progress of the run.</param>
public sealed record CreateRunResponse(Guid Id, string StatusUrl);
