using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectTrainRestart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrainRestartAt",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrainRestartBy",
                schema: "hatch",
                table: "Projects",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrainRestartHeard",
                schema: "hatch",
                table: "Projects",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "TrainRestartSeq",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrainRestartAt",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainRestartBy",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainRestartHeard",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TrainRestartSeq",
                schema: "hatch",
                table: "Projects");
        }
    }
}
