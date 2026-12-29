using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Http.HttpResults;
using Reconciliation.Api.Errors;
using Reconciliation.Application.Runs.CreateRun;
using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Application.Runs.GetRun;
using Reconciliation.Domain.Runs;
using Serilog;
using ValidationException = FluentValidation.ValidationException;

namespace Reconciliation.Api.Runs;

internal static class RunEndpoints
{
    private const string BasePath = "/api/reconciliation-runs";
    private const int RetryAfterSeconds = 2;

    private static readonly string[] _statusNames = Enum.GetNames<ResultStatus>();

    public static void MapRunEndpoints(this IEndpointRouteBuilder app)
    {
        var runs = app.MapGroup(BasePath).WithTags("Reconciliation runs");

        runs.MapPost("/", CreateAsync)
            .WithName("CreateRun")
            .WithSummary("Request a reconciliation")
            .WithDescription("Returns at once. The work is done in the background; follow the Location header to see its progress.")
            .RejectUnknownQueryParameters()
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .AddOpenApiOperationTransformer(RunDocumentation.DescribeHeadersAsync);

        runs.MapGet("/{id:guid}", GetAsync)
            .WithName("GetRun")
            .WithSummary("Get the status and progress of a run")
            .WithDescription("Until the run is Completed or Failed, the Retry-After header says how many seconds to wait before asking again.")
            .RejectUnknownQueryParameters()
            .ProducesProblem(StatusCodes.Status404NotFound);

        runs.MapGet("/{id:guid}/results", GetResultsAsync)
            .WithName("GetRunResults")
            .WithSummary("Get the results of a run, page by page")
            .WithDescription("Until runStatus is Completed the list is not complete, and results can move between pages.")
            .RejectUnknownQueryParameters("status", "page", "pageSize")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(RunDocumentation.ListStatusValuesAsync);
    }

    private static async Task<Accepted<CreateRunResponse>> CreateAsync(
        CreateRunRequest request, ISender sender, IDiagnosticContext log, HttpResponse response, CancellationToken cancellationToken)
    {
        var id = await sender.Send(new CreateRunCommand(request.PeriodFrom, request.PeriodTo, request.SupplierId), cancellationToken);
        log.Set("RunId", id); // in the log line of this request, to find the run that it has created
        var statusUrl = $"{BasePath}/{id}";

        AskToRetryLater(response);
        return TypedResults.Accepted(statusUrl, new CreateRunResponse(id, statusUrl));
    }

    private static async Task<Results<Ok<RunDetails>, NotFound>> GetAsync(
        Guid id, ISender sender, IDiagnosticContext log, HttpResponse response, CancellationToken cancellationToken)
    {
        log.Set("RunId", id);
        if (await sender.Send(new GetRunQuery(id), cancellationToken) is not { } run)
        {
            return TypedResults.NotFound();
        }

        if (run.Status is RunStatus.Pending or RunStatus.Running)
        {
            AskToRetryLater(response);
        }

        return TypedResults.Ok(run);
    }

    // [Range] only feeds the OpenAPI document. The rule itself is in GetResultsValidator.
    private static async Task<Results<Ok<RunResults>, NotFound>> GetResultsAsync(
        Guid id,
        ISender sender,
        IDiagnosticContext log,
        CancellationToken cancellationToken,
        [Description("Only results with this status.")] string? status = null,
        [Description("Page number."), Range(1, int.MaxValue)] int page = 1,
        [Description("Results per page."), Range(1, GetResultsValidator.MaxPageSize)] int pageSize = 50)
    {
        log.Set("RunId", id);

        return await sender.Send(new GetResultsQuery(id, ParseStatus(status), page, pageSize), cancellationToken) is { } results
            ? TypedResults.Ok(results)
            : TypedResults.NotFound();
    }

    /// <summary>
    /// Accepts one status name and nothing else. A parameter of type ResultStatus would be read with Enum.TryParse,
    /// which adds up the values of a list: "Matched,AmountMismatch" is 1 | 2 = 3, and that is MissingOrder.
    /// </summary>
    private static ResultStatus? ParseStatus(string? status)
    {
        if (status is null)
        {
            return null;
        }

        return _statusNames.Contains(status, StringComparer.OrdinalIgnoreCase)
            ? Enum.Parse<ResultStatus>(status, ignoreCase: true)
            : throw new ValidationException(
                [new ValidationFailure(nameof(status), $"The status must be one of: {string.Join(", ", _statusNames)}.")]);
    }

    /// <summary>Tells a polling client how long to wait before it asks for the status again.</summary>
    private static void AskToRetryLater(HttpResponse response) => response.Headers.RetryAfter = $"{RetryAfterSeconds}";
}
