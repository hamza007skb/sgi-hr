using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SalaryPayScales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AnnualIncrement",
                table: "Grades",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Basis",
                table: "EmployeeSalaries",
                type: "int",
                nullable: false,
                defaultValue: 1); // existing salaries are individual (SalarySystem.Individual)

            migrationBuilder.AddColumn<int>(
                name: "GradeId",
                table: "EmployeeSalaries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Stage",
                table: "EmployeeSalaries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SalarySystem",
                table: "Companies",
                type: "int",
                nullable: false,
                defaultValue: 1); // existing companies keep individual salaries

            migrationBuilder.CreateTable(
                name: "GradeAllowances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GradeId = table.Column<int>(type: "int", nullable: false),
                    PayComponentId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradeAllowances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GradeAllowances_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GradeAllowances_Grades_GradeId",
                        column: x => x.GradeId,
                        principalTable: "Grades",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GradeAllowances_PayComponents_PayComponentId",
                        column: x => x.PayComponentId,
                        principalTable: "PayComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeSalaries_GradeId",
                table: "EmployeeSalaries",
                column: "GradeId");

            migrationBuilder.CreateIndex(
                name: "IX_GradeAllowances_CompanyId",
                table: "GradeAllowances",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_GradeAllowances_GradeId_PayComponentId",
                table: "GradeAllowances",
                columns: new[] { "GradeId", "PayComponentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GradeAllowances_PayComponentId",
                table: "GradeAllowances",
                column: "PayComponentId");

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeSalaries_Grades_GradeId",
                table: "EmployeeSalaries",
                column: "GradeId",
                principalTable: "Grades",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeSalaries_Grades_GradeId",
                table: "EmployeeSalaries");

            migrationBuilder.DropTable(
                name: "GradeAllowances");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeSalaries_GradeId",
                table: "EmployeeSalaries");

            migrationBuilder.DropColumn(
                name: "AnnualIncrement",
                table: "Grades");

            migrationBuilder.DropColumn(
                name: "Basis",
                table: "EmployeeSalaries");

            migrationBuilder.DropColumn(
                name: "GradeId",
                table: "EmployeeSalaries");

            migrationBuilder.DropColumn(
                name: "Stage",
                table: "EmployeeSalaries");

            migrationBuilder.DropColumn(
                name: "SalarySystem",
                table: "Companies");
        }
    }
}
