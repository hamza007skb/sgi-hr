using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class BranchPayrollRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month",
                table: "PayrollRuns");

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "PayrollRuns",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_BranchId",
                table: "PayrollRuns",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month",
                table: "PayrollRuns",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true,
                filter: "[BranchId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month_BranchId",
                table: "PayrollRuns",
                columns: new[] { "CompanyId", "Year", "Month", "BranchId" },
                unique: true,
                filter: "[BranchId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_PayrollRuns_Branches_BranchId",
                table: "PayrollRuns",
                column: "BranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PayrollRuns_Branches_BranchId",
                table: "PayrollRuns");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_BranchId",
                table: "PayrollRuns");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month",
                table: "PayrollRuns");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month_BranchId",
                table: "PayrollRuns");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "PayrollRuns");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month",
                table: "PayrollRuns",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true);
        }
    }
}
