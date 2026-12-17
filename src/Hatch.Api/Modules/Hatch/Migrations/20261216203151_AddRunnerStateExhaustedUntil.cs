using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddRunnerStateExhaustedUntil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExhaustedUntil",
                schema: "hatch",
                table: "RunnerStates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExhaustedWindow",
                schema: "hatch",
                table: "RunnerStates",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExhaustedUntil",
                schema: "hatch",
                table: "RunnerStates");

            migrationBuilder.DropColumn(
                name: "ExhaustedWindow",
                schema: "hatch",
                table: "RunnerStates");
        }
    }
}
