using System.Text.Json.Serialization;
using Reconciliation.Api.Errors;
using Reconciliation.Api.Reports;
using Reconciliation.Api.Runs;
using Reconciliation.Application;
using Reconciliation.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.AllowDuplicateProperties = false; // by default the last one silently wins
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict; // numbers are numbers, never text, also in OpenAPI
});

// By default a malformed request throws only in Development. Elsewhere the caller gets a 400
// that does not say what is wrong. Thrown always, it reaches ApiExceptionHandler, which explains it.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    if (context.ProblemDetails.Status == StatusCodes.Status415UnsupportedMediaType)
    {
        context.ProblemDetails.Detail = "Send the body as application/json.";
    }
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(); // gives 404 and other empty error responses a ProblemDetails body, if the caller accepts JSON

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    // Interactive documentation at /scalar, without the vendor extras (telemetry, AI agent, hosting offer, hosted client).
    app.MapScalarApiReference(options => options.HideDeveloperTools().DisableAgent().DisableTelemetry().HideClientButton());
}

app.MapRunEndpoints();
app.MapReportEndpoints();

// Liveness only says "the process is up". Readiness checks for SQL Server and RabbitMQ come later.
app.MapHealthChecks("/health/live");

app.Run();
