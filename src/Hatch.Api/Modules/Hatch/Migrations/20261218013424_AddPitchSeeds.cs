using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddPitchSeeds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PitchSeeds",
                schema: "hatch",
                columns: table => new
                {
                    PitchId = table.Column<long>(type: "bigint", nullable: false),
                    SeedId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PitchSeeds", x => new { x.PitchId, x.SeedId });
                    table.ForeignKey(
                        name: "FK_PitchSeeds_Pitches_PitchId",
                        column: x => x.PitchId,
                        principalSchema: "hatch",
                        principalTable: "Pitches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PitchSeeds_Pitches_SeedId",
                        column: x => x.SeedId,
                        principalSchema: "hatch",
                        principalTable: "Pitches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PitchSeeds_SeedId",
                schema: "hatch",
                table: "PitchSeeds",
                column: "SeedId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PitchSeeds",
                schema: "hatch");
        }
    }
}
