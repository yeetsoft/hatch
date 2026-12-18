using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssuePicks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodingEffort",
                schema: "hatch",
                table: "Issues",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodingModel",
                schema: "hatch",
                table: "Issues",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodingPickBy",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlanningEffort",
                schema: "hatch",
                table: "Issues",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlanningModel",
                schema: "hatch",
                table: "Issues",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlanningPickBy",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CodingEffort",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "CodingModel",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "CodingPickBy",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "PlanningEffort",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "PlanningModel",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "PlanningPickBy",
                schema: "hatch",
                table: "Issues");
        }
    }
}
