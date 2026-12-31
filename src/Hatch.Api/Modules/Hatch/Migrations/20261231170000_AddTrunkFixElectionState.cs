using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddTrunkFixElectionState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ElectionClosed",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FixNamedAt",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FixQuietToldAt",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FixWhy",
                schema: "hatch",
                table: "TrunkBuilds",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ElectionClosed", schema: "hatch", table: "TrunkBuilds");
            migrationBuilder.DropColumn(name: "FixNamedAt", schema: "hatch", table: "TrunkBuilds");
            migrationBuilder.DropColumn(name: "FixQuietToldAt", schema: "hatch", table: "TrunkBuilds");
            migrationBuilder.DropColumn(name: "FixWhy", schema: "hatch", table: "TrunkBuilds");
        }
    }
}
