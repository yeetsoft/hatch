using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueTextWriters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionWrittenBy",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionWrittenByKind",
                schema: "hatch",
                table: "Issues",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpecificationWrittenBy",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpecificationWrittenByKind",
                schema: "hatch",
                table: "Issues",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DescriptionWrittenBy",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "DescriptionWrittenByKind",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SpecificationWrittenBy",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SpecificationWrittenByKind",
                schema: "hatch",
                table: "Issues");
        }
    }
}
