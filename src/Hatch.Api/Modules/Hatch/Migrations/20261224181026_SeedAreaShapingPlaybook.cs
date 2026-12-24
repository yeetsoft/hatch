using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// The stock shaping playbook: what an agent is told when it is handed a
    /// <c>shaping</c> issue, a request to draft one area's next levels above its
    /// goal, for a person to read.
    /// </summary>
    /// <remarks>
    /// <para>The row sits on <c>Breakdown</c> to the review column, measured as
    /// <c>Columns.AwaitingReview</c> measures it: the column left of the first
    /// terminal one, stepping back over any protected column, since a key may
    /// not move an issue into one. With no terminal column the last of the
    /// board's columns is the review column. Deferred columns are not part of
    /// the board and are left out of the count, as they are there. A shaping
    /// ends there because it ships nothing: its drafts are written by the time
    /// it reaches review.</para>
    ///
    /// <para>It changes no code. <c>DeniedTools</c> is the brainstorm row's.
    /// <c>Model</c> is <c>opus</c> and <c>Effort</c> <c>high</c>: saying what a
    /// product should be next is judgement, for one area at a time. The insert is
    /// guarded by <see cref="EfHatchPlaybook.Covers"/> spelled in SQL - a row
    /// already covering <c>shaping</c> on that move, because its <c>Types</c> is
    /// empty or lists it, means nothing is seeded on top of it - and
    /// <see cref="Down"/> removes only a row still saying <see cref="Stock"/>; an
    /// edited one is somebody's wording. The prompt is a literal here and not a
    /// reference: a migration is frozen text.</para>
    /// </remarks>
    public partial class SeedAreaShapingPlaybook : Migration
    {
        /// <summary>The prompt as it is seeded, and so as an unedited row still is.</summary>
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

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollar-quoted, because the prompt is prose and prose has
            // apostrophes in it.
            migrationBuilder.Sql(
                $$"""
                WITH board AS (
                    SELECT "Id", "IsTerminal", "IsProtected", ROW_NUMBER() OVER (ORDER BY "SortOrder", "Id") AS n
                      FROM hatch."Statuses"
                     WHERE NOT "IsDeferred"
                ),
                last_stop AS (
                    SELECT COALESCE((SELECT MIN(n) FROM board WHERE "IsTerminal") - 1, (SELECT MAX(n) FROM board)) AS n
                ),
                review AS (
                    SELECT b."Id"
                      FROM board b
                     WHERE b.n = (SELECT MAX(x.n) FROM board x WHERE x.n <= (SELECT n FROM last_stop) AND NOT x."IsProtected")
                )
                INSERT INTO hatch."Playbooks"
                    ("FromStatusId", "ToStatusId", "Types", "Shape", "Prompt", "DefaultPrompt", "Model", "Effort", "DeniedTools", "CreatedAt", "UpdatedAt")
                SELECT f."Id", r."Id", 'shaping', 'any', NULL, $prompt${{Stock}}$prompt$, 'opus', 'high',
                       '["Edit","Write","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]'::jsonb,
                       now(), now()
                  FROM hatch."Statuses" f, review r
                 WHERE f."Name" = 'Breakdown' AND f."Id" <> r."Id"
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" p
                     WHERE p."FromStatusId" = f."Id" AND p."ToStatusId" = r."Id"
                       AND (p."Types" = '' OR 'shaping' = ANY(string_to_array(p."Types", ','))));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mirror of the guard: only a shaping row from Breakdown still
            // saying exactly what this migration wrote goes. An edited one is
            // somebody's wording.
            migrationBuilder.Sql(
                $$"""
                DELETE FROM hatch."Playbooks" p
                 USING hatch."Statuses" f
                 WHERE f."Name" = 'Breakdown'
                   AND p."FromStatusId" = f."Id"
                   AND p."Types" = 'shaping'
                   AND p."DefaultPrompt" = $prompt${{Stock}}$prompt$;
                """);
        }
    }
}
