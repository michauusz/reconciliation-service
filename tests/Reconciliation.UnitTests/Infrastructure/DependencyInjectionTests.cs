using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reconciliation.Application;
using Reconciliation.Infrastructure;

namespace Reconciliation.UnitTests.Infrastructure;

/// <summary>The API tests replace the database services, so the real registrations are checked here.</summary>
public sealed class DependencyInjectionTests
{
    [Fact]
    public void Every_registered_service_can_be_created()
    {
        var services = new ServiceCollection().AddLogging().AddApplication().AddInfrastructure(Configuration("Server=unused"));

        var build = () => services
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true })
            .Dispose();

        build.Should().NotThrow();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Missing_connection_string_stops_the_start_and_says_what_to_set(string? connectionString)
    {
        var register = () => new ServiceCollection().AddInfrastructure(Configuration(connectionString));

        register.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings__Reconciliation*");
    }

    private static IConfiguration Configuration(string? connectionString) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Reconciliation"] = connectionString })
        .Build();
}
