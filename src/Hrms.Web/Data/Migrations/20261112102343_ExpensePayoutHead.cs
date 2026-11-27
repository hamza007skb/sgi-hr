using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExpensePayoutHead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExpenseHeadId",
                table: "ExpensePayouts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayouts_ExpenseHeadId",
                table: "ExpensePayouts",
                column: "ExpenseHeadId");

            migrationBuilder.AddForeignKey(
                name: "FK_ExpensePayouts_ExpenseHeads_ExpenseHeadId",
                table: "ExpensePayouts",
                column: "ExpenseHeadId",
                principalTable: "ExpenseHeads",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExpensePayouts_ExpenseHeads_ExpenseHeadId",
                table: "ExpensePayouts");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePayouts_ExpenseHeadId",
                table: "ExpensePayouts");

            migrationBuilder.DropColumn(
                name: "ExpenseHeadId",
                table: "ExpensePayouts");
        }
    }
}
