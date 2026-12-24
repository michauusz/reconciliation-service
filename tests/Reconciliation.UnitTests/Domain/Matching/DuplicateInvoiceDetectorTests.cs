using AwesomeAssertions;
using Reconciliation.Domain.Matching;

namespace Reconciliation.UnitTests.Domain.Matching;

public sealed class DuplicateInvoiceDetectorTests
{
    [Fact]
    public void Earliest_invoice_is_the_original_and_every_later_copy_is_a_duplicate()
    {
        var original = TestData.Invoice(number: "INV-9", issueDate: new DateOnly(2026, 3, 1));
        var copy = TestData.Invoice(number: "INV-9", issueDate: new DateOnly(2026, 3, 5));
        var secondCopy = TestData.Invoice(number: "INV-9", issueDate: new DateOnly(2026, 3, 9));

        DuplicateInvoiceDetector.FindDuplicateIds([copy.ToHeader(), secondCopy.ToHeader(), original.ToHeader()])
            .Should().BeEquivalentTo([copy.Id, secondCopy.Id]);
    }

    [Fact]
    public void Copies_with_the_same_issue_date_give_the_same_answer_in_any_input_order()
    {
        var first = TestData.Invoice(number: "INV-9");
        var second = TestData.Invoice(number: "INV-9");

        var duplicates = DuplicateInvoiceDetector.FindDuplicateIds([first.ToHeader(), second.ToHeader()]);

        duplicates.Should().ContainSingle();
        DuplicateInvoiceDetector.FindDuplicateIds([second.ToHeader(), first.ToHeader()]).Should().BeEquivalentTo(duplicates);
    }

    [Fact]
    public void Same_invoice_loaded_twice_is_not_its_own_duplicate()
    {
        var invoice = TestData.Invoice();

        DuplicateInvoiceDetector.FindDuplicateIds([invoice.ToHeader(), invoice.ToHeader()]).Should().BeEmpty();
    }

    [Fact]
    public void Number_comparison_ignores_case_and_surrounding_spaces()
    {
        var original = TestData.Invoice(number: "inv-9", issueDate: new DateOnly(2026, 3, 1));
        var copy = TestData.Invoice(number: " INV-9 ", issueDate: new DateOnly(2026, 3, 2));

        DuplicateInvoiceDetector.FindDuplicateIds([original.ToHeader(), copy.ToHeader()]).Should().BeEquivalentTo([copy.Id]);
    }

    [Fact]
    public void Same_number_from_different_suppliers_is_not_a_duplicate()
    {
        var fromA = TestData.Invoice(number: "INV-9", supplierId: TestData.SupplierA);
        var fromB = TestData.Invoice(number: "INV-9", supplierId: TestData.SupplierB);

        DuplicateInvoiceDetector.FindDuplicateIds([fromA.ToHeader(), fromB.ToHeader()]).Should().BeEmpty();
    }
}
