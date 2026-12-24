using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Reconciliation.Infrastructure.Persistence;

namespace Reconciliation.UnitTests.Infrastructure;

public sealed class MigrationTests
{
    [Fact]
    public void Every_model_change_has_a_migration()
    {
        // Compares the model with the last migration in memory; no database is contacted.
        var options = new DbContextOptionsBuilder<ReconciliationDbContext>().UseSqlServer("Server=unused").Options;
        using var db = new ReconciliationDbContext(options);

        db.Database.HasPendingModelChanges().Should().BeFalse("otherwise run: dotnet ef migrations add <Name>");
    }
}
