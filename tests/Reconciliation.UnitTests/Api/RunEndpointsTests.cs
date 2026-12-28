using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Reconciliation.Application.Common;
using Reconciliation.Application.Runs.GetResults;
using Reconciliation.Application.Runs.GetRun;
using Reconciliation.Domain.Runs;

namespace Reconciliation.UnitTests.Api;

public sealed class RunEndpointsTests : IDisposable
{
    private const string Runs = "/api/reconciliation-runs";
    private const string ValidBody = """{ "periodFrom": "2026-03-01", "periodTo": "2026-03-31" }""";
    private const string CancelledBySqlClient = "Operation cancelled by user.";

    private static readonly Guid _runId = new("0193f0a0-0000-7000-8000-000000000001");

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public RunEndpointsTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Post_saves_the_requested_run_and_points_to_its_status()
    {
        ReconciliationRun? saved = null;
        _factory.Runs.Add(Arg.Do<ReconciliationRun>(run => saved = run));
        _factory.Suppliers.ExistsAsync(TestData.SupplierA, Arg.Any<CancellationToken>()).Returns(true);

        var response = await PostAsync(
            $$"""{ "periodFrom": "2026-03-01", "periodTo": "2026-03-31", "supplierId": "{{TestData.SupplierA}}" }""");

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        saved!.PeriodFrom.Should().Be(new DateOnly(2026, 3, 1));
        saved.PeriodTo.Should().Be(new DateOnly(2026, 3, 31));
        saved.SupplierId.Should().Be(TestData.SupplierA);
        response.Headers.Location!.OriginalString.Should().Be($"{Runs}/{saved.Id}");
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(2));
        await ShouldBeJsonAsync(response, $$"""{ "id": "{{saved.Id}}", "statusUrl": "{{Runs}}/{{saved.Id}}" }""");
        await _factory.Runs.Received(1).SaveChangesAsync(TokenOfTheRequest());
    }

    [Fact]
    public async Task Post_that_could_not_be_saved_is_an_error_and_not_accepted()
    {
        _factory.Runs.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("no database"));

        var response = await PostAsync(ValidBody);

        await ShouldBeProblemAsync(response, HttpStatusCode.InternalServerError);
        response.Headers.Location.Should().BeNull();
    }

    [Theory]
    [InlineData("""{ "periodFrom": "2026-03-01" }""", "periodTo", "The last day of the period is required.")]
    [InlineData("""{ "periodFrom": "2026-03-31", "periodTo": "2026-03-01" }""", "periodTo", "The period cannot end before it starts.")]
    [InlineData("""{ "periodFrom": "2026-03-01", "periodTo": "2026-03-31", "supplierId": "0193f0a0-0000-7000-8000-00000000000b" }""", "supplierId", "does not exist")]
    [InlineData("""{ "periodFrom": "2026-03-01", "periodTo": "2026-03-31", "suplierId": "x" }""", "suplierId", "Unknown")]
    [InlineData("""{ "period from": "2026-03-01", "periodTo": "2026-03-31" }""", "$['period from']", "Unknown")]
    [InlineData("""{ "periodFrom": "01.03.2026", "periodTo": "2026-03-31" }""", "periodFrom", "yyyy-MM-dd")]
    [InlineData("""{ "periodFrom": "2026-03-01", "periodFrom": "2026-04-01", "periodTo": "2026-04-30" }""", "periodFrom", "repeated")]
    public async Task Post_with_a_wrong_field_names_it_and_saves_nothing(string body, string field, string message)
    {
        var response = await PostAsync(body);

        await ShouldBeFieldErrorAsync(response, field, message);
        await _factory.Runs.DidNotReceiveWithAnyArgs().SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task Post_without_a_json_object_explains_why_and_hides_our_types(string body)
    {
        var problem = await ShouldBeProblemAsync(await PostAsync(body), HttpStatusCode.BadRequest);

        problem.GetProperty("detail").GetString().Should().Be("The request cannot be read. If it needs a body, send a valid JSON object.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task Post_that_is_not_declared_as_json_says_what_to_send(string? contentType)
    {
        using var body = new ByteArrayContent(Encoding.UTF8.GetBytes(ValidBody));
        body.Headers.ContentType = contentType is null ? null : new MediaTypeHeaderValue(contentType);

        var response = await _client.PostAsync(Runs, body, TestContext.Current.CancellationToken);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.UnsupportedMediaType);
        problem.GetProperty("detail").GetString().Should().Contain("application/json");
    }

    [Fact]
    public async Task Post_with_a_supplier_in_the_query_does_not_start_a_run_for_all_suppliers()
    {
        using var body = new StringContent(ValidBody, Encoding.UTF8, "application/json");

        var response = await _client.PostAsync($"{Runs}?supplierId=1", body, TestContext.Current.CancellationToken);

        await ShouldBeFieldErrorAsync(response, "supplierId", "no such query parameter");
        await _factory.Runs.DidNotReceiveWithAnyArgs().SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(RunStatus.Pending, true)]
    [InlineData(RunStatus.Running, true)]
    [InlineData(RunStatus.Completed, false)]
    [InlineData(RunStatus.Failed, false)]
    public async Task Get_returns_the_run_and_asks_to_retry_only_while_it_is_not_finished(RunStatus status, bool retry)
    {
        var requested = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        _factory.Queries.GetRunAsync(_runId, Arg.Any<CancellationToken>()).Returns(new RunDetails(
            _runId, status, 40, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), TestData.SupplierA,
            requested, requested.AddSeconds(1), null, "why", new RunCounts(1, 2, 3, 4, 5, 6)));

        var response = await GetAsync($"{Runs}/{_runId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (response.Headers.RetryAfter is not null).Should().Be(retry);
        await ShouldBeJsonAsync(response, $$"""
            {
              "id": "{{_runId}}", "status": "{{status}}", "progress": 40,
              "periodFrom": "2026-03-01", "periodTo": "2026-03-31", "supplierId": "{{TestData.SupplierA}}",
              "requestedAt": "2026-04-01T12:00:00+00:00", "startedAt": "2026-04-01T12:00:01+00:00", "finishedAt": null,
              "failureReason": "why",
              "counts": {
                "matched": 1, "amountMismatch": 2, "missingOrder": 3, "missingInvoice": 4, "duplicate": 5, "currencyMismatch": 6
              }
            }
            """);
    }

    [Fact]
    public async Task Get_has_no_query_parameters()
    {
        await ShouldBeFieldErrorAsync(await GetAsync($"{Runs}/{_runId}?status=Matched"), "status", "no such query parameter");
    }

    [Fact]
    public async Task Results_pass_the_filter_and_the_page_on()
    {
        var invoiceId = Guid.NewGuid();
        var item = new ResultDetails(
            _runId, ResultStatus.AmountMismatch, "why", -5.5m, "EUR", TestData.SupplierA, "Nordic Paper", invoiceId, "INV-1", null, "PO-1");
        _factory.Queries
            .GetResultsAsync(new GetResultsQuery(_runId, ResultStatus.AmountMismatch, 3, 10), Arg.Any<CancellationToken>())
            .Returns(new RunResults(RunStatus.Completed, new PagedResult<ResultDetails>([item], 3, 10, 21)));

        var response = await GetAsync($"{Runs}/{_runId}/results?status=amountMismatch&page=3&PAGESIZE=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await ShouldBeJsonAsync(response, $$"""
            {
              "runStatus": "Completed",
              "results": {
                "items": [{
                  "id": "{{_runId}}", "status": "AmountMismatch", "reason": "why", "difference": -5.5, "currency": "EUR",
                  "supplierId": "{{TestData.SupplierA}}", "supplierName": "Nordic Paper",
                  "invoiceId": "{{invoiceId}}", "invoiceNumber": "INV-1", "purchaseOrderId": null, "purchaseOrderNumber": "PO-1"
                }],
                "page": 3, "pageSize": 10, "totalCount": 21, "totalPages": 3
              }
            }
            """);
    }

    [Fact]
    public async Task Results_without_a_query_are_the_first_50_of_every_status()
    {
        await GetAsync($"{Runs}/{_runId}/results");

        await _factory.Queries.Received(1).GetResultsAsync(new GetResultsQuery(_runId, null, 1, 50), TokenOfTheRequest());
    }

    [Theory]
    [InlineData("status=Nonsense", "status", "Matched, AmountMismatch")]
    [InlineData("status=", "status", "must be one of")]
    [InlineData("status=1", "status", "must be one of")]
    [InlineData("status=Matched,AmountMismatch", "status", "must be one of")] // 1 | 2 = 3, which is MissingOrder
    [InlineData("status=Matched&status=AmountMismatch", "status", "must be one of")]
    [InlineData("stauts=Matched", "stauts", "no such query parameter")]
    [InlineData("STATUS2=Matched", "STATUS2", "no such query parameter")]
    [InlineData("id=5", "id", "no such query parameter")]
    [InlineData("sender=5", "sender", "no such query parameter")]
    [InlineData("page=abc", "page", "wrong format")]
    [InlineData("pageSize=abc", "pageSize", "wrong format")]
    [InlineData("page=0", "page", "greater than or equal to '1'")]
    [InlineData("pageSize=0", "pageSize", "between 1 and 200")]
    [InlineData("pageSize=201", "pageSize", "between 1 and 200")]
    public async Task Results_with_a_wrong_query_name_the_parameter(string query, string parameter, string message)
    {
        await ShouldBeFieldErrorAsync(await GetAsync($"{Runs}/{_runId}/results?{query}"), parameter, message);
        await _factory.Queries.DidNotReceiveWithAnyArgs().GetResultsAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Wrong_number_is_not_explained_with_the_format_of_dates()
    {
        var problem = await ReadAsync(await GetAsync($"{Runs}/{_runId}/results?page=abc"));

        problem.GetProperty("errors").GetProperty("page")[0].GetString().Should().Be("The value has the wrong format.");
    }

    [Fact]
    public async Task Unknown_run_is_not_found()
    {
        await ShouldBeProblemAsync(await GetAsync($"{Runs}/{_runId}"), HttpStatusCode.NotFound);
        await ShouldBeProblemAsync(await GetAsync($"{Runs}/{_runId}/results"), HttpStatusCode.NotFound);

        // Both answers come from the lookup and not from a missing route.
        await _factory.Queries.Received(1).GetRunAsync(_runId, Arg.Any<CancellationToken>());
        await _factory.Queries.ReceivedWithAnyArgs(1).GetResultsAsync(default!, TestContext.Current.CancellationToken);

        await ShouldBeProblemAsync(await GetAsync($"{Runs}/not-a-guid"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Caller_that_does_not_accept_json_still_gets_the_explanation()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Runs}/{_runId}/results?page=0");
        request.Headers.Add("Accept", "text/html");

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        await ShouldBeFieldErrorAsync(response, "page", "greater than");
        _factory.Logs.HasException.Should().BeFalse("a mistake of the caller is not a server error");
    }

    [Fact]
    public async Task Our_own_errors_are_logged_and_do_not_reveal_details()
    {
        _factory.Queries.GetRunAsync(_runId, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("secret server name"));

        var response = await GetAsync($"{Runs}/{_runId}");

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.InternalServerError);
        problem.GetRawText().Should().NotContain("secret");
        var (level, exception) = await _factory.Logs.FirstExceptionAsync(TestContext.Current.CancellationToken);
        level.Should().Be(LogLevel.Error);
        exception.Message.Should().Be("secret server name");
    }

    [Fact]
    public async Task Caller_that_gives_up_cancels_the_query_and_is_not_a_server_error()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _factory.Queries.GetRunAsync(_runId, Arg.Any<CancellationToken>())
            .Returns(call => WaitUntilCancelledAsync(caller, call.Arg<CancellationToken>()));

        var act = () => _client.GetAsync($"{Runs}/{_runId}", caller.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        var (level, exception) = await _factory.Logs.FirstExceptionAsync(TestContext.Current.CancellationToken);
        exception.Message.Should().Be(CancelledBySqlClient);
        level.Should().Be(LogLevel.Information);

        await _factory.DisposeAsync(); // waits for the end of the request, so nothing can be logged later
        _factory.Logs.HasError.Should().BeFalse();
    }

    /// <summary>Unlike CancellationToken.None, it can be cancelled when the caller disconnects.</summary>
    private static CancellationToken TokenOfTheRequest() => Arg.Is<CancellationToken>(token => token.CanBeCanceled);

    /// <summary>A slow query whose caller gives up. It ends early only if the token of the request reaches it.</summary>
    private static async Task<RunDetails?> WaitUntilCancelledAsync(CancellationTokenSource caller, CancellationToken queryToken)
    {
        await caller.CancelAsync();
        await Task.Delay(TimeSpan.FromSeconds(5), queryToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // SqlClient reports a cancelled command as a SqlException, not as an OperationCanceledException.
        throw new InvalidOperationException(queryToken.IsCancellationRequested ? CancelledBySqlClient : "The query was never cancelled.");
    }

    private Task<HttpResponseMessage> PostAsync(string json) =>
        _client.PostAsync(Runs, new StringContent(json, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

    private Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url, TestContext.Current.CancellationToken);

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    /// <summary>Compares the whole body: a renamed, missing or additional field breaks the callers of the API.</summary>
    private static async Task ShouldBeJsonAsync(HttpResponseMessage response, string expected)
    {
        var actual = await ReadAsync(response);
        JsonElement.DeepEquals(actual, JsonElement.Parse(expected)).Should().BeTrue($"the body was {actual.GetRawText()}");
    }

    private static async Task ShouldBeFieldErrorAsync(HttpResponseMessage response, string field, string message)
    {
        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        var error = problem.GetProperty("errors").EnumerateObject().Should().ContainSingle().Subject;
        error.Name.Should().Be(field);
        error.Value[0].GetString().Should().Contain(message);
    }

    private static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await ReadAsync(response);
        problem.GetProperty("status").GetInt32().Should().Be((int)status);
        problem.GetRawText().Should().NotContain("Reconciliation.").And.NotContain("System.");

        return problem;
    }
}
