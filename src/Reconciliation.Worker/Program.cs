using Reconciliation.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHostedService<ReconciliationWorker>();

builder.Build().Run();
