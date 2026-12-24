using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatMessageParent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ParentId",
                schema: "hatch",
                table: "ChatMessages",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ParentId",
                schema: "hatch",
                table: "ChatMessages",
                column: "ParentId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_ChatMessages_ParentId",
                schema: "hatch",
                table: "ChatMessages",
                column: "ParentId",
                principalSchema: "hatch",
                principalTable: "ChatMessages",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_ChatMessages_ParentId",
                schema: "hatch",
                table: "ChatMessages");

            migrationBuilder.DropIndex(
                name: "IX_ChatMessages_ParentId",
                schema: "hatch",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "ParentId",
                schema: "hatch",
                table: "ChatMessages");
        }
    }
}
