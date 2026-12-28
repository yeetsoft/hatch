using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatWaitingRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatWaitingRuns",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkspaceId = table.Column<int>(type: "integer", nullable: false),
                    LinkId = table.Column<int>(type: "integer", nullable: false),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedBecause = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    DoneCount = table.Column<int>(type: "integer", nullable: false),
                    FreedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatWaitingRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatWaitingRuns_ChatLinks_LinkId",
                        column: x => x.LinkId,
                        principalSchema: "hatch",
                        principalTable: "ChatLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatWaitingRuns_ChatWorkspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalSchema: "hatch",
                        principalTable: "ChatWorkspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChatWaitingRunItems",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RunId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IssueKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    Frees = table.Column<int>(type: "integer", nullable: false),
                    MessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    State = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Basis = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatWaitingRunItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatWaitingRunItems_ChatWaitingRuns_RunId",
                        column: x => x.RunId,
                        principalSchema: "hatch",
                        principalTable: "ChatWaitingRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatWaitingRunItems_RunId",
                schema: "hatch",
                table: "ChatWaitingRunItems",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatWaitingRuns_LinkId_EndedAt",
                schema: "hatch",
                table: "ChatWaitingRuns",
                columns: new[] { "LinkId", "EndedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatWaitingRuns_WorkspaceId_ChannelId_ThreadId",
                schema: "hatch",
                table: "ChatWaitingRuns",
                columns: new[] { "WorkspaceId", "ChannelId", "ThreadId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatWaitingRunItems",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "ChatWaitingRuns",
                schema: "hatch");
        }
    }
}
