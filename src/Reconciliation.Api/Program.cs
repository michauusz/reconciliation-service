using System.Text.Json.Serialization;
using Reconciliation.Api.Errors;
using Reconciliation.Api.Reports;
using Reconciliation.Api.Runs;
using Reconciliation.Application;
using Reconciliation.Hosting;
using Reconciliation.Infrastructure;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.AddStructuredLogging();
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

var app = builder.Build();

// One line per request instead of several from ASP.NET Core. Before the exception handler, so it shows the final status.
app.UseSerilogRequestLogging(options =>
{
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
    options.GetLevel = (context, _, exception) =>
        context.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Debug // asked every few seconds; a failed check logs itself
        : exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError ? LogEventLevel.Error
        : LogEventLevel.Information;
});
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
app.MapHealthEndpoints();

app.Run();
