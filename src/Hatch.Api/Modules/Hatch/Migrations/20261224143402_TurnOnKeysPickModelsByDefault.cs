using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// A project lets keys set or lower picks unless an owner says otherwise.
    /// The column defaults to true, and every project nobody has written the
    /// setting on is turned on. One an owner has written keeps its value.
    /// </summary>
    /// <remarks>
    /// Before <c>Up()</c> every unstamped row was false, so <c>Down()</c> puts
    /// them all back.
    /// </remarks>
    public partial class TurnOnKeysPickModelsByDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<bool>(
                name: "KeysPickModels",
                schema: "hatch",
                table: "Projects",
                type: "boolean",
                nullable: false,
                defaultValue: true,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: false);

            migrationBuilder.Sql("""
                UPDATE hatch."Projects" SET "KeysPickModels" = TRUE
                WHERE "KeysPickModelsBy" IS NULL AND "KeysPickModelsAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<bool>(
                name: "KeysPickModels",
                schema: "hatch",
                table: "Projects",
                type: "boolean",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: true);

            migrationBuilder.Sql("""
                UPDATE hatch."Projects" SET "KeysPickModels" = FALSE
                WHERE "KeysPickModelsBy" IS NULL AND "KeysPickModelsAt" IS NULL;
                """);
        }
    }
}
