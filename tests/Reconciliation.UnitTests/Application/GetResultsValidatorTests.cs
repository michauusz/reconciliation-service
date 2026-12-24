using System.Globalization;
using AwesomeAssertions;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Reconciliation.Application;
using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Application;

public sealed class GetResultsValidatorTests
{
    [Fact]
    public void Messages_are_in_english_whatever_the_language_of_the_server()
    {
        using var services = new ServiceCollection().AddApplication().BuildServiceProvider();
        var validator = services.GetRequiredService<IValidator<GetResultsQuery>>();
        CultureInfo.CurrentUICulture = new CultureInfo("pl-PL"); // for this test only

        var result = validator.Validate(new GetResultsQuery(Guid.NewGuid(), Status: null, Page: 1, PageSize: 201));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Contain("must be between 1 and 200");
    }

    [Fact]
    public void Status_outside_the_enum_is_rejected()
    {
        var result = new GetResultsValidator().Validate(new GetResultsQuery(Guid.NewGuid(), (ResultStatus)99, Page: 1, PageSize: 50));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Status");
    }
}
