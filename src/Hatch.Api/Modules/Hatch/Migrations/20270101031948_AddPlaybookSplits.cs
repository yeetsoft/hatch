using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// A playbook row can say it splits: its session cuts a ticket in two, keeping what can be
    /// done and parking what waits on an answer. The column is not null and false everywhere,
    /// so no existing row changes.
    /// </summary>
    public partial class AddPlaybookSplits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Splits",
                schema: "hatch",
                table: "Playbooks",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Splits",
                schema: "hatch",
                table: "Playbooks");
        }
    }
}
