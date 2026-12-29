using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;

namespace Reconciliation.DataGenerator;

/// <summary>
/// The generator can delete a whole database, so it runs only against the project's own database on this
/// machine. The environment check alone is weak, because "dotnet run" sets Development by itself.
/// </summary>
public static class SafetyCheck
{
    public const string ResetArgument = "--reset";
    public const string DatabaseName = "Reconciliation";

    private static readonly string[] _localServers = ["127.0.0.1", "localhost", ".", "(local)", "(localdb)"];

    // In a container of docker compose this name is always the database next to it. Elsewhere it can be any server of a network.
    private const string ServerInDockerCompose = "sqlserver";

    /// <summary>Returns why the generator must not run, or null if it may.</summary>
    public static string? FindProblem(IReadOnlyList<string> args, string environment, string? connectionString, bool inContainer)
    {
        // A mistyped or unknown argument must not be ignored by a program that deletes data.
        if (args.FirstOrDefault(a => a != ResetArgument) is { } unknown)
        {
            return $"Unknown argument '{unknown}'. The only one is {ResetArgument}.";
        }

        if (environment != Environments.Development)
        {
            return $"The environment is '{environment}', not {Environments.Development}.";
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return "The connection string is missing.";
        }

        var target = new SqlConnectionStringBuilder(connectionString);
        var server = target.DataSource.Split(',', '\\')[0].Trim();

        if (!_localServers.Contains(server, StringComparer.OrdinalIgnoreCase) && !(inContainer && server == ServerInDockerCompose))
        {
            return $"The server '{target.DataSource}' is not on this machine.";
        }

        return target.InitialCatalog == DatabaseName
            ? null
            : $"The database is '{target.InitialCatalog}', not '{DatabaseName}'.";
    }
}
