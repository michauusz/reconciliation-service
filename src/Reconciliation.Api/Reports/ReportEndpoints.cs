using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Http.HttpResults;
using Reconciliation.Api.Errors;
using Reconciliation.Application.Reports;

namespace Reconciliation.Api.Reports;

internal static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports").WithTags("Reports");

        reports.MapGet("/discrepancies-by-supplier", GetDiscrepanciesBySupplierAsync)
            .WithName("GetDiscrepanciesBySupplier")
            .WithSummary("Rank the suppliers by discrepancies")
            .WithDescription(
                "Counts invoices, and orders without an invoice, dated in the period. Each counts with its result from the newest completed run. "
                + "An order leaves the report when its invoice arrives. Documents that no completed run has covered are not in the report.")
            .RejectUnknownQueryParameters("from", "to")
            .RequireIsoDates("from", "to");
    }

    // Nullable, so that a missing date is reported by GetDiscrepancyReportValidator, which names the parameter.
    private static async Task<Ok<DiscrepancyReport>> GetDiscrepanciesBySupplierAsync(
        ISender sender,
        CancellationToken cancellationToken,
        [Description("First day of the period, included."), Required] DateOnly? from = null,
        [Description("Last day of the period, included."), Required] DateOnly? to = null) =>
        TypedResults.Ok(await sender.Send(new GetDiscrepancyReportQuery(from ?? default, to ?? default), cancellationToken));
}
