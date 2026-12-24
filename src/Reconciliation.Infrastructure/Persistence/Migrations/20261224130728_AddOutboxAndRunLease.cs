using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reconciliation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutboxAndRunLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedAttempts",
                table: "ReconciliationRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LeaseExpiresAt",
                table: "ReconciliationRuns",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseId",
                table: "ReconciliationRuns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Type = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishAfter = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                });

            // Runs accepted before there was an outbox. Without a message no worker would ever hear about them.
            migrationBuilder.Sql(
                """
                INSERT INTO OutboxMessages (Type, Payload, CreatedAt, PublishAfter)
                SELECT 'ReconciliationRequested', CONCAT('{"runId":"', LOWER(CONVERT(nvarchar(36), r.Id)), '"}'), r.RequestedAt, r.RequestedAt
                FROM ReconciliationRuns r
                WHERE r.Status = 'Pending'
                ORDER BY r.RequestedAt;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "FailedAttempts",
                table: "ReconciliationRuns");

            migrationBuilder.DropColumn(
                name: "LeaseExpiresAt",
                table: "ReconciliationRuns");

            migrationBuilder.DropColumn(
                name: "LeaseId",
                table: "ReconciliationRuns");
        }
    }
}
