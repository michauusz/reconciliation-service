namespace Reconciliation.Api.Errors;

internal static class UnknownQueryParameters
{
    /// <summary>
    /// Answers 400 to query parameters other than the known ones, and says so in the OpenAPI document.
    /// By default they are ignored, so a misspelled filter would return all results with status 200.
    /// </summary>
    public static RouteHandlerBuilder RejectUnknownQueryParameters(this RouteHandlerBuilder endpoint, params string[] known) =>
        endpoint
            .ProducesValidationProblem()
            .AddEndpointFilter(async (context, next) =>
            {
                var errors = context.HttpContext.Request.Query.Keys
                    .Except(known, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(key => key, _ => new[] { "There is no such query parameter." });

                return errors.Count == 0
                    ? await next(context)
                    : TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
            });
}
