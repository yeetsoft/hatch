using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddAreas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AreaId",
                schema: "hatch",
                table: "Capabilities",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Level",
                schema: "hatch",
                table: "Capabilities",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Areas",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    ParentId = table.Column<long>(type: "bigint", nullable: true),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    GoalLevel = table.Column<int>(type: "integer", nullable: true),
                    GoalBy = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Areas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Areas_Areas_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "hatch",
                        principalTable: "Areas",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Areas_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "hatch",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Capabilities_AreaId",
                schema: "hatch",
                table: "Capabilities",
                column: "AreaId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Capabilities_AreaAndLevel",
                schema: "hatch",
                table: "Capabilities",
                sql: "(\"AreaId\" IS NULL) = (\"Level\" IS NULL) AND (\"Level\" IS NULL OR \"Level\" BETWEEN 1 AND 9)");

            migrationBuilder.CreateIndex(
                name: "IX_Areas_ParentId",
                schema: "hatch",
                table: "Areas",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_Areas_ProjectId_ParentId_Position",
                schema: "hatch",
                table: "Areas",
                columns: new[] { "ProjectId", "ParentId", "Position" });

            migrationBuilder.AddForeignKey(
                name: "FK_Capabilities_Areas_AreaId",
                schema: "hatch",
                table: "Capabilities",
                column: "AreaId",
                principalSchema: "hatch",
                principalTable: "Areas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Capabilities_Areas_AreaId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropTable(
                name: "Areas",
                schema: "hatch");

            migrationBuilder.DropIndex(
                name: "IX_Capabilities_AreaId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Capabilities_AreaAndLevel",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropColumn(
                name: "AreaId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropColumn(
                name: "Level",
                schema: "hatch",
                table: "Capabilities");
        }
    }
}
