using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddTodoGiven : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "GivenAt",
                schema: "hatch",
                table: "Issues",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GivenByApiKeyId",
                schema: "hatch",
                table: "Issues",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GivenByPersonId",
                schema: "hatch",
                table: "Issues",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "GivenCommentId",
                schema: "hatch",
                table: "Issues",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Issues_OneGiver",
                schema: "hatch",
                table: "Issues",
                sql: "num_nonnulls(\"GivenByPersonId\", \"GivenByApiKeyId\") <= 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Issues_OneGiver",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "GivenAt",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "GivenByApiKeyId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "GivenByPersonId",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "GivenCommentId",
                schema: "hatch",
                table: "Issues");
        }
    }
}
