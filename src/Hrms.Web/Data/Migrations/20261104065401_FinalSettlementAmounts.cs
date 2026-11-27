using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class FinalSettlementAmounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "GratuityCalculated",
                table: "FinalSettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "GratuityChanged",
                table: "FinalSettlements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "NoticeDeductionCalculated",
                table: "FinalSettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "NoticeDeductionChanged",
                table: "FinalSettlements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "PfPayoutCalculated",
                table: "FinalSettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "PfPayoutChanged",
                table: "FinalSettlements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AmountChanged",
                table: "FinalSettlementItems",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "CalculatedAmount",
                table: "FinalSettlementItems",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "SourceKey",
                table: "FinalSettlementItems",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            // Settlements made before amounts could be changed: what they show is what was worked out.
            // In EXEC, since the idempotent script compiles a batch before these columns exist.
            migrationBuilder.Sql("EXEC('UPDATE FinalSettlementItems SET CalculatedAmount = Amount')");
            migrationBuilder.Sql("EXEC('UPDATE FinalSettlements SET GratuityCalculated = Gratuity, NoticeDeductionCalculated = NoticeDeduction, PfPayoutCalculated = PfPayout')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GratuityCalculated",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "GratuityChanged",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "NoticeDeductionCalculated",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "NoticeDeductionChanged",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "PfPayoutCalculated",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "PfPayoutChanged",
                table: "FinalSettlements");

            migrationBuilder.DropColumn(
                name: "AmountChanged",
                table: "FinalSettlementItems");

            migrationBuilder.DropColumn(
                name: "CalculatedAmount",
                table: "FinalSettlementItems");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "FinalSettlementItems");
        }
    }
}
