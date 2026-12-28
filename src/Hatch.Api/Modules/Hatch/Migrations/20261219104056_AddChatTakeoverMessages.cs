using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatTakeoverMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatTakeoverMessages",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChatConversationId = table.Column<long>(type: "bigint", nullable: false),
                    OfferEventId = table.Column<long>(type: "bigint", nullable: true),
                    TakeoverId = table.Column<Guid>(type: "uuid", nullable: true),
                    MessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Shown = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Closed = table.Column<bool>(type: "boolean", nullable: false),
                    Dismissed = table.Column<bool>(type: "boolean", nullable: false),
                    PressedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatTakeoverMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatTakeoverMessages_ChatConversations_ChatConversationId",
                        column: x => x.ChatConversationId,
                        principalSchema: "hatch",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatTakeoverMessages_ChatConversationId_OfferEventId",
                schema: "hatch",
                table: "ChatTakeoverMessages",
                columns: new[] { "ChatConversationId", "OfferEventId" },
                unique: true,
                filter: "\"OfferEventId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatTakeoverMessages_TakeoverId",
                schema: "hatch",
                table: "ChatTakeoverMessages",
                column: "TakeoverId",
                unique: true,
                filter: "\"TakeoverId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatTakeoverMessages",
                schema: "hatch");
        }
    }
}
