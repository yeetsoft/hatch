using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueWaitsForQuestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "WaitsForQuestionId",
                schema: "hatch",
                table: "Issues",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_WaitsForQuestionId",
                schema: "hatch",
                table: "Issues",
                column: "WaitsForQuestionId",
                filter: "\"WaitsForQuestionId\" IS NOT NULL")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Issues_Comments_WaitsForQuestionId",
                schema: "hatch",
                table: "Issues",
                column: "WaitsForQuestionId",
                principalSchema: "hatch",
                principalTable: "Comments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Issues_Comments_WaitsForQuestionId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_Issues_WaitsForQuestionId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "WaitsForQuestionId",
                schema: "hatch",
                table: "Issues");
        }
    }
}
