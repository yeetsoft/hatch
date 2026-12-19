using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatFilingReplyReaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FiledMessageId",
                schema: "hatch",
                table: "ChatFilingReplies",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReactedName",
                schema: "hatch",
                table: "ChatFilingReplies",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReactedType",
                schema: "hatch",
                table: "ChatFilingReplies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FiledMessageId",
                schema: "hatch",
                table: "ChatFilingReplies");

            migrationBuilder.DropColumn(
                name: "ReactedName",
                schema: "hatch",
                table: "ChatFilingReplies");

            migrationBuilder.DropColumn(
                name: "ReactedType",
                schema: "hatch",
                table: "ChatFilingReplies");
        }
    }
}
