using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueBreakdowns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IssueBreakdowns",
                schema: "hatch",
                columns: table => new
                {
                    IssueId = table.Column<long>(type: "bigint", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Specification = table.Column<string>(type: "text", nullable: false),
                    ChangedByPerson = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IssueBreakdowns", x => x.IssueId);
                    table.ForeignKey(
                        name: "FK_IssueBreakdowns_Issues_IssueId",
                        column: x => x.IssueId,
                        principalSchema: "hatch",
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // An issue that already has a Specification gets the record as it
            // stands: its two texts, unmarked. The description it was written
            // from is not known for an old issue, so the description it holds
            // now is what is recorded. A blank Specification is none.
            migrationBuilder.Sql("""
            INSERT INTO hatch."IssueBreakdowns" ("IssueId", "Description", "Specification", "ChangedByPerson")
            SELECT "Id", "Description", "Specification", false
            FROM hatch."Issues"
            WHERE btrim("Specification", E' \t\r\n') <> '';
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IssueBreakdowns",
                schema: "hatch");
        }
    }
}
