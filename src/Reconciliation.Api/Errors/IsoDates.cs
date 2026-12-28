using System.Globalization;

namespace Reconciliation.Api.Errors;

internal static class IsoDates
{
    public const string WrongFormat = "The value has the wrong format. Dates use yyyy-MM-dd.";

    /// <summary>
    /// Answers 400 to dates that are not written as yyyy-MM-dd. By default 03/04/2026 is accepted as the 4th of March,
    /// so a caller who means the 3rd of April would get a report about the wrong period with status 200.
    /// </summary>
    public static RouteHandlerBuilder RequireIsoDates(this RouteHandlerBuilder endpoint, params string[] parameters) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            var query = context.HttpContext.Request.Query;
            var errors = parameters
                .Where(name => !string.IsNullOrEmpty(query[name]) && !IsIsoDate(query[name]))
                .ToDictionary(name => name, _ => new[] { WrongFormat });

            return errors.Count == 0
                ? await next(context)
                : TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
        });

    private static bool IsIsoDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
