using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatFilingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatWorkspaces_FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces",
                column: "FilingStatusId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatWorkspaces_Statuses_FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces",
                column: "FilingStatusId",
                principalSchema: "hatch",
                principalTable: "Statuses",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatWorkspaces_Statuses_FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces");

            migrationBuilder.DropIndex(
                name: "IX_ChatWorkspaces_FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces");

            migrationBuilder.DropColumn(
                name: "FilingStatusId",
                schema: "hatch",
                table: "ChatWorkspaces");
        }
    }
}
