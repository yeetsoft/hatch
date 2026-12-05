using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddTodoAskedBySource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AskedByName",
                schema: "hatch",
                table: "Issues",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AskedByPersonId",
                schema: "hatch",
                table: "Issues",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceKind",
                schema: "hatch",
                table: "Issues",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceLink",
                schema: "hatch",
                table: "Issues",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceQuote",
                schema: "hatch",
                table: "Issues",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AskedByName",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "AskedByPersonId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SourceKind",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SourceLink",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SourceQuote",
                schema: "hatch",
                table: "Issues");
        }
    }
}
