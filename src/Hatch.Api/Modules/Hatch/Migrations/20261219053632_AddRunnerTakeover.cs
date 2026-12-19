using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddRunnerTakeover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "HoldingTakeoverId",
                schema: "hatch",
                table: "RunnerSessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Takeovers",
                schema: "hatch",
                table: "RunnerSessions",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RunnerTakeovers",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApiKeyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Host = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    When = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AskedKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    HeldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndingAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndWhy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RunnerTakeovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RunnerTakeovers_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "hatch",
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RunnerTakeovers_ApiKeyId",
                schema: "hatch",
                table: "RunnerTakeovers",
                column: "ApiKeyId",
                unique: true,
                filter: "\"EndedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RunnerTakeovers_ConversationId",
                schema: "hatch",
                table: "RunnerTakeovers",
                column: "ConversationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RunnerTakeovers",
                schema: "hatch");

            migrationBuilder.DropColumn(
                name: "HoldingTakeoverId",
                schema: "hatch",
                table: "RunnerSessions");

            migrationBuilder.DropColumn(
                name: "Takeovers",
                schema: "hatch",
                table: "RunnerSessions");
        }
    }
}
