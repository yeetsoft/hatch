using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddAreaPitch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PitchId",
                schema: "hatch",
                table: "Areas",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Areas_PitchId",
                schema: "hatch",
                table: "Areas",
                column: "PitchId",
                unique: true)
                .Annotation("Npgsql:CreatedConcurrently", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Areas_Pitches_PitchId",
                schema: "hatch",
                table: "Areas",
                column: "PitchId",
                principalSchema: "hatch",
                principalTable: "Pitches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Areas_Pitches_PitchId",
                schema: "hatch",
                table: "Areas");

            migrationBuilder.DropIndex(
                name: "IX_Areas_PitchId",
                schema: "hatch",
                table: "Areas");

            migrationBuilder.DropColumn(
                name: "PitchId",
                schema: "hatch",
                table: "Areas");
        }
    }
}
