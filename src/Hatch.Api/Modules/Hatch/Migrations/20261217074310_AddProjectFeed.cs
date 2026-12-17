using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectFeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FeedBatchSize",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<string>(
                name: "FeedBrief",
                schema: "hatch",
                table: "Projects",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "FeedColumnIds",
                schema: "hatch",
                table: "Projects",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "FeedDailyLimit",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "FeedFloor",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FeedBatchSize",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FeedBrief",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FeedColumnIds",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FeedDailyLimit",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FeedFloor",
                schema: "hatch",
                table: "Projects");
        }
    }
}
