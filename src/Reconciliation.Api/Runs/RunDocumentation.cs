using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Api.Runs;

/// <summary>Adds what ASP.NET Core cannot read from the code of the endpoints to the OpenAPI document.</summary>
internal static class RunDocumentation
{
    public static Task DescribeHeadersAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.Responses?["202"] is OpenApiResponse accepted)
        {
            accepted.Headers = new Dictionary<string, IOpenApiHeader>
            {
                ["Location"] = Header(JsonSchemaType.String, "Where to ask for the status and progress of the run."),
                ["Retry-After"] = Header(JsonSchemaType.Integer, "Seconds to wait before asking for the status."),
            };
        }

        return Task.CompletedTask;
    }

    /// <summary>The status is read as text, so its allowed values have to be listed here.</summary>
    public static Task ListStatusValuesAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.Parameters?.Single(p => p.Name == "status") is OpenApiParameter status)
        {
            status.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. Enum.GetNames<ResultStatus>().Select(name => (JsonNode)name)],
            };
        }

        return Task.CompletedTask;
    }

    private static OpenApiHeader Header(JsonSchemaType type, string description) =>
        new() { Description = description, Schema = new OpenApiSchema { Type = type } };
}
