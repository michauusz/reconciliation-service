using System.Net;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.Matching;
using Reconciliation.Domain.Runs;
using Reconciliation.IntegrationTests.Setup;
using static Reconciliation.IntegrationTests.Setup.Documents;

namespace Reconciliation.IntegrationTests;

/// <summary>What the API reads from and writes to a real database. No worker takes part.</summary>
public sealed class RunQueriesTests(Containers containers) : IntegrationTest(containers)
{
    [Fact]
    public async Task Accepted_request_saves_the_run_and_its_message()
    {
        var supplier = Supplier();
        await App.SaveAsync(supplier);

        var runId = await App.RequestRunAsync(March1, March31, supplier.Id);

        var run = await App.GetRunAsync(runId);
        run.Should().BeEquivalentTo(new
        {
            Id = runId,
            Status = RunStatus.Pending,
            Progress = 0,
            PeriodFrom = March1,
            PeriodTo = March31,
            SupplierId = supplier.Id,
            FailureReason = (string?)null,
        });
        await using var db = App.OpenDatabase();
        var message = await db.OutboxMessages.SingleAsync(Token);
        message.Type.Should().Be("ReconciliationRequested");
        message.Payload.Should().Be($$"""{"runId":"{{runId}}"}""");
    }

    [Fact]
    public async Task Request_for_an_unknown_supplier_saves_nothing()
    {
        var request = () => App.RequestRunAsync(March1, March31, supplierId: Guid.NewGuid());

        (await request.Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var db = App.OpenDatabase();
        (await db.Runs.CountAsync(Token)).Should().Be(0);
        (await db.OutboxMessages.CountAsync(Token)).Should().Be(0);
    }

    [Fact]
    public async Task Pages_contain_every_result_once_and_can_be_filtered_by_status()
    {
        var supplier = Supplier();
        var run = ReconciliationRun.Create(March1, March31, supplierId: null, DateTimeOffset.UtcNow);
        var anotherRun = ReconciliationRun.Create(March1, March31, supplierId: null, DateTimeOffset.UtcNow);
        var invoices = Enumerable.Range(0, 7).Select(i => Invoice($"INV-{i}", supplier, March1)).ToList();
        await App.SaveAsync([supplier, run, anotherRun, .. invoices]);
        await App.SaveAsync(
        [
            .. invoices.Select((invoice, i) => Result(run, invoice, i < 5 ? ResultStatus.MissingOrder : ResultStatus.Duplicate)),
            Result(anotherRun, invoices[0], ResultStatus.Duplicate),
        ]);

        var first = await App.GetResultsAsync(run.Id, "?page=1&pageSize=3");
        var second = await App.GetResultsAsync(run.Id, "?page=2&pageSize=3");
        var third = await App.GetResultsAsync(run.Id, "?page=3&pageSize=3");
        var fourth = await App.GetResultsAsync(run.Id, "?page=4&pageSize=3");
        var duplicates = await App.GetResultsAsync(run.Id, "?status=Duplicate");

        first.Results.TotalCount.Should().Be(7);
        new[] { first, second, third, fourth }.Select(p => p.Results.Items.Count).Should().Equal(3, 3, 1, 0);
        new[] { first, second, third }.SelectMany(p => p.Results.Items).Select(r => r.InvoiceId)
            .Should().BeEquivalentTo(invoices.Select(i => (Guid?)i.Id));
        duplicates.Results.TotalCount.Should().Be(2);
        duplicates.Results.Items.Select(r => r.InvoiceNumber).Should().BeEquivalentTo("INV-5", "INV-6");
    }

    [Fact]
    public async Task Result_shows_the_invoice_or_the_order_that_has_none()
    {
        var supplier = Supplier("Paper & Co");
        var order = Order("PO-1", supplier, March1);
        var invoice = Invoice("INV-1", supplier, March1, order: "PO-1", net: 120.50m);
        var orderWithoutInvoice = Order("PO-2", supplier, March1);
        var run = ReconciliationRun.Create(March1, March31, supplierId: null, DateTimeOffset.UtcNow);
        await App.SaveAsync(supplier, order, invoice, orderWithoutInvoice, run);
        await App.SaveAsync(
            ReconciliationResult.ForInvoice(run.Id, invoice, order, new MatchOutcome(ResultStatus.AmountMismatch, 20.50m, "too much")),
            ReconciliationResult.ForOrderWithoutInvoice(run.Id, orderWithoutInvoice, new MatchOutcome(ResultStatus.MissingInvoice, null, "none")));

        var results = (await App.GetResultsAsync(run.Id)).Results.Items;

        results.Should().BeEquivalentTo(
        [
            new
            {
                Status = ResultStatus.AmountMismatch,
                Reason = "too much",
                Difference = (decimal?)20.50m,
                Currency = "EUR",
                SupplierId = supplier.Id,
                SupplierName = "Paper & Co",
                InvoiceId = (Guid?)invoice.Id,
                InvoiceNumber = (string?)"INV-1",
                PurchaseOrderId = (Guid?)order.Id,
                PurchaseOrderNumber = "PO-1",
            },
            new
            {
                Status = ResultStatus.MissingInvoice,
                Reason = "none",
                Difference = (decimal?)null,
                Currency = "EUR",
                SupplierId = supplier.Id,
                SupplierName = "Paper & Co",
                InvoiceId = (Guid?)null,
                InvoiceNumber = (string?)null,
                PurchaseOrderId = (Guid?)orderWithoutInvoice.Id,
                PurchaseOrderNumber = "PO-2",
            },
        ]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/results")]
    public async Task Unknown_run_is_not_found(string path)
    {
        var response = await App.Api.GetAsync($"/api/reconciliation-runs/{Guid.NewGuid()}{path}", Token);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static ReconciliationResult Result(ReconciliationRun run, Invoice invoice, ResultStatus status) =>
        ReconciliationResult.ForInvoice(run.Id, invoice, order: null, new MatchOutcome(status, null, "test"));
}
