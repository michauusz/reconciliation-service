using FluentValidation;

namespace Reconciliation.Application.Runs.CreateRun;

public sealed class CreateRunValidator : AbstractValidator<CreateRunCommand>
{
    public CreateRunValidator()
    {
        // A date left out of the request arrives as 0001-01-01, which NotEmpty rejects.
        RuleFor(c => c.PeriodFrom).NotEmpty().WithMessage("The first day of the period is required.");
        RuleFor(c => c.PeriodTo).NotEmpty().WithMessage("The last day of the period is required.");
        RuleFor(c => c.PeriodTo)
            .GreaterThanOrEqualTo(c => c.PeriodFrom)
            .When(c => c.PeriodTo != default)
            .WithMessage("The period cannot end before it starts.");
        RuleFor(c => c.SupplierId)
            .NotEqual(Guid.Empty)
            .WithMessage("The supplier id cannot be empty. Leave it out to reconcile all suppliers.");
    }
}
