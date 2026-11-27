using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class PayrollRunEmploymentTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "EmploymentType",
                table: "PayrollRuns",
                newName: "EmploymentTypes");

            migrationBuilder.RenameIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month_BranchId_EmploymentType",
                table: "PayrollRuns",
                newName: "IX_PayrollRuns_CompanyId_Year_Month_BranchId_EmploymentTypes");

            // A run of one type becomes that type's bit (PayrollRun.Bit: 1 << type), so a run can name several.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE PayrollRuns SET EmploymentTypes = POWER(2, EmploymentTypes) WHERE EmploymentTypes IS NOT NULL
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to one type per run: a run of several types can't be kept as one, so it falls back to all types.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE PayrollRuns SET EmploymentTypes = CASE EmploymentTypes
                    WHEN 2 THEN 1 WHEN 4 THEN 2 WHEN 8 THEN 3 WHEN 16 THEN 4 WHEN 32 THEN 5 WHEN 64 THEN 6 END
                WHERE EmploymentTypes IS NOT NULL
                """));

            migrationBuilder.RenameColumn(
                name: "EmploymentTypes",
                table: "PayrollRuns",
                newName: "EmploymentType");

            migrationBuilder.RenameIndex(
                name: "IX_PayrollRuns_CompanyId_Year_Month_BranchId_EmploymentTypes",
                table: "PayrollRuns",
                newName: "IX_PayrollRuns_CompanyId_Year_Month_BranchId_EmploymentType");
        }
    }
}
