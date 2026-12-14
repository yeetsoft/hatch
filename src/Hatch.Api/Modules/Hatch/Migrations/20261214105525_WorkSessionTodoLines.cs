using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class WorkSessionTodoLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "TodoId",
                schema: "hatch",
                table: "WorkSessionEntries",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessionEntries_TodoId",
                schema: "hatch",
                table: "WorkSessionEntries",
                column: "TodoId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkSessionEntries_Issues_TodoId",
                schema: "hatch",
                table: "WorkSessionEntries",
                column: "TodoId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkSessionEntries_Issues_TodoId",
                schema: "hatch",
                table: "WorkSessionEntries");

            migrationBuilder.DropIndex(
                name: "IX_WorkSessionEntries_TodoId",
                schema: "hatch",
                table: "WorkSessionEntries");

            migrationBuilder.DropColumn(
                name: "TodoId",
                schema: "hatch",
                table: "WorkSessionEntries");
        }
    }
}
