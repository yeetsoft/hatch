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
            migrationBuilder.AddColumn<int>(
                name: "DecisionsLimit",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DecisionsLimitAt",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DecisionsLimitBy",
                schema: "hatch",
                table: "Projects",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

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

            migrationBuilder.AddColumn<string>(
                name: "OnAnswer",
                schema: "hatch",
                table: "Comments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OnAnswerOption",
                schema: "hatch",
                table: "Comments",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecisionsLimit",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "DecisionsLimitAt",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "DecisionsLimitBy",
                schema: "hatch",
                table: "Projects");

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

            migrationBuilder.DropColumn(
                name: "OnAnswer",
                schema: "hatch",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "OnAnswerOption",
                schema: "hatch",
                table: "Comments");
        }
    }
}
