using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;

namespace Reconciliation.Infrastructure.Persistence.Configurations;

internal sealed class ReconciliationResultConfiguration : IEntityTypeConfiguration<ReconciliationResult>
{
    public void Configure(EntityTypeBuilder<ReconciliationResult> builder)
    {
        builder.ToTable("ReconciliationResults", table => table.HasCheckConstraint(
            "CK_ReconciliationResults_HasDocument", "[InvoiceId] IS NOT NULL OR [PurchaseOrderId] IS NOT NULL"));

        // Results are always read per run, so the rows of one run are stored together.
        builder.HasKey(r => r.Id).IsClustered(false);
        builder.HasIndex(r => new { r.RunId, r.Id }).IsUnique().IsClustered();

        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(Columns.StatusLength);
        builder.Property(r => r.Difference).HasPrecision(18, 2);
        builder.Property(r => r.Reason).HasMaxLength(500);

        // One result per invoice, and one per order without an invoice, in each run. If a batch is ever
        // processed twice, the database refuses the second copy instead of counting it.
        builder.HasIndex(r => new { r.RunId, r.InvoiceId })
            .IsUnique()
            .HasFilter("[InvoiceId] IS NOT NULL");
        builder.HasIndex(r => new { r.RunId, r.PurchaseOrderId })
            .IsUnique()
            .HasFilter("[InvoiceId] IS NULL")
            .HasDatabaseName("IX_ReconciliationResults_RunId_PurchaseOrderId_WithoutInvoice");

        // For the results of one status, and small enough to spare the report about suppliers the wide rows of the table.
        // docs/performance.md shows what it brings and what it costs.
        builder.HasIndex(r => new { r.RunId, r.Status, r.Id }).IncludeProperties(r => new { r.InvoiceId, r.PurchaseOrderId });

        builder.HasOne<ReconciliationRun>().WithMany().HasForeignKey(r => r.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Invoice>().WithMany().HasForeignKey(r => r.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseOrder>().WithMany().HasForeignKey(r => r.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
    }
}
