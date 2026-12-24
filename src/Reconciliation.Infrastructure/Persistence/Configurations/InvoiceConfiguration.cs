using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.Infrastructure.Persistence.Configurations;

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices");

        // Stored by date, not by GUID. See PurchaseOrderConfiguration.
        builder.HasKey(i => i.Id).IsClustered(false);
        builder.HasIndex(i => new { i.IssueDate, i.Id }).IsUnique().IsClustered();

        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Number).HasMaxLength(Invoice.MaxNumberLength);
        builder.Property(i => i.Currency).HasMaxLength(Columns.CurrencyLength).IsFixedLength();

        builder.Ignore(i => i.NetAmount);
        builder.Ignore(i => i.VatAmount);
        builder.Ignore(i => i.GrossAmount);
        builder.Property<decimal>("_netAmount").HasColumnName("NetAmount").HasPrecision(18, 2);
        builder.Property<decimal>("_vatAmount").HasColumnName("VatAmount").HasPrecision(18, 2);

        // Not a foreign key on purpose: an invoice may name an order that does not exist.
        // Finding such invoices is what this system is for.
        builder.Property(i => i.PurchaseOrderNumber)
            .HasMaxLength(PurchaseOrder.MaxNumberLength)
            .UseCollation(Columns.ExactMatchCollation);
        builder.HasIndex(i => i.PurchaseOrderNumber);

        // Not unique on purpose: duplicates must be stored to be reported.
        builder.HasIndex(i => new { i.SupplierId, i.Number });

        builder.HasOne<Supplier>().WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.OwnsMany(i => i.Lines, lines => DocumentLineMapping.Configure(lines, "InvoiceLines", "InvoiceId"));
    }
}
