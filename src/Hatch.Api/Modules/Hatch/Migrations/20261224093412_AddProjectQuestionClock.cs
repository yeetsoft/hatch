using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectQuestionClock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "QuestionClockAt",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuestionClockBy",
                schema: "hatch",
                table: "Projects",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuestionClockEasyMinutes",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuestionClockHardMinutes",
                schema: "hatch",
                table: "Projects",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuestionClockLevel",
                schema: "hatch",
                table: "Projects",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuestionClockAt",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "QuestionClockBy",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "QuestionClockEasyMinutes",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "QuestionClockHardMinutes",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "QuestionClockLevel",
                schema: "hatch",
                table: "Projects");
        }
    }
}
