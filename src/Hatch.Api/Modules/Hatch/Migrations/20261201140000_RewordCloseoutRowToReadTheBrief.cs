using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the closeout row to read each child's brief.
    /// </summary>
    /// <remarks>
    /// <para>A session works from an issue's Specification where it has one and its
    /// description where it has none, and the stock rows call whichever it is the
    /// brief. One line changes: "each child - its description" reads "each child -
    /// its brief", and nothing else in the prompt does.</para>
    ///
    /// <para>Like <see cref="RewordReflectionRowToReadTheSpecification"/> this
    /// guards and writes <c>DefaultPrompt</c> alone: a row whose
    /// <c>DefaultPrompt</c> is byte-identical to <see cref="Stock"/> has nobody's
    /// wording in it, an edited row's <c>Prompt</c> is left alone, and
    /// <c>UpdatedAt</c> is not touched. <see cref="Replaced"/> is a second literal
    /// and not a <c>Replace</c> over <see cref="Stock"/>, so each text can be read
    /// as the prompt it is.</para>
    /// </remarks>
    public partial class RewordCloseoutRowToReadTheBrief : Migration
    {
        /// <summary>The whole closeout prompt as it stood before this, a frozen copy of <see cref="RewordLaterRowsForTheSummary.CloseoutReplaced"/>.</summary>
        public const string Stock = """
            Every child below is closed. This increment checks that what was done is what
            this issue asked for, and writes no implementation code.

            - Read the issue's own acceptance criteria, then each child - its description,
              its comments, and the pull request recorded on it (hatch show <key>, and
              hatch api GET /api/issues/<key> for the rest).
            - Check the criteria one at a time, naming the child and the commit or pull
              request that met each. A criterion that cannot be verified is one to say so
              about, not one to quietly count.
            - A gap becomes a new child task under this issue, filed with parentKey, not a
              fix made here - which puts the issue back to having an open child, so the
              next pass pulls the new task and the ceremony runs again when it lands.
              docs/hatch-planning.md has the shape.
            - Every criterion met: comment the verdict, opening with one sentence
              saying whether the ticket does what it asked, then each child, where to
              look and what was checked - and move the issue on. Only the operator
              decides that something shipped.
            """;

        /// <summary>What it says now: each child is read for its brief.</summary>
        public const string Replaced = """
            Every child below is closed. This increment checks that what was done is what
            this issue asked for, and writes no implementation code.

            - Read the issue's own acceptance criteria, then each child - its brief,
              its comments, and the pull request recorded on it (hatch show <key>, and
              hatch api GET /api/issues/<key> for the rest).
            - Check the criteria one at a time, naming the child and the commit or pull
              request that met each. A criterion that cannot be verified is one to say so
              about, not one to quietly count.
            - A gap becomes a new child task under this issue, filed with parentKey, not a
              fix made here - which puts the issue back to having an open child, so the
              next pass pulls the new task and the ceremony runs again when it lands.
              docs/hatch-planning.md has the shape.
            - Every criterion met: comment the verdict, opening with one sentence
              saying whether the ticket does what it asked, then each child, where to
              look and what was checked - and move the issue on. Only the operator
              decides that something shipped.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // DefaultPrompt alone: no row's own Prompt to disturb and no UpdatedAt
            // to bump - learning a default is not an edit.
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{Replaced}}$new$
                 WHERE "DefaultPrompt" = $old${{Stock}}$old$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{Stock}}$old$
                 WHERE "DefaultPrompt" = $new${{Replaced}}$new$;
                """);
        }
    }
}
