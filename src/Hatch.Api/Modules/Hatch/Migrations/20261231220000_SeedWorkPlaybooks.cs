using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// The rows a <c>work</c> ticket needs that no board has yet: the breakdown row, which
    /// lets a session choose between building the ticket in one go and filing smaller work
    /// tickets under it, and, on a board whose rows were narrowed by a person, a copy of
    /// each row that builds or works a story, so a work ticket is built and worked in
    /// review as a story is.
    /// </summary>
    /// <remarks>
    /// <para><b>The breakdown row</b> runs from <c>Breakdown</c> to <c>Backlog</c>, types
    /// <c>work</c>, shape <c>any</c>, with its text in <c>DefaultPrompt</c> and a null
    /// <c>Prompt</c>. It takes its model and effort from the row naming <c>story</c> on that
    /// move, and seeds nothing where there is none: deleting a row is how a person takes a
    /// column back. It is guarded by a row already covering <c>work</c> on that move, with
    /// the special rows left out as <see cref="Dispatch.Match"/> leaves them out, since
    /// <see cref="SeedDesignPlaybook"/> put a typeless <c>Designs</c> row on the same move
    /// and counting it would seed nothing.</para>
    ///
    /// <para><b>The copies</b>: for each row naming <c>story</c> on a move out of the column
    /// that feeds implementation, or out of any column right of it, a copy with types
    /// <c>work</c> where no row covers work. The columns are measured as
    /// <see cref="Columns"/> measures them: the implementation column is the ticked one, else
    /// the one left of review, and review is the column left of the first terminal one,
    /// stepping back over a protected one. A row covers work for a project when it names
    /// that project or none. <c>leaf</c> and <c>parent</c> are checked apart, because
    /// <see cref="EfHatchPlaybook.Specificity"/> ranks a type above a shape: a copied build
    /// row of shape <c>any</c> would beat the closing check, and a work ticket with children
    /// would be built. A copy takes the shape that only it covers, or <c>any</c> where
    /// neither is covered, and never wider than its source. Where two story rows give one
    /// copy, the lowest id wins, as <see cref="Dispatch.Match"/> breaks a tie.</para>
    ///
    /// <para><see cref="Down"/> removes the breakdown row while it still says
    /// <see cref="Stock"/> with no <c>Prompt</c>, and a copy while it still matches a story
    /// row on the same move in every copied column. An edited row is somebody's wording.
    /// The prompt is a literal here and not a reference: a migration is frozen text.</para>
    /// </remarks>
    [SafeForOldBuilds(
        "Adds rows the old build reads as ordinary playbook rows, and the types they name are ones it already " +
        "knows. The RENAME the check reads is the word rename inside the prompt text, not a statement.")]
    public partial class SeedWorkPlaybooks : Migration
    {
        /// <summary>The breakdown prompt as it is seeded, and so as an unedited row still is.</summary>
        public const string Stock = """
            You are turning a captured idea into a work ticket that can be picked up cold, and
            deciding for yourself whether it is built in one go or broken into smaller work
            tickets. No person chooses for you.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Where the prompt shows that the description has changed, or that a person edited
              the Specification, revise the Specification to fit the description as it now
              reads. Keep a person's own edits to it.
            - Where the Specification carries a `## Design` section, a design session wrote it
              before you. Keep it word for word and work from it. Give each child the part of the
              design it is for, and the links to its pictures, `![name](/api/images/<id>)`, in the
              child's own Specification. Do not redraw what it drew.
            - Where the prompt lists its children, revise them and file no second set. Leave a
              finished child, one in a terminal column or the column that merges, as it is.
              Rewrite the Specification of an unfinished child the change touches, keeping any
              edit a person made to it. File what is now missing, and whatever is needed to put
              right work that has landed, as new children. Where an unfinished child is no
              longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
              two choices, shelve it or keep it. Move no child to a terminal or deferred column.
            - Say who it is for and what they get, in one sentence, concrete enough that
              somebody could disagree with it - and make that sentence the first line of
              the Specification. Leave the description as the person wrote it.
            - Keep to the title's level, which the prompt names. At `rewrite`, or where the
              prompt says the board made the title up, give it a title of a handful of words,
              the thing itself and not a coined name for it. At `tidy`, fix its spelling,
              grammar and length and leave it recognisably as written. At `locked`, leave it.
              Where the prompt names no level, read `titleLevel` and `titleStandIn` on
              `hatch api GET /api/issues/<KEY>`.
            - Choose first, before you write anything else, by asking one question: is this well
              defined and tightly scoped enough to build in one go? One go is the default. It is
              ready when one session can carry and test it, five acceptance criteria or fewer say
              it is done, and no open question would change what is built. Break it down only
              along a real seam, into pieces that can each land alone. Never one piece per
              criterion, and never a single child: one child alone is no breakdown.
            - Built in one go: write at most five acceptance criteria into the Specification,
              each a fact a user could observe about the finished system, or one technical
              criterion where the ticket is a fix or a change on the inside, with how to
              reproduce it where it is a bug. Technical detail is not a criterion. Name the files
              and the pattern to copy, by path, where you found them, so the next session does not
              search twice. File nothing under it.
            - Broken down: the Specification is a short summary, the acceptance criteria for the
              whole, the decisions taken and the order. The plan goes on the children, not into
              the Specification. File each child with `POST /api/issues`, `"type": "work"` and
              `parentKey` set to this ticket, and open its Specification with one sentence saying
              who gets what. A child need not be ready to build: it comes back through this same
              row on its own turn and is asked the same question.
            - Where a child goes, set by `statusId` on `POST /api/issues`. A child that is ready
              to build goes to the column this ticket is going to, which the end of the prompt
              names. A child that is not ready goes to the column this ticket stands in, which
              `hatch api GET /api/issues/<KEY>` gives as its `statusId`. Without a `statusId`, a
              key's ticket lands in the column where agents file, and skips its breakdown.
            - Give every child a category, `category` on the same call: `bug` where it puts
              right something that is wrong, `feature` where it adds something, `none` only where
              neither is true.
            - Where the prompt says this project lets a session pick, give each child you file a
              planning pick: `planningModel` on the `POST /api/issues` that files it, or
              `hatch pick <key> --planning <model>` on one already filed. Say why in one line of
              its Specification. `sonnet` with `planningEffort` `medium`
              (`--planning sonnet:medium`): trivial and already fully specified, such as a copy
              change, a rename or a flag that follows a pattern the Specification names.
              `sonnet`: clear and contained - one area of the code, a pattern to copy, no open
              question. No pick for anything else: dispatch, permissions, migrations, money,
              security, several areas at once or an open question. Never pick `haiku` or
              `fable` for planning. Where the prompt does not say so, or a pick is refused,
              file without one and carry on.
            - Give a coding pick to a child that is ready to build, and to no other. A key can
              lower a pick and never raise it, so an early guess on a child that is not ready
              would stick. Where the prompt says this project lets a session pick, and the code is
              not hard, set it with `codingModel` on the `POST /api/issues` that files the child,
              or `hatch pick <key> --coding <model>`, and say why in one line of its
              Specification. `haiku`: the child names every file and what changes in it, the
              change is mechanical and the tests are named. `sonnet`: the ordinary case. Add an
              effort (`<model>:<effort>`) only where the case is plainly small. A hard child gets
              no pick, and its Specification says it needs `opus` or more, for a person to raise.
              Never pick `fable`. Where the prompt does not say so, or a pick is refused, file
              without one and carry on.
            - Leave no question for a later session. Never write into a Specification that it
              should ask. Where the answer would change what gets built, ask now with `hatch ask`
              and stop. Where it would not, such as a fact to look up, a file or a sign-in this
              runner lacks, or a check on a device, plan the rest to land without it and file that
              part as its own work ticket: beside this ticket, with the same parent, where it is
              built in one go, and under it where it is broken down. Where only a person can do
              it, file it with `"humanWork":"human"` and a `humanNote` that says what to do.
            - Where this ticket has no parent, search the Dream Board for dreams that bear on it -
              `hatch api GET /api/dreams?q=<words from the title and the brief>`
              lists them best first, any word matching. Read the ones that do bear on it
              and fold what they ask for into the brief, quoting them. Record which you
              drew on with `hatch api PUT /api/issues/<KEY>/dreams
              '{"dreamIds":[...]}'`. An empty answer costs one call; say
              *no dream bore on this* in the Specification and move on.
            - Sequence the children. Anything that has to wait for a date or an event gets a
              readyAt; anything owed gets a dueAt. A note in a description saying "not until
              March" is a note nobody will see in March. Work that has to land in order says so
              with `hatch depends <waiting> <waited-on>`, one call per edge: filing children in
              order is not saying they are ordered.

            Research the repository as much as the criteria need to be accurate. Write no
            implementation code; that is a later increment's job.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollar-quoted, because the prompt is prose and prose has apostrophes in it.
            migrationBuilder.Sql(
                $$"""
                INSERT INTO hatch."Playbooks"
                    ("FromStatusId", "ToStatusId", "Types", "Shape", "Prompt", "DefaultPrompt", "Model", "Effort", "CreatedAt", "UpdatedAt")
                SELECT f."Id", t."Id", 'work', 'any', NULL, $prompt${{Stock}}$prompt$, s."Model", s."Effort", now(), now()
                  FROM hatch."Statuses" f
                  JOIN hatch."Statuses" t ON t."Name" = 'Backlog' AND t."Id" <> f."Id"
                 CROSS JOIN LATERAL (
                    SELECT q."Model", q."Effort"
                      FROM hatch."Playbooks" q
                     WHERE q."FromStatusId" = f."Id" AND q."ToStatusId" = t."Id"
                       AND NOT (q."AnswersQuestions" OR q."WorksOutChanges" OR q."ShapesAmbition" OR q."Designs")
                       AND 'story' = ANY(string_to_array(q."Types", ','))
                     ORDER BY (q."ProjectId" IS NOT NULL), q."Id"
                     LIMIT 1) s
                 WHERE f."Name" = 'Breakdown'
                   AND NOT EXISTS (
                    SELECT 1 FROM hatch."Playbooks" c
                     WHERE c."FromStatusId" = f."Id" AND c."ToStatusId" = t."Id"
                       AND NOT (c."AnswersQuestions" OR c."WorksOutChanges" OR c."ShapesAmbition" OR c."Designs")
                       AND c."ProjectId" IS NULL
                       AND (c."Types" = '' OR 'work' = ANY(string_to_array(c."Types", ','))));
                """);

            migrationBuilder.Sql(
                """
                WITH board AS (
                    SELECT "Id", "IsTerminal", "IsProtected", "IsImplementation", ROW_NUMBER() OVER (ORDER BY "SortOrder", "Id") AS n
                      FROM hatch."Statuses"
                     WHERE NOT "IsDeferred"
                ),
                last_stop AS (
                    SELECT COALESCE((SELECT MIN(n) FROM board WHERE "IsTerminal") - 1, (SELECT MAX(n) FROM board)) AS n
                ),
                review AS (
                    SELECT (SELECT MAX(x.n) FROM board x WHERE x.n <= (SELECT n FROM last_stop) AND NOT x."IsProtected") AS n
                ),
                implementation AS (
                    SELECT COALESCE(
                        (SELECT MIN(n) FROM board WHERE "IsImplementation" AND NOT "IsTerminal"),
                        (SELECT n - 1 FROM review)) AS n
                ),
                feeds AS (
                    SELECT n - 1 AS n FROM implementation WHERE n > 1
                ),
                sources AS (
                    SELECT p."Id", p."FromStatusId", p."ToStatusId", p."ProjectId", p."Shape", p."Prompt", p."DefaultPrompt",
                           p."Model", p."LocalModel", p."Effort", p."Budget", p."BriefLimit", p."QuietLimitSeconds",
                           p."MaxRunSeconds", p."DeniedTools", p."IsCheck"
                      FROM hatch."Playbooks" p
                      JOIN board b ON b."Id" = p."FromStatusId"
                     WHERE b.n >= (SELECT n FROM feeds)
                       AND 'story' = ANY(string_to_array(p."Types", ','))
                       AND NOT (p."AnswersQuestions" OR p."WorksOutChanges" OR p."ShapesAmbition" OR p."Designs")
                ),
                needs AS (
                    SELECT s.*,
                           (s."Shape" IN ('any', 'leaf') AND NOT EXISTS (
                                SELECT 1 FROM hatch."Playbooks" c
                                 WHERE c."FromStatusId" = s."FromStatusId" AND c."ToStatusId" = s."ToStatusId"
                                   AND NOT (c."AnswersQuestions" OR c."WorksOutChanges" OR c."ShapesAmbition" OR c."Designs")
                                   AND (c."Types" = '' OR 'work' = ANY(string_to_array(c."Types", ',')))
                                   AND (c."ProjectId" IS NULL OR c."ProjectId" IS NOT DISTINCT FROM s."ProjectId")
                                   AND c."Shape" IN ('any', 'leaf'))) AS need_leaf,
                           (s."Shape" IN ('any', 'parent') AND NOT EXISTS (
                                SELECT 1 FROM hatch."Playbooks" c
                                 WHERE c."FromStatusId" = s."FromStatusId" AND c."ToStatusId" = s."ToStatusId"
                                   AND NOT (c."AnswersQuestions" OR c."WorksOutChanges" OR c."ShapesAmbition" OR c."Designs")
                                   AND (c."Types" = '' OR 'work' = ANY(string_to_array(c."Types", ',')))
                                   AND (c."ProjectId" IS NULL OR c."ProjectId" IS NOT DISTINCT FROM s."ProjectId")
                                   AND c."Shape" IN ('any', 'parent'))) AS need_parent
                      FROM sources s
                ),
                copies AS (
                    SELECT n.*,
                           CASE WHEN n.need_leaf AND n.need_parent THEN 'any' WHEN n.need_leaf THEN 'leaf' ELSE 'parent' END AS copy_shape
                      FROM needs n
                     WHERE n.need_leaf OR n.need_parent
                ),
                chosen AS (
                    SELECT DISTINCT ON ("FromStatusId", "ToStatusId", "ProjectId", copy_shape) *
                      FROM copies
                     ORDER BY "FromStatusId", "ToStatusId", "ProjectId", copy_shape, "Id"
                )
                INSERT INTO hatch."Playbooks"
                    ("FromStatusId", "ToStatusId", "ProjectId", "Types", "Shape", "Prompt", "DefaultPrompt", "Model", "LocalModel", "Effort",
                     "Budget", "BriefLimit", "QuietLimitSeconds", "MaxRunSeconds", "DeniedTools", "IsCheck", "CreatedAt", "UpdatedAt")
                SELECT "FromStatusId", "ToStatusId", "ProjectId", 'work', copy_shape, "Prompt", "DefaultPrompt", "Model", "LocalModel", "Effort",
                       "Budget", "BriefLimit", "QuietLimitSeconds", "MaxRunSeconds", "DeniedTools", "IsCheck", now(), now()
                  FROM chosen;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The mirror of the guards: the breakdown row only while it still says exactly
            // what this migration wrote, a copy only while it still matches a story row on
            // the same move in every column it copied. An edited row is somebody's wording.
            migrationBuilder.Sql(
                $$"""
                DELETE FROM hatch."Playbooks" p
                 USING hatch."Statuses" f, hatch."Statuses" t
                 WHERE f."Name" = 'Breakdown' AND t."Name" = 'Backlog'
                   AND p."FromStatusId" = f."Id" AND p."ToStatusId" = t."Id"
                   AND p."Types" = 'work'
                   AND p."Prompt" IS NULL
                   AND p."DefaultPrompt" = $prompt${{Stock}}$prompt$;
                """);

            migrationBuilder.Sql(
                """
                DELETE FROM hatch."Playbooks" p
                 WHERE p."Types" = 'work'
                   AND NOT (p."AnswersQuestions" OR p."WorksOutChanges" OR p."ShapesAmbition" OR p."Designs")
                   AND EXISTS (
                    SELECT 1 FROM hatch."Playbooks" s
                     WHERE s."FromStatusId" = p."FromStatusId" AND s."ToStatusId" = p."ToStatusId"
                       AND 'story' = ANY(string_to_array(s."Types", ','))
                       AND NOT (s."AnswersQuestions" OR s."WorksOutChanges" OR s."ShapesAmbition" OR s."Designs")
                       AND s."ProjectId" IS NOT DISTINCT FROM p."ProjectId"
                       AND s."Prompt" IS NOT DISTINCT FROM p."Prompt"
                       AND s."DefaultPrompt" IS NOT DISTINCT FROM p."DefaultPrompt"
                       AND s."Model" = p."Model"
                       AND s."LocalModel" IS NOT DISTINCT FROM p."LocalModel"
                       AND s."Effort" = p."Effort"
                       AND s."Budget" IS NOT DISTINCT FROM p."Budget"
                       AND s."BriefLimit" IS NOT DISTINCT FROM p."BriefLimit"
                       AND s."QuietLimitSeconds" IS NOT DISTINCT FROM p."QuietLimitSeconds"
                       AND s."MaxRunSeconds" IS NOT DISTINCT FROM p."MaxRunSeconds"
                       AND s."DeniedTools" IS NOT DISTINCT FROM p."DeniedTools"
                       AND s."IsCheck" = p."IsCheck");
                """);
        }
    }
}
