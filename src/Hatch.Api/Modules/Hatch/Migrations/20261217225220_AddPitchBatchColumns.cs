using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddPitchBatchColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Asked",
                schema: "hatch",
                table: "Pitches",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "MatchHash",
                schema: "hatch",
                table: "Pitches",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchKey",
                schema: "hatch",
                table: "Pitches",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pitches_ProjectId_Source_MatchHash",
                schema: "hatch",
                table: "Pitches",
                columns: new[] { "ProjectId", "Source", "MatchHash" },
                unique: true,
                filter: "\"SourceKind\" = 'outside'")
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Pitches_ProjectId_Source_MatchHash",
                schema: "hatch",
                table: "Pitches");

            migrationBuilder.DropColumn(
                name: "Asked",
                schema: "hatch",
                table: "Pitches");

            migrationBuilder.DropColumn(
                name: "MatchHash",
                schema: "hatch",
                table: "Pitches");

            migrationBuilder.DropColumn(
                name: "MatchKey",
                schema: "hatch",
                table: "Pitches");
        }
    }
}
