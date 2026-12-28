using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using NSubstitute;
using Reconciliation.Application.Reports;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Api;

public sealed class ReportEndpointsTests : IDisposable
{
    private const string Report = "/api/reports/discrepancies-by-supplier";

    private readonly ApiFactory _api = new();
    private readonly HttpClient _client;

    public ReportEndpointsTests() => _client = _api.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task Report_shows_the_period_and_the_suppliers()
    {
        var supplier = new SupplierDiscrepancies(1, Guid.NewGuid(), "Paper & Co", 8, 2, 25.00m, 66.67m, ResultStatus.AmountMismatch, 2);
        var withoutProblems = new SupplierDiscrepancies(2, Guid.NewGuid(), "Ink", 3, 0, 0m, 0m, null, 0);
        _api.Reports.GetDiscrepanciesBySupplierAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), Arg.Any<CancellationToken>())
            .Returns([supplier, withoutProblems]);

        var report = await _client.GetFromJsonAsync<JsonElement>($"{Report}?from=2026-03-01&to=2026-03-31", TestContext.Current.CancellationToken);

        report.GetProperty("from").GetString().Should().Be("2026-03-01");
        report.GetProperty("to").GetString().Should().Be("2026-03-31");
        var suppliers = report.GetProperty("suppliers").EnumerateArray().ToList();
        suppliers.Should().HaveCount(2);
        suppliers[0].GetProperty("shareOfAllPercent").GetDecimal().Should().Be(66.67m);
        suppliers[0].GetProperty("mostCommonProblem").GetString().Should().Be("AmountMismatch");
        suppliers[1].GetProperty("mostCommonProblem").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData("", "from", "to")]
    [InlineData("?from=2026-03-01", "to")]
    [InlineData("?to=2026-03-31", "from")]
    [InlineData("?from=2026-03-02&to=2026-03-01", "to")]
    [InlineData("?from=2026-03-01&to=31.03.2026", "to")]
    [InlineData("?from=03/04/2026&to=2026-04-30", "from")] // March or April?
    [InlineData("?from=1 March 2026&to=2026-03-31T10:00:00", "from", "to")]
    [InlineData("?from=2026-03-01&to=2026-3-31", "to")]
    [InlineData("?from=2026-03-01&to=2026-03-31&supplier=1", "supplier")]
    public async Task Wrong_period_is_explained_by_parameter(string query, params string[] parameters)
    {
        using var response = await _client.GetAsync(Report + query, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Should().BeEquivalentTo(parameters);
        _api.Reports.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("31.03.2026")] // ASP.NET Core cannot read it
    [InlineData("03/04/2026")] // ASP.NET Core can, but we refuse it
    public async Task Wrong_date_is_answered_with_the_right_format(string date)
    {
        using var response = await _client.GetAsync($"{Report}?from=2026-03-01&to={date}", TestContext.Current.CancellationToken);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("errors").GetProperty("to")[0].GetString().Should().EndWith("Dates use yyyy-MM-dd.");
    }

    [Fact]
    public async Task One_day_is_a_period()
    {
        _api.Reports.GetDiscrepanciesBySupplierAsync(default, default, TestContext.Current.CancellationToken).ReturnsForAnyArgs([]);

        using var response = await _client.GetAsync($"{Report}?from=2026-03-01&to=2026-03-01", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
