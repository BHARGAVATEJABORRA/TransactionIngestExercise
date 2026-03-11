using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransactionIngest.Migrations
{
    public partial class AddConstraintsAndAuditFk : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "LocationCode",
                table: "TransactionRecords",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "ProductName",
                table: "TransactionRecords",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 256);

            migrationBuilder.AlterColumn<string>(
                name: "TransactionId",
                table: "TransactionRecords",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AlterColumn<string>(
                name: "TransactionId",
                table: "TransactionAudits",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_TransactionRecords_TransactionId",
                table: "TransactionRecords",
                column: "TransactionId");

            migrationBuilder.AddForeignKey(
                name: "FK_TransactionAudits_TransactionRecords_TransactionId",
                table: "TransactionAudits",
                column: "TransactionId",
                principalTable: "TransactionRecords",
                principalColumn: "TransactionId",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TransactionAudits_TransactionRecords_TransactionId",
                table: "TransactionAudits");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_TransactionRecords_TransactionId",
                table: "TransactionRecords");

            migrationBuilder.AlterColumn<string>(
                name: "TransactionId",
                table: "TransactionAudits",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "TransactionId",
                table: "TransactionRecords",
                type: "TEXT",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "ProductName",
                table: "TransactionRecords",
                type: "TEXT",
                maxLength: 256,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "LocationCode",
                table: "TransactionRecords",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 20);
        }
    }
}
