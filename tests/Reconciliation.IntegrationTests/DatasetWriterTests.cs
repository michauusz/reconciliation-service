using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.DataGenerator;
using Reconciliation.IntegrationTests.Setup;

namespace Reconciliation.IntegrationTests;

public sealed class DatasetWriterTests(Containers containers) : IntegrationTest(containers)
{
    private readonly Dataset _dataset = DatasetGenerator.Generate(supplierCount: 5, orderCount: 1_200, seed: 1); // more than one chunk

    [Fact]
    public async Task Whole_dataset_is_saved()
    {
        await using var db = App.OpenDatabase();

        await DatasetWriter.SaveAsync(db, _dataset, Token);

        (await CountAsync()).Should().Be((_dataset.Suppliers.Count, _dataset.Orders.Count, _dataset.Invoices.Count));
    }

    [Fact]
    public async Task Interrupted_generator_leaves_nothing_that_the_next_start_could_take_for_the_whole()
    {
        await using var db = App.OpenDatabase();
        var broken = _dataset with { Invoices = [.. _dataset.Invoices, _dataset.Invoices[0]] }; // the last one breaks

        var save = () => DatasetWriter.SaveAsync(db, broken, Token);

        await save.Should().ThrowAsync<Exception>();
        (await CountAsync()).Should().Be((0, 0, 0));
    }

    private async Task<(int Suppliers, int Orders, int Invoices)> CountAsync()
    {
        await using var db = App.OpenDatabase();
        return (await db.Suppliers.CountAsync(Token), await db.PurchaseOrders.CountAsync(Token), await db.Invoices.CountAsync(Token));
    }
}
