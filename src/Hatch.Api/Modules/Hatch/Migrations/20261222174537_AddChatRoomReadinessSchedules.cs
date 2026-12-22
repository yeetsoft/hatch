using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddChatRoomReadinessSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatRoomReadinessAreas",
                schema: "hatch",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    AreaId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomReadinessAreas", x => new { x.RoomId, x.AreaId });
                    table.ForeignKey(
                        name: "FK_ChatRoomReadinessAreas_Areas_AreaId",
                        column: x => x.AreaId,
                        principalSchema: "hatch",
                        principalTable: "Areas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatRoomReadinessAreas_ChatRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "hatch",
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChatRoomReadinessPosts",
                schema: "hatch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReadSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ComposedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomReadinessPosts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatRoomReadinessPosts_ChatRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "hatch",
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatRoomReadinessPosts_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "hatch",
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChatRoomReadinessSchedules",
                schema: "hatch",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    Every = table.Column<int>(type: "integer", nullable: false),
                    Weekday = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WrittenFor = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    SetBy = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    SetAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextPostAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomReadinessSchedules", x => x.RoomId);
                    table.CheckConstraint("CK_ChatRoomReadinessSchedules_Every", "\"Every\" IN (1, 2, 4)");
                    table.ForeignKey(
                        name: "FK_ChatRoomReadinessSchedules_ChatRooms_RoomId",
                        column: x => x.RoomId,
                        principalSchema: "hatch",
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatRoomReadinessAreas_AreaId",
                schema: "hatch",
                table: "ChatRoomReadinessAreas",
                column: "AreaId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRoomReadinessPosts_ProjectId",
                schema: "hatch",
                table: "ChatRoomReadinessPosts",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRoomReadinessPosts_RoomId_ComposedAt",
                schema: "hatch",
                table: "ChatRoomReadinessPosts",
                columns: new[] { "RoomId", "ComposedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatRoomReadinessAreas",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "ChatRoomReadinessPosts",
                schema: "hatch");

            migrationBuilder.DropTable(
                name: "ChatRoomReadinessSchedules",
                schema: "hatch");
        }
    }
}
