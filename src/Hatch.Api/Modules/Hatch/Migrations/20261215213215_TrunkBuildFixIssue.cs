using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class TrunkBuildFixIssue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TrunkBuilds_Issues_BugIssueId",
                schema: "hatch",
                table: "TrunkBuilds");

            migrationBuilder.RenameColumn(
                name: "BugIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                newName: "FixIssueId");

            migrationBuilder.RenameIndex(
                name: "IX_TrunkBuilds_BugIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                newName: "IX_TrunkBuilds_FixIssueId");

            migrationBuilder.AddColumn<string>(
                name: "OutageChecks",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "jsonb",
                nullable: true);

            // A trunk that is failing now has been failing on the checks it names
            // now: the one fact an upgraded row still holds. The rest of an outage
            // that began before this is not recoverable, and fills in as it goes on.
            migrationBuilder.Sql(
                """
                UPDATE "hatch"."TrunkBuilds" AS t
                SET "OutageChecks" = (
                    SELECT jsonb_agg(c->>'name' ORDER BY (c->>'name') COLLATE "C")
                    FROM jsonb_array_elements(t."Failing") AS c)
                WHERE t."Failing" IS NOT NULL AND t."Verdict" IN ('failed', 'pending');
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_TrunkBuilds_Issues_FixIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                column: "FixIssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TrunkBuilds_Issues_FixIssueId",
                schema: "hatch",
                table: "TrunkBuilds");

            migrationBuilder.DropColumn(
                name: "OutageChecks",
                schema: "hatch",
                table: "TrunkBuilds");

            migrationBuilder.RenameColumn(
                name: "FixIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                newName: "BugIssueId");

            migrationBuilder.RenameIndex(
                name: "IX_TrunkBuilds_FixIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                newName: "IX_TrunkBuilds_BugIssueId");

            migrationBuilder.AddForeignKey(
                name: "FK_TrunkBuilds_Issues_BugIssueId",
                schema: "hatch",
                table: "TrunkBuilds",
                column: "BugIssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
