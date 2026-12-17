var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();

var app = builder.Build();

// Liveness only says "the process is up". Readiness checks for SQL Server and RabbitMQ come later.
app.MapHealthChecks("/health/live");

app.Run();
