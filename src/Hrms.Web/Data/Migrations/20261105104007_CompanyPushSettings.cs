using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CompanyPushSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CompanyId",
                table: "PushSettings",
                type: "int",
                nullable: true);

            // Until now one Firebase key sent every company's notifications. Each existing company starts
            // with its own copy (same key, same on/off), so nothing stops; each can then be changed on its
            // own. The shared row then goes: push has no platform-wide use.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                INSERT INTO PushSettings (CompanyId, Enabled, ProjectId, ClientEmail, ProtectedSecret, UpdatedBy, CreatedAtUtc)
                SELECT c.Id, s.Enabled, s.ProjectId, s.ClientEmail, s.ProtectedSecret, N'the upgrade (copied from the shared Firebase key)', SYSUTCDATETIME()
                FROM Companies c
                CROSS JOIN (SELECT TOP 1 * FROM PushSettings WHERE CompanyId IS NULL ORDER BY Id) s
                WHERE NOT EXISTS (SELECT 1 FROM PushSettings x WHERE x.CompanyId = c.Id);
                DELETE FROM PushSettings WHERE CompanyId IS NULL;
                """));

            migrationBuilder.AlterColumn<int>(
                name: "CompanyId",
                table: "PushSettings",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PushSettings_CompanyId",
                table: "PushSettings",
                column: "CompanyId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PushSettings_Companies_CompanyId",
                table: "PushSettings",
                column: "CompanyId",
                principalTable: "Companies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PushSettings_Companies_CompanyId",
                table: "PushSettings");

            migrationBuilder.DropIndex(
                name: "IX_PushSettings_CompanyId",
                table: "PushSettings");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "PushSettings");
        }
    }
}
