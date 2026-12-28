﻿using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueActivityAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ActivityAt",
                schema: "hatch",
                table: "Issues",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            // Every issue starts at its last change. The column's default stamped the rows that were already
            // there with the time of this migration, which says nothing; this walks the ids ten thousand at a
            // time and commits after each range, so no lock is held on the table for longer than one range
            // takes (docs/migrations.md, "Rename a column"). A row the old build writes while this runs takes
            // the column's default, which is its own time, and the walk leaves a row that already agrees.
            // The statement runs outside a transaction, which is what lets it commit between ranges.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    lo bigint := 0;
                    top bigint;
                BEGIN
                    SELECT coalesce(max("Id"), 0) INTO top FROM hatch."Issues";
                    WHILE lo < top LOOP
                        UPDATE hatch."Issues" SET "ActivityAt" = "UpdatedAt"
                        WHERE "Id" > lo AND "Id" <= lo + 10000 AND "ActivityAt" <> "UpdatedAt";
                        COMMIT;
                        lo := lo + 10000;
                    END LOOP;
                END
                $$;
                """,
                suppressTransaction: true);

            migrationBuilder.CreateIndex(
                name: "IX_Issues_ActivityAt_Id",
                schema: "hatch",
                table: "Issues",
                columns: new[] { "ActivityAt", "Id" },
                descending: new bool[0])
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Issues_ActivityAt_Id",
                schema: "hatch",
                table: "Issues");

            migrationBuilder.DropColumn(
                name: "ActivityAt",
                schema: "hatch",
                table: "Issues");
        }
    }
}
