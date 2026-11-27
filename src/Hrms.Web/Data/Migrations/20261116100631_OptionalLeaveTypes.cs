using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class OptionalLeaveTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOptional",
                table: "LeaveTypes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // The dashboard's leave balance covers casual and sick leave; the rest are optional.
            migrationBuilder.Sql(MigrationSql.Deferred("""
                UPDATE LeaveTypes SET IsOptional = 1 WHERE Code NOT IN ('CL', 'SL')
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsOptional",
                table: "LeaveTypes");
        }
    }
}
