using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueLeftWhole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LeftWholeName",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeftWholeReason",
                schema: "hatch",
                table: "Issues",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LeftWholeName",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "LeftWholeReason",
                schema: "hatch",
                table: "Issues");
        }
    }
}
