using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddRunnerMergeInterval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MergeIntervalSeconds",
                schema: "hatch",
                table: "RunnerSessions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MergeIntervalSeconds",
                schema: "hatch",
                table: "LegacyRunners",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MergeIntervalSeconds",
                schema: "hatch",
                table: "RunnerSessions");

            migrationBuilder.DropColumn(
                name: "MergeIntervalSeconds",
                schema: "hatch",
                table: "LegacyRunners");
        }
    }
}
