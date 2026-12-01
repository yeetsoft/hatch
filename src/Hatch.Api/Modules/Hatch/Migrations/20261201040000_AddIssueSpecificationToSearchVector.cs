using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Adds the Specification to an issue's stored search document, at the
    /// description's weight. Postgres cannot alter a stored generated column in
    /// place: it rewrites every issue row and builds the GIN index again, and
    /// writes to <c>Issues</c> wait while it does.
    /// </summary>
    public partial class AddIssueSpecificationToSearchVector : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "hatch",
                table: "Issues",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "setweight(to_tsvector('english', \"Title\"), 'A') || setweight(to_tsvector('english', \"Description\"), 'B') || setweight(to_tsvector('english', \"PreviousTitles\"), 'B') || setweight(to_tsvector('english', \"Specification\"), 'B')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldComputedColumnSql: "setweight(to_tsvector('english', \"Title\"), 'A') || setweight(to_tsvector('english', \"Description\"), 'B') || setweight(to_tsvector('english', \"PreviousTitles\"), 'B')",
                oldStored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<NpgsqlTsVector>(
                name: "SearchVector",
                schema: "hatch",
                table: "Issues",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "setweight(to_tsvector('english', \"Title\"), 'A') || setweight(to_tsvector('english', \"Description\"), 'B') || setweight(to_tsvector('english', \"PreviousTitles\"), 'B')",
                stored: true,
                oldClrType: typeof(NpgsqlTsVector),
                oldType: "tsvector",
                oldComputedColumnSql: "setweight(to_tsvector('english', \"Title\"), 'A') || setweight(to_tsvector('english', \"Description\"), 'B') || setweight(to_tsvector('english', \"PreviousTitles\"), 'B') || setweight(to_tsvector('english', \"Specification\"), 'B')",
                oldStored: true);
        }
    }
}
