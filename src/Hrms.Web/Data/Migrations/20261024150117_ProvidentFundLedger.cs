using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProvidentFundLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FromProvidentFund",
                table: "LoanTypes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DisbursedOn",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProvidentFundEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Salary = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    EmployeeShare = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    EmployerShare = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Profit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Withdrawal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Loan = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    LoanRepayment = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Markup = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProvidentFundEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProvidentFundEntries_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProvidentFundEntries_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProvidentFundSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeComponentId = table.Column<int>(type: "int", nullable: true),
                    EmployerComponentId = table.Column<int>(type: "int", nullable: true),
                    PayrollFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    Signatures = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProvidentFundSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProvidentFundSettings_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProvidentFundSettings_PayComponents_EmployeeComponentId",
                        column: x => x.EmployeeComponentId,
                        principalTable: "PayComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProvidentFundSettings_PayComponents_EmployerComponentId",
                        column: x => x.EmployerComponentId,
                        principalTable: "PayComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProvidentFundEntries_CompanyId",
                table: "ProvidentFundEntries",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_ProvidentFundEntries_EmployeeId_Date",
                table: "ProvidentFundEntries",
                columns: new[] { "EmployeeId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ProvidentFundSettings_CompanyId",
                table: "ProvidentFundSettings",
                column: "CompanyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProvidentFundSettings_EmployeeComponentId",
                table: "ProvidentFundSettings",
                column: "EmployeeComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProvidentFundSettings_EmployerComponentId",
                table: "ProvidentFundSettings",
                column: "EmployerComponentId");

            // Loan types already set up for the provident fund ("Provident Fund Loan", "PF loan") lend from it.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE LoanTypes SET FromProvidentFund = 1
                WHERE Name LIKE N'%provident%' OR Name LIKE N'%P.Fund%' OR Name LIKE N'PF %' OR Name LIKE N'% PF %'
                """));
            // Payroll officers keep the fund: roles that began as the payroll officer template, and the template.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE AccessRoles SET Permissions = LTRIM(Permissions + ' providentfund.view providentfund.manage')
                WHERE SystemKey = 'PayrollOfficer' AND Permissions <> '*' AND Permissions NOT LIKE '%providentfund.%'
                """));
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE RoleTemplates SET Permissions = LTRIM(Permissions + ' providentfund.view providentfund.manage')
                WHERE [Key] = 'PayrollOfficer' AND Permissions <> '*' AND Permissions NOT LIKE '%providentfund.%'
                """));
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE RoleTemplates SET Description = 'Runs payroll: salaries, payroll runs, loans, expenses, provident fund and pay setup.'
                WHERE [Key] = 'PayrollOfficer' AND Description = 'Runs payroll: salaries, payroll runs, loans, expenses and pay setup.'
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProvidentFundEntries");

            migrationBuilder.DropTable(
                name: "ProvidentFundSettings");

            migrationBuilder.DropColumn(
                name: "FromProvidentFund",
                table: "LoanTypes");

            migrationBuilder.DropColumn(
                name: "DisbursedOn",
                table: "Loans");
        }
    }
}
