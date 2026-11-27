using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LoanTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Type",
                table: "Loans",
                newName: "LoanTypeId");

            migrationBuilder.CreateTable(
                name: "LoanTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PayslipText = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    MaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MaxInstallments = table.Column<int>(type: "int", nullable: true),
                    MinServiceMonths = table.Column<int>(type: "int", nullable: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LoanTypes_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // The two fixed types become every company's first loan types, and each loan's old enum
            // value (1 = Loan, 2 = Salary advance) is pointed at its own company's matching row.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                INSERT INTO LoanTypes (CompanyId, Name, PayslipText, DisplayOrder, IsActive, CreatedAtUtc)
                SELECT c.Id, v.Name, v.PayslipText, v.DisplayOrder, 1, SYSUTCDATETIME()
                FROM Companies c CROSS JOIN (VALUES (N'Loan', N'Loan instalment', 10), (N'Salary advance', N'Salary advance recovery', 20)) v(Name, PayslipText, DisplayOrder);

                UPDATE l SET LoanTypeId = t.Id
                FROM Loans l JOIN LoanTypes t ON t.CompanyId = l.CompanyId
                    AND t.Name = CASE l.LoanTypeId WHEN 2 THEN N'Salary advance' ELSE N'Loan' END;
                """));

            migrationBuilder.CreateIndex(
                name: "IX_Loans_LoanTypeId",
                table: "Loans",
                column: "LoanTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTypes_CompanyId_Name",
                table: "LoanTypes",
                columns: new[] { "CompanyId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_LoanTypes_LoanTypeId",
                table: "Loans",
                column: "LoanTypeId",
                principalTable: "LoanTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Loans_LoanTypes_LoanTypeId",
                table: "Loans");

            migrationBuilder.DropTable(
                name: "LoanTypes");

            migrationBuilder.DropIndex(
                name: "IX_Loans_LoanTypeId",
                table: "Loans");

            migrationBuilder.RenameColumn(
                name: "LoanTypeId",
                table: "Loans",
                newName: "Type");
        }
    }
}
