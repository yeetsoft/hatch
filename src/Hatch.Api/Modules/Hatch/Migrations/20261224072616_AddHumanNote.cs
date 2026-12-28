using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddHumanNote : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HumanNoteDo",
                schema: "hatch",
                table: "Issues",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HumanNoteMinutes",
                schema: "hatch",
                table: "Issues",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HumanNoteWith",
                schema: "hatch",
                table: "Issues",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HumanNoteDo",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "HumanNoteMinutes",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "HumanNoteWith",
                schema: "hatch",
                table: "Issues");
        }
    }
}
