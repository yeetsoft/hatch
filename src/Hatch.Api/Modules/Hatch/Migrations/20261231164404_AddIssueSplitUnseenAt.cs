using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueSplitUnseenAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SplitUnseenAt",
                schema: "hatch",
                table: "Issues",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_SplitUnseenAt",
                schema: "hatch",
                table: "Issues",
                column: "SplitUnseenAt",
                filter: "\"SplitUnseenAt\" IS NOT NULL")
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Issues_SplitUnseenAt",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "SplitUnseenAt",
                schema: "hatch",
                table: "Issues");
        }
    }
}
