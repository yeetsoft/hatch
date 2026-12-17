using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// The stock brainstorm playbook: what an agent is told when it is handed a
    /// <c>brainstorm</c> issue, a request for a batch of new ideas filed as
    /// epics for a person to read and approve.
    /// </summary>
    /// <remarks>
    /// <para>The row sits on <c>Breakdown</c> to the review column, and ends
    /// there because a brainstorm is open only until it reaches review - its
    /// ideas are filed by then. The review column is measured as
    /// <c>Columns.AwaitingReview</c> measures it: the column left of the first
    /// terminal one, stepping back over any protected column, since a key may
    /// not move an issue into one. The reflection row's own measure stops at
    /// the column immediately left of the terminal one and so lands on a
    /// protected column on a board that has one; this one does not. With no
    /// terminal column the last of the board's columns is the review column.
    /// Deferred columns are not part of the board and are left out of the
    /// count, as they are there.</para>
    ///
    /// <para>It is read-only by construction, with the reflection row's
    /// <c>DeniedTools</c>: a brainstorm files ideas, it does not change code.
    /// <c>Model</c> and <c>Effort</c> are the stock epic-breakdown row's own.
    /// The insert is guarded by <see cref="EfHatchPlaybook.Covers"/> spelled in
    /// SQL - a row already covering <c>brainstorm</c> on that move, because its
    /// <c>Types</c> is empty or lists it, means nothing is seeded on top of
    /// it - and <see cref="Down"/> removes only a row still saying
    /// <see cref="Stock"/>; an edited one is somebody's wording. The prompt is a
    /// literal here and not a reference: a migration is frozen text.</para>
    /// </remarks>
    public partial class SeedBrainstormPlaybook : Migration
    {
        /// <summary>The prompt as it is seeded, and so as an unedited row still is.</summary>
        public const string Stock = """
            You are brainstorming new ideas for this ticket's project: top-level epics, filed
            for a person to read and approve. You write no code.

            - Read this ticket's own comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Read GET /api/issues/<KEY>/brainstorm, <KEY> being this ticket's own key. It
              answers in one read: brief, what to ask for; asked, how many ideas in all;
              filed, the keys this ticket has already filed; fileInto, the drafting column;
              openEpics, the project's top-level epics not yet finished or set aside; and
              decisions, the last three earlier brainstorms, each with the epics it filed and
              whether a person pre-approved each, marked it for design or moved it to a
              deferred column, with that person's latest comment on it.
            - Read what the project has shipped with hatch changelog --project <KEY>, here
              the letters of this ticket's key before the dash. Then read openEpics: an idea
              already there is not a new one.
            - Read the decisions as taste. An epic a person pre-approved or marked for design
              shows the kind of idea to bring more of; one moved to a deferred column, or
              answered with a comment, shows what to leave alone. Do not file again what a
              person set aside.
            - File asked minus filed new ideas, none if that is not above zero. Each is a
              top-level epic: POST /api/issues with type epic, this project's id, no
              parentKey, statusId set to fileInto's id, filedFromKey set to this ticket's key,
              a title of a handful of words, and a specification that opens with one short
              summary and says why the idea is worth doing. Set no pre-approval and no design
              mark: both are a person's to give.
            - Write this ticket's Specification, never its description: the keys filed, one
              line on each, and anything left out and why.
            - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying what
              was filed, then move this ticket to the column named at the end of this prompt.
            - Name no board, repository, domain or person: nothing said here may be true of
              only the installation this happens to run on.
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
                SELECT f."Id", r."Id", 'brainstorm', 'any', NULL, $prompt${{Stock}}$prompt$, 'fable', 'max',
                       '["Edit","Write","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]'::jsonb,
                       now(), now()
                  FROM hatch."Statuses" f, review r
                 WHERE f."Name" = 'Breakdown' AND f."Id" <> r."Id"
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" p
                     WHERE p."FromStatusId" = f."Id" AND p."ToStatusId" = r."Id"
                       AND (p."Types" = '' OR 'brainstorm' = ANY(string_to_array(p."Types", ','))));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mirror of the guard: only a brainstorm row from Breakdown still
            // saying exactly what this migration wrote goes. An edited one is
            // somebody's wording.
            migrationBuilder.Sql(
                $$"""
                DELETE FROM hatch."Playbooks" p
                 USING hatch."Statuses" f
                 WHERE f."Name" = 'Breakdown'
                   AND p."FromStatusId" = f."Id"
                   AND p."Types" = 'brainstorm'
                   AND p."DefaultPrompt" = $prompt${{Stock}}$prompt$;
                """);
        }
    }
}
