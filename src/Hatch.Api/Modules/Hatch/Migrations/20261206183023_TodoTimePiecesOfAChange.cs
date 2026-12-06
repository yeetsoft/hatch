using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class TodoTimePiecesOfAChange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TodoTimes_PersonId_ChangeId",
                schema: "hatch",
                table: "TodoTimes");

            migrationBuilder.CreateIndex(
                name: "IX_TodoTimes_PersonId_ChangeId_StartedAt",
                schema: "hatch",
                table: "TodoTimes",
                columns: new[] { "PersonId", "ChangeId", "StartedAt" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TodoTimes_PersonId_ChangeId_StartedAt",
                schema: "hatch",
                table: "TodoTimes");

            migrationBuilder.CreateIndex(
                name: "IX_TodoTimes_PersonId_ChangeId",
                schema: "hatch",
                table: "TodoTimes",
                columns: new[] { "PersonId", "ChangeId" },
                unique: true);
        }
    }
}
