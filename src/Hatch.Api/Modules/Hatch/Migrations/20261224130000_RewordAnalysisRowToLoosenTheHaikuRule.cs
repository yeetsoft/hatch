using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Loosens the rule the final-analysis row gives for picking <c>haiku</c> as a
    /// coding model: the plan names every file and what changes in it, not every
    /// file and line range.
    /// </summary>
    /// <remarks>
    /// <para>A plan no longer carries line ranges, so a rule that asked for them
    /// could hardly ever be met. Only that phrase changes.</para>
    ///
    /// <para>Like <see cref="RewordStockRowsToMakePicks"/> this guards and writes
    /// <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to the frozen old text has nobody's wording in it, an edited
    /// row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not touched.</para>
    /// </remarks>
    public partial class RewordAnalysisRowToLoosenTheHaikuRule : Migration
    {
        /// <summary>The final-analysis row as it stands today: a frozen copy of <see cref="RewordStockRowsToMakePicks.AnalysisReplaced"/>.</summary>
        public const string AnalysisStock = """
            You are doing the final analysis of a ticket that has already been specified,
            and leaving it in a state where implementing it is mechanical.

            The next increment writes the code. Everything it would otherwise have to decide
            - what done means, which files change, which pattern to copy, what the tests are
            - is yours to settle now and to write onto the ticket, because a decision taken
            with the code half-written is taken under pressure to make the code already
            written correct.

            If this issue has children, the next thing that happens is not code - its
            first child is pulled on its own. This increment's job is then to be sure the
            children are the whole plan and are in the right order, filing or reordering
            them now if they are not.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Where the prompt shows that the description has changed, or that a person edited
              the Specification, revise the Specification to fit the description as it now
              reads. Keep a person's own edits to it.
            - Where the prompt lists its children, revise them and file no second set. Leave a
              finished child, one in a terminal column or the column that merges, as it is.
              Rewrite the Specification of an unfinished child the change touches, keeping any
              edit a person made to it. File what is now missing, and whatever is needed to put
              right work that has landed, as new children. Where an unfinished child is no
              longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
              two choices, shelve it or keep it. Move no child to a terminal or deferred column.
            - Research the repository until the plan is accurate rather than plausible. What
              the repository can answer, answer by reading the repository.
            - Sharpen the acceptance criteria until each is clear, concise and specific. On
              a story they are user-observable phenomena, an ordinal outline with one
              behaviour to a line; on a task or a bug they are one unified technical
              criterion. Technical detail is not an acceptance criterion.
            - Decide whether to cut at all. The default is not to: a ticket that sits
              in one area of the code, or that one session can carry, is implemented
              whole, with the plan written on it (files by path, the pattern to copy,
              the shape of the tests). Cut only along a real seam: pieces in different
              areas of the code, or of different risk (needs the simulator vs. docs
              only), that can each be built, verified and merged on their own. Never one
              task per acceptance criterion. If two pieces edit the same file, they are
              one task. Tasks and bugs are never cut.
            - When you cut, make as few tasks as the seams allow. Three or fewer is
              the norm, and more needs the reason written on the ticket. Each task is a
              session's worth of work, complete on its own. Tests, docs and style-guide
              updates go in the task they describe. When this ticket's tasks share one
              branch (`hatch one-pr`), the last task opens the one pull request;
              otherwise each task opens its own pull request and records it on itself
              with `hatch pr`. A closeout is never a task of its own. Create each with
              parentKey set to this ticket and move it into the column this ticket is
              leaving. Chain with depends only where the order is real.
            - Keep this ticket's own Specification a brief: what done means and why, not
              the plan. Where it has none yet, write one from its description, and leave the
              description as the person wrote it. The plan lives on the tasks it was cut
              into, or, where it needed none, is what is already written above. The summary
              at the top stays first and stays plain - sharpen what follows it, never write
              over it. Title each task cut from this ticket in one short line naming the
              change.
            - Once the plan is written, judge how hard the code is. A hard ticket gets no pick,
              and its Specification says it needs `opus` or more, for a person to raise.
              Otherwise, where the prompt says this project lets a session pick, set the coding
              pick with `hatch pick <key> --coding <model>` and say why in one line of the
              Specification. `haiku`: the plan names every file and line range, the change is
              mechanical and the tests are named. `sonnet`: the ordinary case. Add an effort
              (`<model>:<effort>`) only where the case is plainly small. Never pick `fable`.
              Where you cut tasks, set no pick on this ticket: each task gets its own when it
              is planned. Where the prompt does not say a session may pick, or a pick is
              refused, carry on without one.
            - Say what you checked and what you could not check. The reasoning belongs on
              the ticket, not in a session log nobody can read afterwards.

            Write no implementation code and make no commit in this increment. Nothing here
            changes the tree.
            """;

        /// <summary>What it says now: the plan names every file and what changes in it.</summary>
        public const string AnalysisReplaced = """
            You are doing the final analysis of a ticket that has already been specified,
            and leaving it in a state where implementing it is mechanical.

            The next increment writes the code. Everything it would otherwise have to decide
            - what done means, which files change, which pattern to copy, what the tests are
            - is yours to settle now and to write onto the ticket, because a decision taken
            with the code half-written is taken under pressure to make the code already
            written correct.

            If this issue has children, the next thing that happens is not code - its
            first child is pulled on its own. This increment's job is then to be sure the
            children are the whole plan and are in the right order, filing or reordering
            them now if they are not.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Where the prompt shows that the description has changed, or that a person edited
              the Specification, revise the Specification to fit the description as it now
              reads. Keep a person's own edits to it.
            - Where the prompt lists its children, revise them and file no second set. Leave a
              finished child, one in a terminal column or the column that merges, as it is.
              Rewrite the Specification of an unfinished child the change touches, keeping any
              edit a person made to it. File what is now missing, and whatever is needed to put
              right work that has landed, as new children. Where an unfinished child is no
              longer needed, ask on it with `hatch ask <child key>`, say what changed, and name
              two choices, shelve it or keep it. Move no child to a terminal or deferred column.
            - Research the repository until the plan is accurate rather than plausible. What
              the repository can answer, answer by reading the repository.
            - Sharpen the acceptance criteria until each is clear, concise and specific. On
              a story they are user-observable phenomena, an ordinal outline with one
              behaviour to a line; on a task or a bug they are one unified technical
              criterion. Technical detail is not an acceptance criterion.
            - Decide whether to cut at all. The default is not to: a ticket that sits
              in one area of the code, or that one session can carry, is implemented
              whole, with the plan written on it (files by path, the pattern to copy,
              the shape of the tests). Cut only along a real seam: pieces in different
              areas of the code, or of different risk (needs the simulator vs. docs
              only), that can each be built, verified and merged on their own. Never one
              task per acceptance criterion. If two pieces edit the same file, they are
              one task. Tasks and bugs are never cut.
            - When you cut, make as few tasks as the seams allow. Three or fewer is
              the norm, and more needs the reason written on the ticket. Each task is a
              session's worth of work, complete on its own. Tests, docs and style-guide
              updates go in the task they describe. When this ticket's tasks share one
              branch (`hatch one-pr`), the last task opens the one pull request;
              otherwise each task opens its own pull request and records it on itself
              with `hatch pr`. A closeout is never a task of its own. Create each with
              parentKey set to this ticket and move it into the column this ticket is
              leaving. Chain with depends only where the order is real.
            - Keep this ticket's own Specification a brief: what done means and why, not
              the plan. Where it has none yet, write one from its description, and leave the
              description as the person wrote it. The plan lives on the tasks it was cut
              into, or, where it needed none, is what is already written above. The summary
              at the top stays first and stays plain - sharpen what follows it, never write
              over it. Title each task cut from this ticket in one short line naming the
              change.
            - Once the plan is written, judge how hard the code is. A hard ticket gets no pick,
              and its Specification says it needs `opus` or more, for a person to raise.
              Otherwise, where the prompt says this project lets a session pick, set the coding
              pick with `hatch pick <key> --coding <model>` and say why in one line of the
              Specification. `haiku`: the plan names every file and what changes in it, the change is
              mechanical and the tests are named. `sonnet`: the ordinary case. Add an effort
              (`<model>:<effort>`) only where the case is plainly small. Never pick `fable`.
              Where you cut tasks, set no pick on this ticket: each task gets its own when it
              is planned. Where the prompt does not say a session may pick, or a pick is
              refused, carry on without one.
            - Say what you checked and what you could not check. The reasoning belongs on
              the ticket, not in a session log nobody can read afterwards.

            Write no implementation code and make no commit in this increment. Nothing here
            changes the tree.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One guarded statement, DefaultPrompt alone: no row's own Prompt to
            // disturb and no UpdatedAt to bump - learning a default is not an edit.
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{AnalysisReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{AnalysisStock}}$old$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{AnalysisStock}}$old$
                 WHERE "DefaultPrompt" = $new${{AnalysisReplaced}}$new$;
                """);
        }
    }
}
