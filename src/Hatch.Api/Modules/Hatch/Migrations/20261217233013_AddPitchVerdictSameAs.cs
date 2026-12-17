using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddPitchVerdictSameAs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PitchVerdicts_SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts",
                column: "SameAsIssueId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_PitchVerdicts_Issues_SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts",
                column: "SameAsIssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PitchVerdicts_Issues_SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts");

            migrationBuilder.DropIndex(
                name: "IX_PitchVerdicts_SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts");

            migrationBuilder.DropColumn(
                name: "SameAsIssueId",
                schema: "hatch",
                table: "PitchVerdicts");
        }
    }
}
