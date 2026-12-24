namespace Reconciliation.Domain.Invoices;

/// <summary>The few fields that decide whether an invoice is a duplicate, without amounts and lines.</summary>
public sealed record InvoiceHeader(Guid Id, Guid SupplierId, string Number, DateOnly IssueDate);
