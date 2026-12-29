using Reconciliation.Application;
using Reconciliation.Hosting;
using Reconciliation.Infrastructure;

// A web application only for the health endpoints. The work comes from RabbitMQ, see AddMessaging.
var builder = WebApplication.CreateBuilder(args);

builder.AddStructuredLogging();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddMessaging(builder.Configuration);

var app = builder.Build();

app.MapHealthEndpoints();

app.Run();
