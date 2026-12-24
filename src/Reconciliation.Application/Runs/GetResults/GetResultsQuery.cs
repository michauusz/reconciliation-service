using FluentValidation;
using MediatR;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Application.Runs.GetResults;

/// <summary>Returns one page of a run's results, or null if the run does not exist.</summary>
public sealed record GetResultsQuery(Guid RunId, ResultStatus? Status, int Page, int PageSize) : IRequest<RunResults?>;

public sealed class GetResultsValidator : AbstractValidator<GetResultsQuery>
{
    public const int MaxPageSize = 200;

    public GetResultsValidator()
    {
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}

public sealed class GetResultsHandler(IReconciliationRunQueries queries) : IRequestHandler<GetResultsQuery, RunResults?>
{
    public Task<RunResults?> Handle(GetResultsQuery query, CancellationToken cancellationToken) =>
        queries.GetResultsAsync(query, cancellationToken);
}
