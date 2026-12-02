using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectTrainAct : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrainActAt",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrainActBy",
                schema: "hatch",
                table: "Projects",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrainActElected",
                schema: "hatch",
                table: "Projects",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TrainActIssueId",
                schema: "hatch",
                table: "Projects",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrainActKind",
                schema: "hatch",
                table: "Projects",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrainOffElectionSince",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrainActAt",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainActBy",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainActElected",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainActIssueId",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainActKind",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainOffElectionSince",
                schema: "hatch",
                table: "Projects");
        }
    }
}
