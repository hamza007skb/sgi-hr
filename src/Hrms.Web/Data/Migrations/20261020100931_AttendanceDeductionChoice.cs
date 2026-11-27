using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AttendanceDeductionChoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DeductedDays",
                table: "Payslips",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "DeductAttendance",
                table: "PayrollRuns",
                type: "bit",
                nullable: false,
                defaultValue: true); // runs so far deducted for attendance

            // Payslips so far were cut for exactly what attendance said.
            migrationBuilder.Sql(MigrationSql.Deferred("UPDATE Payslips SET DeductedDays = AbsentDays + UnpaidLeaveDays + LatePenaltyDays"));

            migrationBuilder.CreateTable(
                name: "PayrollAttendanceDeductions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PayrollRunId = table.Column<int>(type: "int", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Days = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollAttendanceDeductions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PayrollAttendanceDeductions_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayrollAttendanceDeductions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayrollAttendanceDeductions_PayrollRuns_PayrollRunId",
                        column: x => x.PayrollRunId,
                        principalTable: "PayrollRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollAttendanceDeductions_CompanyId",
                table: "PayrollAttendanceDeductions",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollAttendanceDeductions_EmployeeId",
                table: "PayrollAttendanceDeductions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollAttendanceDeductions_PayrollRunId_EmployeeId",
                table: "PayrollAttendanceDeductions",
                columns: new[] { "PayrollRunId", "EmployeeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollAttendanceDeductions");

            migrationBuilder.DropColumn(
                name: "DeductedDays",
                table: "Payslips");

            migrationBuilder.DropColumn(
                name: "DeductAttendance",
                table: "PayrollRuns");
        }
    }
}
