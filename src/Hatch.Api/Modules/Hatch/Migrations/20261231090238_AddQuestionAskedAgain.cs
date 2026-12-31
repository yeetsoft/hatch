using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddQuestionAskedAgain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AskedAgainId",
                schema: "hatch",
                table: "Comments",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_AskedAgainId",
                schema: "hatch",
                table: "Comments",
                column: "AskedAgainId",
                filter: "\"AskedAgainId\" IS NOT NULL")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Comments_Comments_AskedAgainId",
                schema: "hatch",
                table: "Comments",
                column: "AskedAgainId",
                principalSchema: "hatch",
                principalTable: "Comments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Comments_Comments_AskedAgainId",
                schema: "hatch",
                table: "Comments");

            migrationBuilder.DropIndex(
                name: "IX_Comments_AskedAgainId",
                schema: "hatch",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AskedAgainId",
                schema: "hatch",
                table: "Comments");
        }
    }
}
