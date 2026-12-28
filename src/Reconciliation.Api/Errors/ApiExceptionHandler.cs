using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Reconciliation.Api.Errors;

/// <summary>
/// Turns errors caused by the caller into ProblemDetails responses with status 400, or a more specific 4xx
/// chosen by ASP.NET Core. Everything else is our fault: it stays unhandled here, gets logged as an error,
/// and becomes a 500 without internal details.
/// </summary>
internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        // The caller has gone and our database command was cancelled. Nobody reads the response, and it is not
        // a server error. Still logged with the exception, in case something else went wrong at the same time.
        if (context.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation(exception, "The caller closed the connection before the response was ready.");
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        ProblemDetails? problem = exception switch
        {
            ValidationException validation => new HttpValidationProblemDetails(ErrorsByField(validation)),
            BadHttpRequestException badRequest => Explain(badRequest, context.Request),
            _ => null,
        };

        if (problem is null)
        {
            return false;
        }

        problem.Status ??= StatusCodes.Status400BadRequest;

        // Writes JSON even if the caller's Accept header does not list it. An explanation in a format
        // the caller did not ask for is better than an empty 400.
        await TypedResults.Problem(problem).ExecuteAsync(context);
        return true;
    }

    private static Dictionary<string, string[]> ErrorsByField(ValidationException exception) =>
        exception.Errors
            .GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

    /// <summary>
    /// Explains requests that ASP.NET Core could not read. The original message is not used,
    /// because it shows our .NET types.
    /// </summary>
    private static ProblemDetails Explain(BadHttpRequestException exception, HttpRequest request)
    {
        if (exception.StatusCode != StatusCodes.Status400BadRequest)
        {
            return new ProblemDetails { Status = exception.StatusCode };
        }

        // "$" is the whole document, "$.periodTo" a field, and "$['period to']" a field with an unusual name.
        if (exception.InnerException is JsonException { Path: { Length: > 1 } path })
        {
            return FieldProblem(
                path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : path,
                "Unknown or repeated field, wrong format, or invalid JSON at this place. Dates use yyyy-MM-dd.");
        }

        // The name of the parameter is only in the message: Failed to bind parameter "int page" from "abc".
        // If a new version of .NET changes that text, the answer is still 400, only less precise, and a test fails.
        var parameter = request.Query.Keys.FirstOrDefault(
            key => exception.Message.Contains($" {key}\" from \"{request.Query[key]}\"", StringComparison.OrdinalIgnoreCase));

        if (parameter is null)
        {
            return new ProblemDetails { Title = "The request is not valid.", Detail = "The request cannot be read. If it needs a body, send a valid JSON object." };
        }

        var isDate = exception.Message.Contains(nameof(DateOnly), StringComparison.Ordinal);
        return FieldProblem(parameter, isDate ? IsoDates.WrongFormat : "The value has the wrong format.");
    }

    private static HttpValidationProblemDetails FieldProblem(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
