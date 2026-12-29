using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Formatting.Compact;

namespace Reconciliation.Hosting;

/// <summary>What the API and the worker have in common: how they log, and how they say that they are healthy.</summary>
public static class HostingExtensions
{
    /// <summary>
    /// Replaces the default log with Serilog. What is written about a request or its message carries the id of its
    /// trace, which starts with the HTTP request and continues in the worker, and the id of the run, where there is one.
    /// </summary>
    public static void AddStructuredLogging(this WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Services.AddSerilog(
            (services, logger) =>
            {
                logger
                    .ReadFrom.Configuration(builder.Configuration) // the levels
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext()
                    .Enrich.WithProperty("Application", builder.Environment.ApplicationName);

                // One JSON object per line for the tools that collect logs, plain text for a person at the console.
                if (builder.Environment.IsDevelopment())
                {
                    logger.WriteTo.Console(
                        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {TraceId} {RunId} {Message:lj}{NewLine}{Exception}",
                        formatProvider: CultureInfo.InvariantCulture);
                }
                else
                {
                    logger.WriteTo.Console(new RenderedCompactJsonFormatter());
                }
            },
            preserveStaticLogger: true, // no global variable: the tests run several applications in one process
            writeToProviders: true); // tests add a provider of their own
    }

    /// <summary>
    /// Live: the process answers; if not, restart it. Ready: it can do its work, which every registered check has to confirm.
    /// Kept apart, because restarting this process does not help when the database is down.
    /// </summary>
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
    }
}
