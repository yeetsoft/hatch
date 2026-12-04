using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueStopgap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Stopgap",
                schema: "hatch",
                table: "Issues",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "StopgapCauseId",
                schema: "hatch",
                table: "Issues",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_StopgapCauseId",
                schema: "hatch",
                table: "Issues",
                column: "StopgapCauseId");

            migrationBuilder.AddForeignKey(
                name: "FK_Issues_Issues_StopgapCauseId",
                schema: "hatch",
                table: "Issues",
                column: "StopgapCauseId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Issues_Issues_StopgapCauseId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_Issues_StopgapCauseId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "Stopgap",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "StopgapCauseId",
                schema: "hatch",
                table: "Issues");
        }
    }
}
