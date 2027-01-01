using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueSplitAsked : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SplitAskedAt",
                schema: "hatch",
                table: "Issues",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues",
                column: "SplitAskedQuestionId",
                filter: "\"SplitAskedQuestionId\" IS NOT NULL")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Issues_Comments_SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues",
                column: "SplitAskedQuestionId",
                principalSchema: "hatch",
                principalTable: "Comments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Issues_Comments_SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropIndex(
                name: "IX_Issues_SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SplitAskedAt",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SplitAskedQuestionId",
                schema: "hatch",
                table: "Issues");
        }
    }
}
