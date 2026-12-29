using AwesomeAssertions;
using Reconciliation.DataGenerator;

namespace Reconciliation.UnitTests.DataGenerator;

public sealed class SafetyCheckTests
{
    private const string LocalDatabase = "Server=127.0.0.1,14330;Database=Reconciliation";

    [Theory]
    [InlineData(LocalDatabase)]
    [InlineData("Server=LocalHost;Database=Reconciliation")]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Database=Reconciliation")]
    public void Local_project_database_in_development_is_allowed(string connectionString)
    {
        SafetyCheck.FindProblem([], "Development", connectionString, inContainer: false).Should().BeNull();
        SafetyCheck.FindProblem(["--reset"], "Development", connectionString, inContainer: false).Should().BeNull();
    }

    [Theory]
    [InlineData("Server=sql.example.com;Database=Reconciliation")]
    [InlineData("Server=localhost.example.com;Database=Reconciliation")]
    [InlineData("Server=sqlserver;Database=Reconciliation")] // outside docker compose it can be any server
    [InlineData("Server=127.0.0.1;Database=SomebodyElsesData")]
    [InlineData("Server=127.0.0.1")] // no database: the server would pick the login's default one
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_database_is_refused(string? connectionString)
    {
        SafetyCheck.FindProblem(["--reset"], "Development", connectionString, inContainer: false).Should().NotBeNull();
    }

    [Theory]
    [InlineData("Server=sqlserver;Database=Reconciliation", true)]
    [InlineData("Server=sqlserver;Database=SomebodyElsesData", false)]
    [InlineData("Server=sqlserver.example.com;Database=Reconciliation", false)]
    public void In_a_container_the_database_of_docker_compose_is_allowed_too(string connectionString, bool allowed)
    {
        (SafetyCheck.FindProblem(["--reset"], "Development", connectionString, inContainer: true) is null).Should().Be(allowed);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("")]
    public void Other_environments_are_refused(string environment)
    {
        SafetyCheck.FindProblem([], environment, LocalDatabase, inContainer: false).Should().NotBeNull();
    }

    [Theory]
    [InlineData("--reset", "--environment", "Production")]
    [InlineData("--environment", "Development")]
    [InlineData("--rest")]
    public void Unknown_arguments_are_refused(params string[] args)
    {
        SafetyCheck.FindProblem(args, "Development", LocalDatabase, inContainer: false).Should().NotBeNull();
    }
}
