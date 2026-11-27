using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DevicePull : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeviceUserName",
                table: "UnmatchedPunches",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CommKey",
                table: "BiometricDevices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Connection",
                table: "BiometricDevices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "IpAddress",
                table: "BiometricDevices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "BiometricDevices",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastErrorUtc",
                table: "BiometricDevices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastPulledPunchUtc",
                table: "BiometricDevices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Port",
                table: "BiometricDevices",
                type: "int",
                nullable: false,
                defaultValue: 4370);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PullFrom",
                table: "BiometricDevices",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeviceUserName",
                table: "UnmatchedPunches");

            migrationBuilder.DropColumn(
                name: "CommKey",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "Connection",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "IpAddress",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "LastErrorUtc",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "LastPulledPunchUtc",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "Port",
                table: "BiometricDevices");

            migrationBuilder.DropColumn(
                name: "PullFrom",
                table: "BiometricDevices");
        }
    }
}
