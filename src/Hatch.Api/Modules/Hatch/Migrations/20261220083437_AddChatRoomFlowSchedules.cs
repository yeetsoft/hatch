using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatRoomFlowSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatRoomFlowSchedules",
                schema: "hatch",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    EveryHours = table.Column<int>(type: "integer", nullable: false),
                    StartsAt = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SetBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    SetAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextPostAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomFlowSchedules", x => x.RoomId);
                    table.CheckConstraint("CK_ChatRoomFlowSchedules_EveryHours", "\"EveryHours\" IN (1, 2, 3, 4, 6, 8, 12, 24)");
                    table.ForeignKey(
                        name: "FK_ChatRoomFlowSchedules_ChatRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "hatch",
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatRoomFlowSchedules",
                schema: "hatch");
        }
    }
}
