using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;

namespace Reconciliation.Infrastructure.Persistence.Configurations;

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.ToTable("ReconciliationRuns");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        // Read-only in the domain, so EF Core has to be told that these are columns.
        builder.Property(r => r.RequestedAt);
        builder.Property(r => r.PeriodFrom);
        builder.Property(r => r.PeriodTo);
        builder.Ignore(r => r.TotalResults);

        // Text instead of a number: readable in SQL, and safe if the enum is ever reordered.
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(Columns.StatusLength);

        // No length limit: saving a long error message must never be the reason a failure goes unrecorded.
        builder.Property(r => r.FailureReason);

        // Changes on every save. If two workers hold the same run, the second save fails with a
        // DbUpdateConcurrencyException instead of overwriting the status written by the first.
        builder.Property<byte[]>("RowVersion").IsRowVersion();

        builder.HasOne<Supplier>().WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
    }
}
