using FluentValidation;
using MediatR;

namespace Reconciliation.Application.Reports;

/// <summary>Which suppliers cause the most work, for invoices and orders dated in the given period.</summary>
public sealed record GetDiscrepancyReportQuery(DateOnly From, DateOnly To) : IRequest<DiscrepancyReport>;

public sealed class GetDiscrepancyReportValidator : AbstractValidator<GetDiscrepancyReportQuery>
{
    public GetDiscrepancyReportValidator()
    {
        RuleFor(q => q.From).NotEmpty().WithMessage("The first day of the period is required.");
        RuleFor(q => q.To).NotEmpty().WithMessage("The last day of the period is required.");
        RuleFor(q => q.To)
            .GreaterThanOrEqualTo(q => q.From)
            .When(q => q.To != default)
            .WithMessage("The period cannot end before it starts.");
    }
}

public sealed class GetDiscrepancyReportHandler(IReportQueries reports) : IRequestHandler<GetDiscrepancyReportQuery, DiscrepancyReport>
{
    public async Task<DiscrepancyReport> Handle(GetDiscrepancyReportQuery query, CancellationToken cancellationToken) =>
        new(query.From, query.To, await reports.GetDiscrepanciesBySupplierAsync(query.From, query.To, cancellationToken));
}
