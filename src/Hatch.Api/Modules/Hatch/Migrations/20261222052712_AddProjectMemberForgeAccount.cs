using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectMemberForgeAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ForgeLogin",
                schema: "hatch",
                table: "ProjectMembers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PreApprovesPullRequests",
                schema: "hatch",
                table: "ProjectMembers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreApprovesPullRequestsAt",
                schema: "hatch",
                table: "ProjectMembers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreApprovesPullRequestsBy",
                schema: "hatch",
                table: "ProjectMembers",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            // One forge account per project, whatever its case. EF cannot model an index on
            // lower(...), so the model snapshot omits it. Concurrent, so it does not block writes
            // while it builds; docs/migrations.md "An index on a table that holds rows".
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS \"IX_ProjectMembers_ProjectId_ForgeLoginLower\" " +
                "ON hatch.\"ProjectMembers\" (\"ProjectId\", lower(\"ForgeLogin\")) WHERE \"ForgeLogin\" IS NOT NULL;",
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS hatch.\"IX_ProjectMembers_ProjectId_ForgeLoginLower\";");

            migrationBuilder.DropColumn(
                name: "ForgeLogin",
                schema: "hatch",
                table: "ProjectMembers");

            migrationBuilder.DropColumn(
                name: "PreApprovesPullRequests",
                schema: "hatch",
                table: "ProjectMembers");

            migrationBuilder.DropColumn(
                name: "PreApprovesPullRequestsAt",
                schema: "hatch",
                table: "ProjectMembers");

            migrationBuilder.DropColumn(
                name: "PreApprovesPullRequestsBy",
                schema: "hatch",
                table: "ProjectMembers");
        }
    }
}
