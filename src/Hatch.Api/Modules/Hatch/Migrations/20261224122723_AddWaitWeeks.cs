using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddWaitWeeks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FirstPassAt",
                schema: "hatch",
                table: "Parts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WaitWeeks",
                schema: "hatch",
                columns: table => new
                {
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    WeekStart = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Tickets = table.Column<int>(type: "integer", nullable: false),
                    Waited = table.Column<int>(type: "integer", nullable: false),
                    PersonSeconds = table.Column<long>(type: "bigint", nullable: false),
                    SpanSeconds = table.Column<long>(type: "bigint", nullable: false),
                    Rule = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaitWeeks", x => new { x.ProjectId, x.WeekStart });
                    table.ForeignKey(
                        name: "FK_WaitWeeks_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "hatch",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WaitWeeks",
                schema: "hatch");

            migrationBuilder.DropColumn(
                name: "FirstPassAt",
                schema: "hatch",
                table: "Parts");
        }
    }
}
