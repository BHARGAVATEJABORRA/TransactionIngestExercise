using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransactionIngest.Migrations;

public partial class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IngestionRuns",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                CompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                SnapshotCount = table.Column<int>(type: "INTEGER", nullable: false),
                InsertedCount = table.Column<int>(type: "INTEGER", nullable: false),
                UpdatedCount = table.Column<int>(type: "INTEGER", nullable: false),
                RevokedCount = table.Column<int>(type: "INTEGER", nullable: false),
                FinalizedCount = table.Column<int>(type: "INTEGER", nullable: false),
                UnchangedCount = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IngestionRuns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TransactionRecords",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                TransactionId = table.Column<string>(type: "TEXT", nullable: false),
                CardLast4 = table.Column<string>(type: "TEXT", maxLength: 4, nullable: true),
                CardHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                LocationCode = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ProductName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                TransactionTimeUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                RevokedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                FinalizedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionRecords", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TransactionAudits",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                TransactionId = table.Column<string>(type: "TEXT", nullable: false),
                ChangeType = table.Column<string>(type: "TEXT", nullable: false),
                FieldName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                OldValue = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                NewValue = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                DetectedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                RunId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TransactionAudits", x => x.Id);
                table.ForeignKey(
                    name: "FK_TransactionAudits_IngestionRuns_RunId",
                    column: x => x.RunId,
                    principalTable: "IngestionRuns",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TransactionAudits_RunId",
            table: "TransactionAudits",
            column: "RunId");

        migrationBuilder.CreateIndex(
            name: "IX_TransactionAudits_TransactionId",
            table: "TransactionAudits",
            column: "TransactionId");

        migrationBuilder.CreateIndex(
            name: "IX_TransactionRecords_TransactionId",
            table: "TransactionRecords",
            column: "TransactionId",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TransactionAudits");

        migrationBuilder.DropTable(
            name: "TransactionRecords");

        migrationBuilder.DropTable(
            name: "IngestionRuns");
    }
}
