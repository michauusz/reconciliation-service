using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;

namespace Reconciliation.UnitTests.Api;

public sealed class OpenApiTests : IDisposable
{
    private const string Document = "/openapi/v1.json";

    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Production_answers_health_checks_but_does_not_publish_the_documentation()
    {
        using var client = _factory.CreateClient();

        (await StatusOfAsync(client, "/health/live")).Should().Be(HttpStatusCode.OK);
        (await StatusOfAsync(client, Document)).Should().Be(HttpStatusCode.NotFound);
        (await StatusOfAsync(client, "/scalar/")).Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Document_describes_what_the_api_really_does()
    {
        await using var development = _factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
        using var client = development.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>(Document, TestContext.Current.CancellationToken);

        var schemas = document.GetProperty("components").GetProperty("schemas");
        Texts(schemas.GetProperty("CreateRunRequest").GetProperty("required")).Should().Equal("periodFrom", "periodTo");
        schemas.GetProperty("CreateRunRequest").GetProperty("properties").GetProperty("periodTo")
            .GetProperty("description").GetString().Should().Be("Last day of the period, included.");
        schemas.GetProperty("PagedResultOfResultDetails").GetProperty("properties").GetProperty("totalCount")
            .GetProperty("type").GetString().Should().Be("integer", "numbers are never sent as text");
        schemas.GetProperty("ResultDetails").GetProperty("properties").GetProperty("difference")
            .GetProperty("description").GetString().Should().StartWith("Invoice net minus order total");

        var runs = document.GetProperty("paths");
        runs.GetProperty("/api/reconciliation-runs").GetProperty("post").GetProperty("responses").GetProperty("202")
            .GetProperty("headers").EnumerateObject().Select(h => h.Name).Should().BeEquivalentTo("Location", "Retry-After");

        foreach (var operation in runs.EnumerateObject().SelectMany(path => path.Value.EnumerateObject()))
        {
            operation.Value.GetProperty("responses").TryGetProperty("400", out _).Should().BeTrue("every endpoint rejects unknown query parameters");
        }

        var parameters = runs.GetProperty("/api/reconciliation-runs/{id}/results").GetProperty("get").GetProperty("parameters")
            .EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("schema"));
        Texts(parameters["status"].GetProperty("enum")).Should().Contain("AmountMismatch").And.HaveCount(6);
        parameters["pageSize"].GetProperty("maximum").GetInt32().Should().Be(200);
        parameters["pageSize"].GetProperty("default").GetInt32().Should().Be(50);

        runs.GetProperty("/api/reports/discrepancies-by-supplier").GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Should().HaveCount(2).And.OnlyContain(p => p.GetProperty("required").GetBoolean());
    }

    private static async Task<HttpStatusCode> StatusOfAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static IEnumerable<string?> Texts(JsonElement array) => array.EnumerateArray().Select(e => e.GetString());
}
