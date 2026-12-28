using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class StampEventsWithConversation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ConversationId",
                schema: "hatch",
                table: "IssueEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ForPersonId",
                schema: "hatch",
                table: "IssueEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IssueEvents_ConversationId",
                schema: "hatch",
                table: "IssueEvents",
                column: "ConversationId",
                filter: "\"ConversationId\" IS NOT NULL")
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IssueEvents_ConversationId",
                schema: "hatch",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "ConversationId",
                schema: "hatch",
                table: "IssueEvents");

            migrationBuilder.DropColumn(
                name: "ForPersonId",
                schema: "hatch",
                table: "IssueEvents");
        }
    }
}
