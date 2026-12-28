using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueProjectActivityIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Issues_ProjectId_ActivityAt_Id",
                schema: "hatch",
                table: "Issues",
                columns: new[] { "ProjectId", "ActivityAt", "Id" },
                descending: new[] { false, true, true })
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Issues_ProjectId_ActivityAt_Id",
                schema: "hatch",
                table: "Issues");
        }
    }
}
