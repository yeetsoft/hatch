using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class TrunkOutageEnded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EndedAt",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndedChecks",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndedSha",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EndedAt",
                schema: "hatch",
                table: "TrunkBuilds");

            migrationBuilder.DropColumn(
                name: "EndedChecks",
                schema: "hatch",
                table: "TrunkBuilds");

            migrationBuilder.DropColumn(
                name: "EndedSha",
                schema: "hatch",
                table: "TrunkBuilds");
        }
    }
}
