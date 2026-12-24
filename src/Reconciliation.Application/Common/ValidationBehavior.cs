using FluentValidation;
using MediatR;

namespace Reconciliation.Application.Common;

/// <summary>Runs all validators of a request before its handler, so handlers only see valid input.</summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var failures = validators
            .Select(v => v.Validate(request))
            .SelectMany(result => result.Errors)
            .ToList();

        return failures.Count == 0
            ? await next(cancellationToken)
            : throw new ValidationException(failures);
    }
}
