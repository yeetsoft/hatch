using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatWaitingRunOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OfferMessageId",
                schema: "hatch",
                table: "ChatWaitingRunItems",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OfferText",
                schema: "hatch",
                table: "ChatWaitingRunItems",
                type: "character varying(100000)",
                maxLength: 100000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplyMessageId",
                schema: "hatch",
                table: "ChatWaitingRunItems",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OfferMessageId",
                schema: "hatch",
                table: "ChatWaitingRunItems");

            migrationBuilder.DropColumn(
                name: "OfferText",
                schema: "hatch",
                table: "ChatWaitingRunItems");

            migrationBuilder.DropColumn(
                name: "ReplyMessageId",
                schema: "hatch",
                table: "ChatWaitingRunItems");
        }
    }
}
