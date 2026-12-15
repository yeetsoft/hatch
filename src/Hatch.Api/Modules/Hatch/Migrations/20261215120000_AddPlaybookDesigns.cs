using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// A playbook row can say it designs: its session explores a ticket the way
    /// a design conversation does, with flows, pictures and a direction, and
    /// writes the result into the Specification before the ticket is broken
    /// down. The column is not null and false everywhere, so no existing row
    /// changes.
    /// </summary>
    public partial class AddPlaybookDesigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Designs",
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
                name: "Designs",
                schema: "hatch",
                table: "Playbooks");
        }
    }
}
