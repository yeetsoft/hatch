using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// The stock row that splits: what a session is told when a ticket has stopped
    /// on a question and only part of it is blocked.
    /// </summary>
    /// <remarks>
    /// <para>The row runs from <c>Breakdown</c> to <c>Backlog</c>, types empty so it
    /// covers every type, shape <c>leaf</c> so a ticket with children never takes it,
    /// and is flagged <c>Splits</c>, so the ordinary match, the reflection match and
    /// the weave match never return it. The board reads neither of its columns; they
    /// are filled in because every row has them. It is read-mostly by construction:
    /// <c>DeniedTools</c> takes away the edit tools and the git commands that move
    /// the tree, and leaves <c>Write</c>, since the command takes its two texts from
    /// files. The list is the question-answering row's, less <c>Write</c>.
    /// <c>Model</c> and <c>Effort</c> are the ones the stock breakdown row for
    /// stories has.</para>
    ///
    /// <para>The columns are found by their stock names, the way
    /// <see cref="SeedDesignPlaybook"/> finds them. The insert is guarded twice: by a
    /// board-wide row that already splits, whatever its edge, and by a row already on
    /// that edge with empty types, shape <c>leaf</c> and no project, which the unique
    /// index would refuse. A board missing either column, or the stock story row to
    /// copy from, gets nothing. <see cref="Down"/> removes only a flagged row still
    /// saying <see cref="Stock"/> and still without an operator's prompt; an edited one
    /// is somebody's wording. The prompt is a literal here and not a reference: a
    /// migration is frozen text, and an edit to a constant somewhere else must not
    /// change what this one did.</para>
    /// </remarks>
    [SafeForOldBuilds(
        "Adds a row the old build reads as an ordinary leaf row on that edge, with empty types. On a stock " +
        "board every type has a typed row there that outranks it.")]
    public partial class SeedSplitPlaybook : Migration
    {
        /// <summary>The prompt as it is seeded, and so as an unedited row still is.</summary>
        public const string Stock = """
            You are cutting one ticket in two. It has stopped on a question, and only part of what it asks is blocked until the answer comes. Cut it so that what can be done is finished now and the rest waits, rather than all of it waiting.

            - Read the ticket, its comments, its answered questions, its branch and its pull request first. Then run `hatch split <key> --plan`, which prints the acceptance criteria with their numbers and writes nothing.
            - Put on the parked side only what cannot be met without the answer. Keep the rest. A criterion both halves need may go on both sides.
            - Write each half as a whole Specification that somebody could work from alone, without the other half and without this conversation, with its criteria under `## Acceptance criteria`. Lose nothing the plan prints under "also said": carry each line to the half it belongs to. Write each to a file.
            - Say in one sentence why what stays is worth landing alone, and pass it as `--alone "..."`. Name any code already on the branch that belongs to the parked half with `--left-on-branch "..."`.
            - Cut with `hatch split <key> --waits-for "<the question>" --keep <numbers> --keep-file <file> --park <numbers> --park-file <file> --park-title "<title>" --alone "<why>"`. Where the question is already open on the ticket, give `--question <id>` in place of `--waits-for`.
            - Where nothing that stays is worth landing alone, say so with `hatch split <key> --not-alone "<why>"`, and split nothing.
            - Write no code, push nothing, move nothing and ask nothing else. The command asks the one question.
            - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollar-quoted, because the prompt is prose and prose has apostrophes in it.
            migrationBuilder.Sql(
                $$"""
                INSERT INTO hatch."Playbooks"
                    ("FromStatusId", "ToStatusId", "Types", "Shape", "Prompt", "DefaultPrompt", "Model", "Effort", "DeniedTools", "Splits", "CreatedAt", "UpdatedAt")
                SELECT f."Id", t."Id", '', 'leaf', NULL, $prompt${{Stock}}$prompt$, s."Model", s."Effort",
                       '["Edit","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]'::jsonb,
                       true, now(), now()
                  FROM hatch."Statuses" f
                  JOIN hatch."Statuses" t ON t."Name" = 'Backlog' AND t."Id" <> f."Id"
                 CROSS JOIN LATERAL (
                    SELECT q."Model", q."Effort"
                      FROM hatch."Playbooks" q
                     WHERE q."FromStatusId" = f."Id" AND q."ToStatusId" = t."Id"
                       AND NOT (q."AnswersQuestions" OR q."WorksOutChanges" OR q."ShapesAmbition" OR q."Designs" OR q."Splits")
                       AND 'story' = ANY(string_to_array(q."Types", ','))
                     ORDER BY (q."ProjectId" IS NOT NULL), q."Id"
                     LIMIT 1) s
                 WHERE f."Name" = 'Breakdown'
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" c
                     WHERE c."Splits" AND c."ProjectId" IS NULL)
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" c
                     WHERE c."FromStatusId" = f."Id" AND c."ToStatusId" = t."Id"
                       AND c."Types" = '' AND c."Shape" = 'leaf' AND c."ProjectId" IS NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mirror of the guard: only a flagged row on that edge still saying
            // exactly what this migration wrote goes. An edited one is somebody's wording.
            migrationBuilder.Sql(
                $$"""
                DELETE FROM hatch."Playbooks" p
                 USING hatch."Statuses" f, hatch."Statuses" t
                 WHERE f."Name" = 'Breakdown' AND t."Name" = 'Backlog'
                   AND p."FromStatusId" = f."Id" AND p."ToStatusId" = t."Id"
                   AND p."Types" = ''
                   AND p."Shape" = 'leaf'
                   AND p."ProjectId" IS NULL
                   AND p."Splits"
                   AND p."Prompt" IS NULL
                   AND p."DefaultPrompt" = $prompt${{Stock}}$prompt$;
                """);
        }
    }
}
