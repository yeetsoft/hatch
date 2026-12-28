using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class WidenPlaybookTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PlaybookKey",
                schema: "hatch",
                table: "WorkLogEntries",
                type: "character varying(91)",
                maxLength: 91,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(71)",
                oldMaxLength: 71,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Types",
                schema: "hatch",
                table: "WipLimits",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60);

            migrationBuilder.AlterColumn<string>(
                name: "Types",
                schema: "hatch",
                table: "Playbooks",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PlaybookKey",
                schema: "hatch",
                table: "WorkLogEntries",
                type: "character varying(71)",
                maxLength: 71,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(91)",
                oldMaxLength: 91,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Types",
                schema: "hatch",
                table: "WipLimits",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AlterColumn<string>(
                name: "Types",
                schema: "hatch",
                table: "Playbooks",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);
        }
    }
}
