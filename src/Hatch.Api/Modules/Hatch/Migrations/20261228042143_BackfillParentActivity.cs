using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class BackfillParentActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every issue above another takes at least its activity time, as a save now keeps it. No model change:
            // only the rows. The ids are walked ten thousand at a time and each range committed, so no lock is held
            // for longer than one range takes (docs/migrations.md, "Rename a column"). Each range climbs from its
            // issues that have a parent to the top, only ever forward; UNION ends the climb on a parent cycle. A
            // row the old build writes behind the walk waits for the next change under that parent.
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
                        WITH RECURSIVE climb(id, at) AS (
                            SELECT "ParentId", "ActivityAt" FROM hatch."Issues"
                            WHERE "Id" > lo AND "Id" <= lo + 10000 AND "ParentId" IS NOT NULL
                          UNION
                            SELECT i."ParentId", c.at FROM climb AS c JOIN hatch."Issues" AS i ON i."Id" = c.id
                            WHERE i."ParentId" IS NOT NULL
                        )
                        UPDATE hatch."Issues" AS i SET "ActivityAt" = l.at
                        FROM (SELECT id, max(at) AS at FROM climb GROUP BY id) AS l
                        WHERE i."Id" = l.id AND i."ActivityAt" < l.at;
                        COMMIT;
                        lo := lo + 10000;
                    END LOOP;
                END
                $$;
                """,
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the times it moved are times that happened, and no build reads them as anything else.
        }
    }
}
