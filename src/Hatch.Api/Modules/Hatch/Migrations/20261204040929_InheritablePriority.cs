using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class InheritablePriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Priority",
                schema: "hatch",
                table: "Issues",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            // An own Normal used to be the only way to carry no level at all -
            // every row that held one meant inherit, not a real stop. The walk
            // now stops at a real Normal, so every row that meant the old
            // "nothing set" reads that way going forward: null, not 0.
            migrationBuilder.Sql("UPDATE hatch.\"Issues\" SET \"Priority\" = NULL WHERE \"Priority\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE hatch.\"Issues\" SET \"Priority\" = 0 WHERE \"Priority\" IS NULL");

            migrationBuilder.AlterColumn<int>(
                name: "Priority",
                schema: "hatch",
                table: "Issues",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
