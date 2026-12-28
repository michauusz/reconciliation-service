using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reconciliation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddResultStatusIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_ReconciliationResults_RunId_Status_Id",
                table: "ReconciliationResults",
                columns: new[] { "RunId", "Status", "Id" })
                .Annotation("SqlServer:Include", new[] { "InvoiceId", "PurchaseOrderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ReconciliationResults_RunId_Status_Id",
                table: "ReconciliationResults");
        }
    }
}
