using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddAreaClimbWaiting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Waiting",
                schema: "hatch",
                table: "AreaClimbs",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WaitingWhy",
                schema: "hatch",
                table: "AreaClimbs",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Waiting",
                schema: "hatch",
                table: "AreaClimbs");

            migrationBuilder.DropColumn(
                name: "WaitingWhy",
                schema: "hatch",
                table: "AreaClimbs");
        }
    }
}
