using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LoanRepaymentReceipt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReceiptNumber",
                table: "LoanRepayments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReceiptNumber",
                table: "LoanRepayments");
        }
    }
}
