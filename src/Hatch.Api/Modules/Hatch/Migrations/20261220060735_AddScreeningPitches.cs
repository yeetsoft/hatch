using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddScreeningPitches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScreeningPitches",
                schema: "hatch",
                columns: table => new
                {
                    IssueId = table.Column<long>(type: "bigint", nullable: false),
                    PitchId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScreeningPitches", x => new { x.IssueId, x.PitchId });
                    table.ForeignKey(
                        name: "FK_ScreeningPitches_Issues_IssueId",
                        column: x => x.IssueId,
                        principalSchema: "hatch",
                        principalTable: "Issues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ScreeningPitches_Pitches_PitchId",
                        column: x => x.PitchId,
                        principalSchema: "hatch",
                        principalTable: "Pitches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScreeningPitches_PitchId",
                schema: "hatch",
                table: "ScreeningPitches",
                column: "PitchId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScreeningPitches",
                schema: "hatch");
        }
    }
}
