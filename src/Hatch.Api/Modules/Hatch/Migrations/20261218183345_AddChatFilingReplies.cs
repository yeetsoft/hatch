using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatFilingReplies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatFilingReplies",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkspaceId = table.Column<int>(type: "integer", nullable: false),
                    ChannelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IssueId = table.Column<long>(type: "bigint", nullable: true),
                    Mention = table.Column<string>(type: "text", nullable: true),
                    StatusId = table.Column<int>(type: "integer", nullable: false),
                    TitleIsGuess = table.Column<bool>(type: "boolean", nullable: false),
                    ThreadUnread = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatFilingReplies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatFilingReplies_ChatWorkspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "hatch",
                        principalTable: "ChatWorkspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatFilingReplies_Issues_IssueId",
                        column: x => x.IssueId,
                        principalSchema: "hatch",
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatFilingReplies_IssueId",
                schema: "hatch",
                table: "ChatFilingReplies",
                column: "IssueId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatFilingReplies_WorkspaceId_ChannelId_MessageId",
                schema: "hatch",
                table: "ChatFilingReplies",
                columns: new[] { "WorkspaceId", "ChannelId", "MessageId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatFilingReplies",
                schema: "hatch");
        }
    }
}
