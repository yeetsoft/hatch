using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddAwayReturn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReturnToldAt",
                schema: "hatch",
                table: "PersonAways",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SpellStartedAt",
                schema: "hatch",
                table: "PersonAways",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AwayReturnDecisions",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    QuestionId = table.Column<long>(type: "bigint", nullable: false),
                    KeptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AwayReturnDecisions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AwayReturnDecisions_Subject_QuestionId",
                schema: "hatch",
                table: "AwayReturnDecisions",
                columns: new[] { "Subject", "QuestionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AwayReturnDecisions",
                schema: "hatch");

            migrationBuilder.DropColumn(
                name: "ReturnToldAt",
                schema: "hatch",
                table: "PersonAways");

            migrationBuilder.DropColumn(
                name: "SpellStartedAt",
                schema: "hatch",
                table: "PersonAways");
        }
    }
}
