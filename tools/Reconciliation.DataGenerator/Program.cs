// Creates or updates the tables of the local database and fills it with sample suppliers, orders and invoices.
// "docker compose up" does it by itself. To do it alone, from the repository folder:
//
//   docker compose run --rm --build sample-data
//   docker compose run --rm --build sample-data --reset      deletes the database first
//
// Without Docker: dotnet run --project tools/Reconciliation.DataGenerator -- --reset

using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Reconciliation.DataGenerator;
using Reconciliation.Infrastructure;
using Reconciliation.Infrastructure.Persistence;

const int SupplierCount = 50;
const int OrderCount = 20_000;
const int Seed = 2025;

// The arguments are not passed on: as configuration they could change the environment or the database.
// "dotnet run --project" keeps the caller's folder, so look for the settings next to the program.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });

var problem = SafetyCheck.FindProblem(
    args,
    builder.Environment.EnvironmentName,
    builder.Configuration.GetConnectionString(DependencyInjection.ConnectionStringName),
    inContainer: Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true"); // set by the .NET images
if (problem is not null)
{
    Console.Error.WriteLine($"Refusing to run. {problem}");
    return 1;
}

builder.Services.AddInfrastructure(builder.Configuration);
using var host = builder.Build();
await using var scope = host.Services.CreateAsyncScope();
var db = scope.ServiceProvider.GetRequiredService<ReconciliationDbContext>();

if (args.Contains(SafetyCheck.ResetArgument))
{
    Console.WriteLine($"Dropping database '{SafetyCheck.DatabaseName}' on {db.Database.GetDbConnection().DataSource}...");
    await db.Database.EnsureDeletedAsync();
}

Console.WriteLine("Applying migrations...");
await db.Database.MigrateAsync();

if (await db.Suppliers.AnyAsync())
{
    Console.WriteLine("The database already contains data, so nothing is added. To delete it and start over, use --reset.");
    return 0;
}

var stopwatch = Stopwatch.StartNew();
var dataset = DatasetGenerator.Generate(SupplierCount, OrderCount, Seed);

await DatasetWriter.SaveAsync(db, dataset);

Console.WriteLine(
    $"Saved {dataset.Suppliers.Count} suppliers, {dataset.Orders.Count} orders and {dataset.Invoices.Count} invoices "
    + $"in {stopwatch.Elapsed.TotalSeconds:0.0} s.");
Console.WriteLine($"Reconciling {DatasetGenerator.PeriodFrom:yyyy-MM-dd} to {DatasetGenerator.PeriodTo:yyyy-MM-dd} should give:");
foreach (var (status, count) in dataset.ExpectedResults)
{
    Console.WriteLine($"  {status,-17}{count,7}");
}

return 0;
