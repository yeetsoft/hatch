using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatConversations",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkspaceId = table.Column<int>(type: "integer", nullable: false),
                    ChannelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MemberId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatConversations_ChatWorkspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "hatch",
                        principalTable: "ChatWorkspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatConversations_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "hatch",
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChatConversationAnswers",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChatConversationId = table.Column<long>(type: "bigint", nullable: false),
                    TurnId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceMessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    MessageIds = table.Column<string>(type: "text", nullable: false),
                    CursorEventId = table.Column<long>(type: "bigint", nullable: false),
                    Shown = table.Column<string>(type: "text", nullable: true),
                    EditedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Closed = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatConversationAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatConversationAnswers_ChatConversations_ChatConversationId",
                        column: x => x.ChatConversationId,
                        principalSchema: "hatch",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversationAnswers_ChatConversationId",
                schema: "hatch",
                table: "ChatConversationAnswers",
                column: "ChatConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversationAnswers_ChatConversationId_SourceMessageId",
                schema: "hatch",
                table: "ChatConversationAnswers",
                columns: new[] { "ChatConversationId", "SourceMessageId" },
                unique: true,
                filter: "\"SourceMessageId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversationAnswers_TurnId",
                schema: "hatch",
                table: "ChatConversationAnswers",
                column: "TurnId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_ConversationId",
                schema: "hatch",
                table: "ChatConversations",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_WorkspaceId_ChannelId_ThreadId",
                schema: "hatch",
                table: "ChatConversations",
                columns: new[] { "WorkspaceId", "ChannelId", "ThreadId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatConversationAnswers",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "ChatConversations",
                schema: "hatch");
        }
    }
}
