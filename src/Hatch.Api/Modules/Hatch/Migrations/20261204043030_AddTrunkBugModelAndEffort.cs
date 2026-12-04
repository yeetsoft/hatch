using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddTrunkBugModelAndEffort : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AutoHealBugEffort",
                schema: "hatch",
                table: "Projects",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "max");

            migrationBuilder.AddColumn<string>(
                name: "AutoHealBugModel",
                schema: "hatch",
                table: "Projects",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "fable");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoHealBugEffort",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "AutoHealBugModel",
                schema: "hatch",
                table: "Projects");
        }
    }
}
