using System.Reflection;
using NetArchTest.Rules;
using ArchTestResult = NetArchTest.Rules.TestResult;

namespace Reconciliation.ArchitectureTests;

/// <summary>
/// Guards the Clean Architecture dependency rule: dependencies point inwards,
/// towards the domain, never outwards towards infrastructure or hosts.
/// </summary>
public sealed class LayerDependencyTests
{
    private const string Domain = "Reconciliation.Domain";
    private const string Application = "Reconciliation.Application";
    private const string Infrastructure = "Reconciliation.Infrastructure";
    private const string Api = "Reconciliation.Api";
    private const string Worker = "Reconciliation.Worker";
    private const string Hosting = "Reconciliation.Hosting";

    [Fact]
    public void Domain_does_not_depend_on_other_layers()
    {
        var result = Types.InAssembly(Load(Domain))
            .Should()
            .NotHaveDependencyOnAny(Application, Infrastructure, Hosting, Api, Worker)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_hosts()
    {
        var result = Types.InAssembly(Load(Application))
            .Should()
            .NotHaveDependencyOnAny(Infrastructure, Hosting, Api, Worker)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_hosts()
    {
        var result = Types.InAssembly(Load(Infrastructure))
            .Should()
            .NotHaveDependencyOnAny(Hosting, Api, Worker)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Domain_and_application_do_not_know_the_database_and_the_message_broker()
    {
        var result = Types.InAssemblies([Load(Domain), Load(Application)])
            .Should()
            .NotHaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Microsoft.Data.SqlClient", "Dapper", "RabbitMQ.Client")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>The others write to the ILogger of .NET.</summary>
    [Fact]
    public void Only_the_hosts_know_the_logging_library()
    {
        var result = Types.InAssemblies([Load(Domain), Load(Application), Load(Infrastructure)])
            .Should()
            .NotHaveDependencyOnAny("Serilog")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Domain_does_not_know_the_application_libraries()
    {
        var result = Types.InAssembly(Load(Domain))
            .Should()
            .NotHaveDependencyOnAny("MediatR", "FluentValidation")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Domain_and_application_do_not_know_the_web()
    {
        var result = Types.InAssemblies([Load(Domain), Load(Application)])
            .Should()
            .NotHaveDependencyOnAny("Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    /// <summary>Only Program.cs may know the infrastructure, to register it.</summary>
    [Fact]
    public void Endpoints_reach_the_database_only_through_the_application()
    {
        var result = Types.InAssembly(Load(Api))
            .That()
            .ResideInNamespace(Api)
            .Should()
            .NotHaveDependencyOnAny(Infrastructure, "Microsoft.EntityFrameworkCore", "Microsoft.Data.SqlClient", "Dapper")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    // Loaded by name: the test project references the hosts, so every layer is in the output folder.
    private static Assembly Load(string assemblyName) => Assembly.Load(new AssemblyName(assemblyName));

    private static string Describe(ArchTestResult result) =>
        "Types breaking the rule: " + string.Join(", ", result.FailingTypes.Select(t => t.FullName));
}
