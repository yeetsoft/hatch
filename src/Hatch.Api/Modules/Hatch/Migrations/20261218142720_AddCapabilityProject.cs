using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddCapabilityProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Capabilities_Issues_IssueId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.AlterColumn<int>(
                name: "Position",
                schema: "hatch",
                table: "Capabilities",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<long>(
                name: "IssueId",
                schema: "hatch",
                table: "Capabilities",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                schema: "hatch",
                table: "Capabilities",
                type: "integer",
                nullable: true);

            // Every capability that exists reads as its ambition's project. Rows an older
            // build inserts from here on have none, and read as their ambition's too.
            migrationBuilder.Sql(
                """
                UPDATE hatch."Capabilities" c SET "ProjectId" = i."ProjectId"
                FROM hatch."Issues" i
                WHERE c."IssueId" = i."Id" AND c."ProjectId" IS NULL
                """);

            migrationBuilder.CreateTable(
                name: "ProjectEvents",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    AreaId = table.Column<long>(type: "bigint", nullable: true),
                    CapabilityId = table.Column<long>(type: "bigint", nullable: true),
                    Actor = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectEvents_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "hatch",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Capabilities_ProjectId",
                schema: "hatch",
                table: "Capabilities",
                column: "ProjectId")
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEvents_CapabilityId",
                schema: "hatch",
                table: "ProjectEvents",
                column: "CapabilityId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectEvents_ProjectId",
                schema: "hatch",
                table: "ProjectEvents",
                column: "ProjectId");

            migrationBuilder.AddForeignKey(
                name: "FK_Capabilities_Issues_IssueId",
                schema: "hatch",
                table: "Capabilities",
                column: "IssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Capabilities_Projects_ProjectId",
                schema: "hatch",
                table: "Capabilities",
                column: "ProjectId",
                principalSchema: "hatch",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Capabilities_Issues_IssueId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropForeignKey(
                name: "FK_Capabilities_Projects_ProjectId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropTable(
                name: "ProjectEvents",
                schema: "hatch");

            migrationBuilder.DropIndex(
                name: "IX_Capabilities_ProjectId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                schema: "hatch",
                table: "Capabilities");

            migrationBuilder.AlterColumn<int>(
                name: "Position",
                schema: "hatch",
                table: "Capabilities",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "IssueId",
                schema: "hatch",
                table: "Capabilities",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Capabilities_Issues_IssueId",
                schema: "hatch",
                table: "Capabilities",
                column: "IssueId",
                principalSchema: "hatch",
                principalTable: "Issues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
