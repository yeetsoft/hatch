using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the stock shaping row to weigh the area's numbers, where it has any: the
    /// read now carries them, and the row says to name in the Specification the ones that
    /// changed a draft and never to treat a missing number as a low one.
    /// </summary>
    /// <remarks>
    /// <para>Like <see cref="RewordBrainstormRowToFilePitches"/> this guards and writes
    /// <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is byte-identical to the
    /// frozen old text has nobody's wording in it, a row with its own <c>Prompt</c> keeps it,
    /// and <c>UpdatedAt</c> is not touched. A <c>DefaultPrompt</c> a person edited by hand
    /// matches neither side and is left as written, and <see cref="Down"/> puts back only a
    /// row still saying the new text. The prompts are literals and not references: a
    /// migration is frozen text.</para>
    /// </remarks>
    public partial class RewordShapingRowToWeighTheNumbers : Migration
    {
        /// <summary>The row as it stands today: a frozen copy of <see cref="SeedAreaShapingPlaybook.Stock"/>.</summary>
        public const string Stock = """
            You are shaping one area of this ticket's project: drafting what its next levels should be, for
            a person to read. You write no code, you file nothing and you judge nothing.

            - Read this ticket's own comments and events first. A previous run may have been aborted
              partway; continue it rather than starting again, and if it ran to completion and only the
              status was left behind, say so and move it on.
            - Make one read: GET /api/issues/<KEY>/shaping, <KEY> being this ticket's own key. It answers
              area, the one you draft for, with its id, projectId, name, parentName, summary, note, level
              and goal; from, the level your drafts start above; capabilities, every one the area holds,
              lowest level first, each with its id, level, statement, howToTell, newest verdict and draft,
              true where a session placed it; levels, each level above from, with the name, meaning and
              proof that hold everywhere and, under ladder, what this project says of it; and events, what
              has happened to the area lately, newest first.
            - Then read as much of the repository as it takes to know what the area is today. The summary,
              the note and the capabilities say what people mean it to be; the code says what it does.
            - Draft the next two levels above from, or fewer where there is no honest case for more. Two
              to five capabilities a level. Never above 9.
            - Each draft has a short name, a statement, and a how-to-tell line another session could check.
            - Leave out what a level's ladder already lists as a standard capability. Raising the goal
              writes those.
            - Where the area already has drafts above from, work on those rather than beside them: change
              one, or remove it, instead of adding another that says nearly the same. Leave alone any whose
              words a person has changed. Where a draft's updatedAt is later than its createdAt, read
              GET /api/capabilities/<id>/events: a capability_edited or capability_named event by anyone
              but whoever added it marks its words as a person's.
            - Write a draft with POST /api/projects/<projectId>/capabilities, sending name, statement,
              howToTell, areaId and level. Change one with PATCH /api/capabilities/<id>, and remove one
              with DELETE /api/capabilities/<id>.
            - A refused write that says a level is within the area's goal means a person raised the goal
              meanwhile. Stop at that level and say so.
            - File no issue, ambition or pitch. Judge nothing: record no verdict. Change nothing at or
              below from.
            - Write this ticket's Specification, never its description: each draft and why, what was left
              out and why, and what the area would need from a person first.
            - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying how many drafts
              were written, then move this ticket to the column named at the end of this prompt.
            - Name no board, repository, domain or person: nothing said here may be true of only the
              installation this happens to run on.
            """;

        /// <summary>What it says now: the area's numbers are weighed where there are any.</summary>
        public const string Replaced = """
            You are shaping one area of this ticket's project: drafting what its next levels should be, for
            a person to read. You write no code, you file nothing and you judge nothing.

            - Read this ticket's own comments and events first. A previous run may have been aborted
              partway; continue it rather than starting again, and if it ran to completion and only the
              status was left behind, say so and move it on.
            - Make one read: GET /api/issues/<KEY>/shaping, <KEY> being this ticket's own key. It answers
              area, the one you draft for, with its id, projectId, name, parentName, summary, note, level
              and goal; from, the level your drafts start above; capabilities, every one the area holds,
              lowest level first, each with its id, level, statement, howToTell, newest verdict and draft,
              true where a session placed it; numbers, how the product is doing, each with its name,
              day, value, sevenDaysBefore and twentyEightDaysBefore, and empty where nobody has posted
              any; levels, each level above from, with the name, meaning and proof that hold everywhere
              and, under ladder, what this project says of it; and events, what has happened to the area
              lately, newest first.
            - Then read as much of the repository as it takes to know what the area is today. The summary,
              the note and the capabilities say what people mean it to be; the code says what it does.
            - Weigh the numbers where there are any: a name's value beside the ones seven and
              twenty-eight days before it says whether the product is growing, flat or falling. Where a
              number changed a draft, name it in the Specification with its value and day. A number that
              is missing, or has no earlier value, says nothing: never treat it as a low one.
            - Draft the next two levels above from, or fewer where there is no honest case for more. Two
              to five capabilities a level. Never above 9.
            - Each draft has a short name, a statement, and a how-to-tell line another session could check.
            - Leave out what a level's ladder already lists as a standard capability. Raising the goal
              writes those.
            - Where the area already has drafts above from, work on those rather than beside them: change
              one, or remove it, instead of adding another that says nearly the same. Leave alone any whose
              words a person has changed. Where a draft's updatedAt is later than its createdAt, read
              GET /api/capabilities/<id>/events: a capability_edited or capability_named event by anyone
              but whoever added it marks its words as a person's.
            - Write a draft with POST /api/projects/<projectId>/capabilities, sending name, statement,
              howToTell, areaId and level. Change one with PATCH /api/capabilities/<id>, and remove one
              with DELETE /api/capabilities/<id>.
            - A refused write that says a level is within the area's goal means a person raised the goal
              meanwhile. Stop at that level and say so.
            - File no issue, ambition or pitch. Judge nothing: record no verdict. Change nothing at or
              below from.
            - Write this ticket's Specification, never its description: each draft and why, what was left
              out and why, and what the area would need from a person first.
            - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying how many drafts
              were written, then move this ticket to the column named at the end of this prompt.
            - Name no board, repository, domain or person: nothing said here may be true of only the
              installation this happens to run on.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollar-quoted, because the prompt is prose and prose has
            // apostrophes in it. DefaultPrompt alone: a row's own Prompt is
            // somebody's wording, and learning a default is not an edit.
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
