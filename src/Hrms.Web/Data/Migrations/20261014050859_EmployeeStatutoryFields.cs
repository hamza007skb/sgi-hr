using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeStatutoryFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AppliesTo",
                table: "PayComponents",
                type: "int",
                nullable: false,
                defaultValue: 1); // ComponentAppliesTo.Everyone

            migrationBuilder.AddColumn<bool>(
                name: "AllowEobi",
                table: "Employees",
                type: "bit",
                nullable: false,
                defaultValue: true); // existing staff keep the EOBI lines they had

            migrationBuilder.AddColumn<bool>(
                name: "AllowProvidentFund",
                table: "Employees",
                type: "bit",
                nullable: false,
                defaultValue: true); // and their provident fund

            migrationBuilder.AddColumn<string>(
                name: "EobiNo",
                table: "Employees",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NationalIdExpiryDate",
                table: "Employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NationalIdIssueDate",
                table: "Employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Qualification",
                table: "Employees",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            // Statutory lines that already exist become members-only; everyone is a member to begin with.
            migrationBuilder.Sql(MigrationSql.Deferred("UPDATE PayComponents SET AppliesTo = 2 WHERE Code IN ('EOBI', 'EOBI_EMPLOYER')"));
            migrationBuilder.Sql(MigrationSql.Deferred("UPDATE PayComponents SET AppliesTo = 3 WHERE Code IN ('PF', 'PF_EMPLOYER')"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AppliesTo",
                table: "PayComponents");

            migrationBuilder.DropColumn(
                name: "AllowEobi",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "AllowProvidentFund",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "EobiNo",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "NationalIdExpiryDate",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "NationalIdIssueDate",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Qualification",
                table: "Employees");
        }
    }
}
