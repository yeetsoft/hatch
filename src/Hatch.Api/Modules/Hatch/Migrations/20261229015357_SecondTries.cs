using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class SecondTries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FilesSecondTryTickets",
                schema: "hatch",
                table: "Projects",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FilesSecondTryTicketsAt",
                schema: "hatch",
                table: "Projects",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FilesSecondTryTicketsBy",
                schema: "hatch",
                table: "Projects",
                type: "character varying(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SecondTries",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    Canonical = table.Column<string>(type: "text", nullable: false),
                    Case = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RunId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    RunUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    RanAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IssueId = table.Column<long>(type: "bigint", nullable: true),
                    Filed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecondTries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SecondTries_Issues_IssueId",
                        column: x => x.IssueId,
                        principalSchema: "hatch",
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SecondTries_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "hatch",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SecondTries_Canonical_Case_RunId",
                schema: "hatch",
                table: "SecondTries",
                columns: new[] { "Canonical", "Case", "RunId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecondTries_IssueId",
                schema: "hatch",
                table: "SecondTries",
                column: "IssueId");

            migrationBuilder.CreateIndex(
                name: "IX_SecondTries_ProjectId_Case",
                schema: "hatch",
                table: "SecondTries",
                columns: new[] { "ProjectId", "Case" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SecondTries",
                schema: "hatch");

            migrationBuilder.DropColumn(
                name: "FilesSecondTryTickets",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FilesSecondTryTicketsAt",
                schema: "hatch",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FilesSecondTryTicketsBy",
                schema: "hatch",
                table: "Projects");
        }
    }
}
