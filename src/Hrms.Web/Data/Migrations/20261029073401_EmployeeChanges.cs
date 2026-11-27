using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    OldGross = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    NewGross = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    EmployeeSalaryId = table.Column<int>(type: "int", nullable: true),
                    OldDesignationId = table.Column<int>(type: "int", nullable: true),
                    NewDesignationId = table.Column<int>(type: "int", nullable: true),
                    OldBranchId = table.Column<int>(type: "int", nullable: true),
                    NewBranchId = table.Column<int>(type: "int", nullable: true),
                    OldDepartmentId = table.Column<int>(type: "int", nullable: true),
                    NewDepartmentId = table.Column<int>(type: "int", nullable: true),
                    AppliedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    EmployeeEventId = table.Column<int>(type: "int", nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Branches_NewBranchId",
                        column: x => x.NewBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Branches_OldBranchId",
                        column: x => x.OldBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Departments_NewDepartmentId",
                        column: x => x.NewDepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Departments_OldDepartmentId",
                        column: x => x.OldDepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Designations_NewDesignationId",
                        column: x => x.NewDesignationId,
                        principalTable: "Designations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Designations_OldDesignationId",
                        column: x => x.OldDesignationId,
                        principalTable: "Designations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_EmployeeEvents_EmployeeEventId",
                        column: x => x.EmployeeEventId,
                        principalTable: "EmployeeEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_EmployeeSalaries_EmployeeSalaryId",
                        column: x => x.EmployeeSalaryId,
                        principalTable: "EmployeeSalaries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmployeeChanges_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_CompanyId",
                table: "EmployeeChanges",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_EmployeeEventId",
                table: "EmployeeChanges",
                column: "EmployeeEventId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_EmployeeId_EffectiveDate",
                table: "EmployeeChanges",
                columns: new[] { "EmployeeId", "EffectiveDate" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_EmployeeSalaryId",
                table: "EmployeeChanges",
                column: "EmployeeSalaryId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_NewBranchId",
                table: "EmployeeChanges",
                column: "NewBranchId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_NewDepartmentId",
                table: "EmployeeChanges",
                column: "NewDepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_NewDesignationId",
                table: "EmployeeChanges",
                column: "NewDesignationId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_OldBranchId",
                table: "EmployeeChanges",
                column: "OldBranchId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_OldDepartmentId",
                table: "EmployeeChanges",
                column: "OldDepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeChanges_OldDesignationId",
                table: "EmployeeChanges",
                column: "OldDesignationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeChanges");
        }
    }
}
