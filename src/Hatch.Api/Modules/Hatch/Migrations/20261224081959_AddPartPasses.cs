using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddPartPasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PartLooks",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartId = table.Column<long>(type: "bigint", nullable: false),
                    FirstAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Looks = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartLooks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartLooks_Parts_PartId",
                        column: x => x.PartId,
                        principalSchema: "hatch",
                        principalTable: "Parts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PartPasses",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    WokeBy = table.Column<string>(type: "jsonb", nullable: false),
                    Stage = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    TakenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Why = table.Column<string>(type: "text", nullable: true),
                    Head = table.Column<string>(type: "text", nullable: false),
                    GlanceText = table.Column<string>(type: "text", nullable: false),
                    GlanceAnswer = table.Column<string>(type: "text", nullable: true),
                    GlanceModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    GlanceTokens = table.Column<long>(type: "bigint", nullable: false),
                    GlanceCost = table.Column<decimal>(type: "numeric", nullable: false),
                    LookText = table.Column<string>(type: "text", nullable: true),
                    LookAnswer = table.Column<string>(type: "text", nullable: true),
                    LookModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LookTokens = table.Column<long>(type: "bigint", nullable: false),
                    LookCost = table.Column<decimal>(type: "numeric", nullable: false),
                    NotebookBefore = table.Column<string>(type: "text", nullable: false),
                    NotebookAfter = table.Column<string>(type: "text", nullable: true),
                    Say = table.Column<string>(type: "text", nullable: true),
                    Proposals = table.Column<string>(type: "text", nullable: true),
                    Read = table.Column<string>(type: "text", nullable: true),
                    Seen = table.Column<string>(type: "jsonb", nullable: false),
                    SeenEventId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartPasses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartPasses_Parts_PartId",
                        column: x => x.PartId,
                        principalSchema: "hatch",
                        principalTable: "Parts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PartLooks_PartId_LastAt",
                schema: "hatch",
                table: "PartLooks",
                columns: new[] { "PartId", "LastAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PartPasses_PartId",
                schema: "hatch",
                table: "PartPasses",
                column: "PartId",
                unique: true,
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PartPasses_PartId_CreatedAt",
                schema: "hatch",
                table: "PartPasses",
                columns: new[] { "PartId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PartLooks",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "PartPasses",
                schema: "hatch");
        }
    }
}
