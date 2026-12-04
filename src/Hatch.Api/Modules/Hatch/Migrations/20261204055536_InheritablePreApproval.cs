using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <inheritdoc />
    public partial class InheritablePreApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "PreApproval",
                schema: "hatch",
                table: "Issues",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            // An own None used to be the only way to carry no level at all -
            // every row that held one meant inherit, not a real stop. The walk
            // now stops at a real None, so every row that meant the old
            // "nothing set" reads that way going forward: null, not 0.
            migrationBuilder.Sql("UPDATE hatch.\"Issues\" SET \"PreApproval\" = NULL WHERE \"PreApproval\" = 0");

            // The trail says the same thing in words: every pre_approval_changed
            // event written before this named inherit "none", and the board
            // health report rebuilds history from those payloads. One statement
            // per side, so a payload missing a side is never given one.
            migrationBuilder.Sql(
                "UPDATE hatch.\"IssueEvents\" SET \"Payload\" = jsonb_set(\"Payload\", ARRAY['from'], to_jsonb('inherit'::text)) " +
                "WHERE \"Kind\" = 'pre_approval_changed' AND \"Payload\"->>'from' = 'none'");
            migrationBuilder.Sql(
                "UPDATE hatch.\"IssueEvents\" SET \"Payload\" = jsonb_set(\"Payload\", ARRAY['to'], to_jsonb('inherit'::text)) " +
                "WHERE \"Kind\" = 'pre_approval_changed' AND \"Payload\"->>'to' = 'none'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE hatch.\"IssueEvents\" SET \"Payload\" = jsonb_set(\"Payload\", ARRAY['to'], to_jsonb('none'::text)) " +
                "WHERE \"Kind\" = 'pre_approval_changed' AND \"Payload\"->>'to' = 'inherit'");
            migrationBuilder.Sql(
                "UPDATE hatch.\"IssueEvents\" SET \"Payload\" = jsonb_set(\"Payload\", ARRAY['from'], to_jsonb('none'::text)) " +
                "WHERE \"Kind\" = 'pre_approval_changed' AND \"Payload\"->>'from' = 'inherit'");

            migrationBuilder.Sql("UPDATE hatch.\"Issues\" SET \"PreApproval\" = 0 WHERE \"PreApproval\" IS NULL");

            migrationBuilder.AlterColumn<int>(
                name: "PreApproval",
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
