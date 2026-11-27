using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CompanyEmailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CompanyId",
                table: "EmailSettings",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailSettings_CompanyId",
                table: "EmailSettings",
                column: "CompanyId",
                unique: true,
                filter: "[CompanyId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_EmailSettings_Companies_CompanyId",
                table: "EmailSettings",
                column: "CompanyId",
                principalTable: "Companies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Until now one mail server sent every company's email. Each existing company starts with its
            // own copy (same server, password and address; sender name as it appeared: "Company via HRMS"),
            // so nothing stops sending; each can then be changed on its own. The original row stays as the
            // platform's own, for platform staff emails. Without a saved row nothing was being sent.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                INSERT INTO EmailSettings (CompanyId, Mode, Host, Port, Security, Username, ProtectedPassword, FromAddress, FromName, UpdatedBy, CreatedAtUtc)
                SELECT c.Id, s.Mode, s.Host, s.Port, s.Security, s.Username, s.ProtectedPassword, s.FromAddress,
                       LEFT(c.Name + N' via ' + s.FromName, 100), N'the upgrade (copied from the shared mail server)', SYSUTCDATETIME()
                FROM Companies c
                CROSS JOIN (SELECT TOP 1 * FROM EmailSettings WHERE CompanyId IS NULL ORDER BY Id) s
                WHERE NOT EXISTS (SELECT 1 FROM EmailSettings x WHERE x.CompanyId = c.Id);
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmailSettings_Companies_CompanyId",
                table: "EmailSettings");

            migrationBuilder.DropIndex(
                name: "IX_EmailSettings_CompanyId",
                table: "EmailSettings");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "EmailSettings");
        }
    }
}
