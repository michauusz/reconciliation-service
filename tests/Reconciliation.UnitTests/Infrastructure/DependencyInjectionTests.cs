using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Reconciliation.Application;
using Reconciliation.Application.Runs;
using Reconciliation.Infrastructure;
using Reconciliation.Infrastructure.Messaging;

namespace Reconciliation.UnitTests.Infrastructure;

/// <summary>The API tests replace the database services, so the real registrations are checked here.</summary>
public sealed class DependencyInjectionTests
{
    [Fact]
    public void Every_registered_service_can_be_created()
    {
        var services = new ServiceCollection().AddLogging().AddApplication().AddInfrastructure(Configuration("Server=unused"))
            .AddMessaging(Configuration("amqp://unused"));

        var build = () => services
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true })
            .Dispose();

        build.Should().NotThrow();
    }

    [Fact]
    public void Data_generator_can_use_the_database_without_the_application_layer()
    {
        var services = new ServiceCollection().AddLogging().AddInfrastructure(Configuration("Server=unused"));

        var build = () => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        build.Should().NotThrow();
    }

    [Fact]
    public void Worker_publishes_consumes_and_reconnects_by_itself()
    {
        var services = new ServiceCollection().AddMessaging(Configuration("amqp://unused"));

        services.Where(s => s.ServiceType == typeof(IHostedService)).Select(s => s.ImplementationType)
            .Should().Contain([typeof(OutboxPublisher), typeof(ReconciliationRequestedConsumer)]);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IConnectionFactory>().Should().BeOfType<ConnectionFactory>().Subject;
        factory.AutomaticRecoveryEnabled.Should().BeFalse("RabbitMqService does it");
        factory.RequestedHeartbeat.Should().BeLessThanOrEqualTo(TimeSpan.FromSeconds(15), "a RabbitMQ that hangs has to be noticed soon");
    }

    [Fact]
    public void Worker_with_wrong_settings_does_not_start()
    {
        using var services = new ServiceCollection()
            .AddSingleton(Configuration("amqp://unused")) // without retry delays
            .AddApplication()
            .AddMessaging(Configuration("amqp://unused"))
            .BuildServiceProvider();

        var start = () => services.GetRequiredService<IStartupValidator>().Validate();

        start.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Missing_connection_string_stops_the_start_and_says_what_to_set(string? connectionString)
    {
        var register = () => new ServiceCollection().AddInfrastructure(Configuration(connectionString));

        register.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings__Reconciliation*");
        var registerMessaging = () => new ServiceCollection().AddMessaging(Configuration(connectionString));
        registerMessaging.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings__RabbitMq*");
    }

    [Theory]
    [InlineData("RetryDelays:0", "00:00:00")]
    [InlineData("RetryDelays:0", "-00:00:05")]
    [InlineData("RetryDelays:0", "2.00:00:00")]
    [InlineData("BatchSize", "0")]
    [InlineData("LeaseDuration", "00:00:01")]
    [InlineData("AbsoluteTolerance", "-1")]
    public void Wrong_worker_setting_is_reported_by_name(string key, string value)
    {
        var read = () => WorkerSettings(("RetryDelays:0", "00:00:05"), (key, value));

        read.Should().Throw<OptionsValidationException>().WithMessage($"*{key.Split(':')[0]}*");
    }

    [Fact]
    public void Number_of_attempts_follows_from_the_retry_delays()
    {
        WorkerSettings(("RetryDelays:0", "00:00:05")).MaxFailedAttempts.Should().Be(2);

        var withoutDelays = () => WorkerSettings();
        withoutDelays.Should().Throw<OptionsValidationException>().WithMessage("*RetryDelays*");
    }

    private static ReconciliationOptions WorkerSettings(params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>();
        foreach (var (key, value) in settings)
        {
            values[$"Reconciliation:{key}"] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddApplication().BuildServiceProvider();

        return services.GetRequiredService<IOptions<ReconciliationOptions>>().Value;
    }

    private static IConfiguration Configuration(string? connectionString) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Reconciliation"] = connectionString,
            ["ConnectionStrings:RabbitMq"] = connectionString,
        })
        .Build();
}
