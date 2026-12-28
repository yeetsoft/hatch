using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddPitchFiledDuringIssue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pitches_FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches",
                column: "FiledDuringIssueId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Pitches_Issues_FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches",
                column: "FiledDuringIssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pitches_Issues_FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches");

            migrationBuilder.DropIndex(
                name: "IX_Pitches_FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches");

            migrationBuilder.DropColumn(
                name: "FiledDuringIssueId",
                schema: "hatch",
                table: "Pitches");
        }
    }
}
