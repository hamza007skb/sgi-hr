using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class MedicalExpenseLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "LimitIsGrossSalary",
                table: "ExpenseHeads",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LimitPeriod",
                table: "ExpenseHeads",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "StrictLimit",
                table: "ExpenseHeads",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Medical: one month's gross salary a financial year, never more. Companies that already
            // have their expense heads get it (one with none yet gets the full starter set, Medical
            // included, when it is set up). A "Medical" head of their own is switched to the rule only
            // while nothing uses it yet.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE h SET LimitPeriod = 2, LimitIsGrossSalary = 1, StrictLimit = 1
                FROM ExpenseHeads h
                WHERE h.Name = N'Medical' AND h.Unit = 1
                  AND NOT EXISTS (SELECT 1 FROM EmployeeExpenseLimits l WHERE l.ExpenseHeadId = h.Id)
                  AND NOT EXISTS (SELECT 1 FROM Expenses x WHERE x.ExpenseHeadId = h.Id)
                """));
            migrationBuilder.Sql(MigrationSql.Deferred("""
                INSERT INTO ExpenseHeads (CompanyId, Name, Unit, LimitPeriod, LimitIsGrossSalary, StrictLimit, DisplayOrder, IsActive, CreatedAtUtc)
                SELECT c.Id, N'Medical', 1, 2, 1, 1, (SELECT MAX(h.DisplayOrder) FROM ExpenseHeads h WHERE h.CompanyId = c.Id) + 10, 1, SYSUTCDATETIME()
                FROM Companies c
                WHERE EXISTS (SELECT 1 FROM ExpenseHeads h WHERE h.CompanyId = c.Id)
                  AND NOT EXISTS (SELECT 1 FROM ExpenseHeads h WHERE h.CompanyId = c.Id AND h.Name = N'Medical')
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LimitIsGrossSalary",
                table: "ExpenseHeads");

            migrationBuilder.DropColumn(
                name: "LimitPeriod",
                table: "ExpenseHeads");

            migrationBuilder.DropColumn(
                name: "StrictLimit",
                table: "ExpenseHeads");
        }
    }
}
