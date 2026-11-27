using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LoanFromProvidentFundHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProvidentFundEntryId",
                table: "Loans",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loans_ProvidentFundEntryId",
                table: "Loans",
                column: "ProvidentFundEntryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_ProvidentFundEntries_ProvidentFundEntryId",
                table: "Loans",
                column: "ProvidentFundEntryId",
                principalTable: "ProvidentFundEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Loans_ProvidentFundEntries_ProvidentFundEntryId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Loans_ProvidentFundEntryId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ProvidentFundEntryId",
                table: "Loans");
        }
    }
}
