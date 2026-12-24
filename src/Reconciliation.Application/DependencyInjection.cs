using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Reconciliation.Application.Common;
using Reconciliation.Application.Runs;
using Reconciliation.Domain.Matching;

namespace Reconciliation.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        // Always English. By default the messages follow the language of the server the API runs on.
        ValidatorOptions.Global.LanguageManager.Enabled = false;

        services.TryAddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(assembly);
        services.AddMediatR(configuration =>
        {
            configuration.RegisterServicesFromAssembly(assembly);
            configuration.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        services.AddOptions<ReconciliationOptions>().BindConfiguration(ReconciliationOptions.SectionName).ValidateDataAnnotations();
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ReconciliationOptions>>().Value;
            return InvoiceMatcher.CreateDefault(new AmountTolerance(options.AbsoluteTolerance, options.PercentTolerance));
        });

        return services;
    }
}
