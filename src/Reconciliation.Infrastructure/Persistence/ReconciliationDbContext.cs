using Microsoft.EntityFrameworkCore;
using Reconciliation.Domain.Invoices;
using Reconciliation.Domain.PurchaseOrders;
using Reconciliation.Domain.Runs;
using Reconciliation.Domain.Suppliers;
using Reconciliation.Infrastructure.Messaging;

namespace Reconciliation.Infrastructure.Persistence;

public sealed class ReconciliationDbContext(DbContextOptions<ReconciliationDbContext> options) : DbContext(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();

    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<ReconciliationRun> Runs => Set<ReconciliationRun>();

    public DbSet<ReconciliationResult> Results => Set<ReconciliationResult>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReconciliationDbContext).Assembly);
}
