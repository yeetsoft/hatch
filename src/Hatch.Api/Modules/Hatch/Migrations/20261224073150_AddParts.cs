using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddParts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Parts",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ApiKeyId = table.Column<Guid>(type: "uuid", nullable: true),
                    GlanceModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LookModel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    GapMinutes = table.Column<int>(type: "integer", nullable: false),
                    PassesPerDay = table.Column<int>(type: "integer", nullable: false),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AskedBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Parts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PartThreads",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PartId = table.Column<long>(type: "bigint", nullable: false),
                    IssueId = table.Column<long>(type: "bigint", nullable: true),
                    Thing = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Watching = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Expects = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    LookAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CorrectedBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    CorrectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartThreads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PartThreads_Issues_IssueId",
                        column: x => x.IssueId,
                        principalSchema: "hatch",
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PartThreads_Parts_PartId",
                        column: x => x.PartId,
                        principalSchema: "hatch",
                        principalTable: "Parts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Parts_Name",
                schema: "hatch",
                table: "Parts",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PartThreads_IssueId",
                schema: "hatch",
                table: "PartThreads",
                column: "IssueId");

            migrationBuilder.CreateIndex(
                name: "IX_PartThreads_PartId_ClosedAt_LookAt",
                schema: "hatch",
                table: "PartThreads",
                columns: new[] { "PartId", "ClosedAt", "LookAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PartThreads",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "Parts",
                schema: "hatch");
        }
    }
}
