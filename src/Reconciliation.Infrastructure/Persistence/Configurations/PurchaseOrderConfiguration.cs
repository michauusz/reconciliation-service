using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.Infrastructure.Persistence.Configurations;

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PurchaseOrders");

        // A run reads documents by period, so the table is stored by date. Storing it by id would not help
        // anyone: SQL Server sorts GUIDs differently from .NET, so even time-ordered (v7) ids land at random.
        builder.HasKey(o => o.Id).IsClustered(false);
        builder.HasIndex(o => new { o.OrderDate, o.Id }).IsUnique().IsClustered();

        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Number).HasMaxLength(PurchaseOrder.MaxNumberLength).UseCollation(Columns.ExactMatchCollation);
        builder.Property(o => o.Currency).HasMaxLength(Columns.CurrencyLength).IsFixedLength();

        // One currency column per document, amounts as plain decimals. Money is put together in the domain.
        builder.Ignore(o => o.TotalAmount);
        builder.Property<decimal>("_totalAmount").HasColumnName("TotalAmount").HasPrecision(18, 2);

        builder.HasIndex(o => o.Number).IsUnique();
        builder.HasOne<Supplier>().WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.OwnsMany(o => o.Lines, lines => DocumentLineMapping.Configure(lines, "PurchaseOrderLines", "PurchaseOrderId"));
    }
}
