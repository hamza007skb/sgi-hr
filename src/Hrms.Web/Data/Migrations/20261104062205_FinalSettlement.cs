using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class FinalSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FinalSettlementId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FinalSettlements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    EmployeeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    EmployeeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FatherName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Designation = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Department = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Branch = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    DateOfJoining = table.Column<DateOnly>(type: "date", nullable: false),
                    LeftOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ResignationDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SeparationType = table.Column<int>(type: "int", nullable: true),
                    SeparationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PaymentMode = table.Column<int>(type: "int", nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    BankAccountTitle = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    BankAccountNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Iban = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CalculatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CalculatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApprovedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    MonthlyGross = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Basic = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SalaryPaidInPayroll = table.Column<bool>(type: "bit", nullable: false),
                    SalaryDaysInPeriod = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SalaryEmployedDays = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AttendanceUnpaidDays = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidDays = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UnpaidDaysChanged = table.Column<bool>(type: "bit", nullable: false),
                    PayableDays = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SalaryIncomeTax = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SalaryMessage = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    NoticeDays = table.Column<int>(type: "int", nullable: true),
                    NoticeServedDays = table.Column<int>(type: "int", nullable: true),
                    NoticeShortDays = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NoticeShortChanged = table.Column<bool>(type: "bit", nullable: false),
                    NoticePerDay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    NoticeDeduction = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ServiceYears = table.Column<int>(type: "int", nullable: false),
                    ServiceMonths = table.Column<int>(type: "int", nullable: false),
                    ServiceDays = table.Column<int>(type: "int", nullable: false),
                    GratuityEligible = table.Column<bool>(type: "bit", nullable: false),
                    GratuityYears = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    GratuityYearsChanged = table.Column<bool>(type: "bit", nullable: false),
                    Gratuity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PfBalance = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PfLoanRecovered = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PfEmployeeShare = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PfEmployerShare = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PfPayout = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ProvidentFundEntryId = table.Column<int>(type: "int", nullable: true),
                    TotalEarnings = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalDeductions = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NetPayable = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalSettlements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinalSettlements_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalSettlements_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalSettlements_ProvidentFundEntries_ProvidentFundEntryId",
                        column: x => x.ProvidentFundEntryId,
                        principalTable: "ProvidentFundEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "FinalSettlementItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FinalSettlementId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    LoanRepaymentId = table.Column<int>(type: "int", nullable: true),
                    ExpenseHeadId = table.Column<int>(type: "int", nullable: true),
                    EmployeeAssetId = table.Column<int>(type: "int", nullable: true),
                    Returned = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompanyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalSettlementItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinalSettlementItems_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinalSettlementItems_EmployeeAssets_EmployeeAssetId",
                        column: x => x.EmployeeAssetId,
                        principalTable: "EmployeeAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinalSettlementItems_FinalSettlements_FinalSettlementId",
                        column: x => x.FinalSettlementId,
                        principalTable: "FinalSettlements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinalSettlementItems_LoanRepayments_LoanRepaymentId",
                        column: x => x.LoanRepaymentId,
                        principalTable: "LoanRepayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinalSettlementItems_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_FinalSettlementId",
                table: "Expenses",
                column: "FinalSettlementId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlementItems_CompanyId",
                table: "FinalSettlementItems",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlementItems_EmployeeAssetId",
                table: "FinalSettlementItems",
                column: "EmployeeAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlementItems_FinalSettlementId",
                table: "FinalSettlementItems",
                column: "FinalSettlementId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlementItems_LoanId",
                table: "FinalSettlementItems",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlementItems_LoanRepaymentId",
                table: "FinalSettlementItems",
                column: "LoanRepaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlements_CompanyId_LeftOn",
                table: "FinalSettlements",
                columns: new[] { "CompanyId", "LeftOn" });

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlements_EmployeeId",
                table: "FinalSettlements",
                column: "EmployeeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinalSettlements_ProvidentFundEntryId",
                table: "FinalSettlements",
                column: "ProvidentFundEntryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_FinalSettlements_FinalSettlementId",
                table: "Expenses",
                column: "FinalSettlementId",
                principalTable: "FinalSettlements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_FinalSettlements_FinalSettlementId",
                table: "Expenses");

            migrationBuilder.DropTable(
                name: "FinalSettlementItems");

            migrationBuilder.DropTable(
                name: "FinalSettlements");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_FinalSettlementId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "FinalSettlementId",
                table: "Expenses");
        }
    }
}
