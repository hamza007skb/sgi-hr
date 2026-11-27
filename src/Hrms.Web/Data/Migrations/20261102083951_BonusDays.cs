using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class BonusDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Days",
                table: "BonusLines",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "DaysChanged",
                table: "BonusLines",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Bonuses already worked out: their days employed, or the whole year for anyone employed all of it.
            // In EXEC so a deploy script compiles it only when it runs, after the column above exists.
            migrationBuilder.Sql("""
                EXEC('UPDATE l SET Days = COALESCE(l.DaysEmployed,
                    CASE WHEN (r.Year % 4 = 0 AND r.Year % 100 <> 0) OR r.Year % 400 = 0 THEN 366 ELSE 365 END)
                FROM BonusLines l JOIN BonusRuns r ON r.Id = l.BonusRunId')
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Days",
                table: "BonusLines");

            migrationBuilder.DropColumn(
                name: "DaysChanged",
                table: "BonusLines");
        }
    }
}
