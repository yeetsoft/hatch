using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the three stock rows that file a child under the ticket in hand to file a
    /// work ticket where that ticket is one, and a task where it is anything else.
    /// </summary>
    /// <remarks>
    /// Like <see cref="RewordPlanningRowsToLeaveNoQuestion"/> this guards and writes
    /// <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to the frozen old text has nobody's wording in it, an edited
    /// row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not touched. Each
    /// row is reworded and put back on its own.
    /// </remarks>
    public partial class RewordRowsToFileWorkUnderWork : Migration
    {
        /// <summary>The final-analysis row as it stands today: a frozen copy of <see cref="RewordPlanningRowsToLeaveNoQuestion.AnalysisReplaced"/>.</summary>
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
            - Leave no question for a later session. Never write into a Specification that it
              should ask. Where the answer would change what gets built, ask now with `hatch ask`
              and stop. Where it would not, such as a fact to look up, a file or a sign-in this
              runner lacks, or a check on a device, plan the rest to land without it and file that
              part as its own task: under this ticket where it is an epic or a story, and beside
              it, with the same parent, where it is a task or a bug. Where only a person can do it,
              file it with `"humanWork":"human"` and a `humanNote` that says what to do. A story
              given a task this way needs its code in a task too, since a ticket with children is
              not implemented by its own session.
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

        /// <summary>The final-analysis row, saying a work ticket is cut into work tickets.</summary>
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
            - Leave no question for a later session. Never write into a Specification that it
              should ask. Where the answer would change what gets built, ask now with `hatch ask`
              and stop. Where it would not, such as a fact to look up, a file or a sign-in this
              runner lacks, or a check on a device, plan the rest to land without it and file that
              part on its own. Where this ticket is a work ticket, the part is a work ticket,
              `"type":"work"`: under this one where it has children or you cut it, and beside it,
              with the same parent, where it is built whole. Otherwise it is a task: under this
              ticket where it is an epic or a story, and beside it, with the same parent, where it
              is a task or a bug. Where only a person can do it, file it with `"humanWork":"human"`
              and a `humanNote` that says what to do. A story or a work ticket given a child this
              way needs its code in a child too, since a ticket with children is not implemented
              by its own session.
            - Sharpen the acceptance criteria until each is clear, concise and specific. On
              a story they are user-observable phenomena, an ordinal outline with one
              behaviour to a line; on a task or a bug they are one unified technical
              criterion. A work ticket's criteria are a story's, or a task's where it has no
              children and is a fix or a change on the inside. Technical detail is not an
              acceptance criterion.
            - Decide whether to cut at all. The default is not to: a ticket that sits
              in one area of the code, or that one session can carry, is implemented
              whole, with the plan written on it (files by path, the pattern to copy,
              the shape of the tests). Cut only along a real seam: pieces in different
              areas of the code, or of different risk (needs the simulator vs. docs
              only), that can each be built, verified and merged on their own. Never one
              task per acceptance criterion. If two pieces edit the same file, they are
              one task. Tasks and bugs are never cut. A work ticket is cut into work
              tickets, each filed with `"type":"work"`: on one, read work ticket wherever
              this list says task for a piece.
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

        /// <summary>The closeout row as it stands today: a frozen copy of <see cref="RewordCloseoutRowToReadTheBrief.Replaced"/>.</summary>
        public const string CloseoutStock = """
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

        /// <summary>The closeout row, saying a gap under a work ticket is a work ticket.</summary>
        public const string CloseoutReplaced = """
            Every child below is closed. This increment checks that what was done is what
            this issue asked for, and writes no implementation code.

            - Read the issue's own acceptance criteria, then each child - its brief,
              its comments, and the pull request recorded on it (hatch show <key>, and
              hatch api GET /api/issues/<key> for the rest).
            - Check the criteria one at a time, naming the child and the commit or pull
              request that met each. A criterion that cannot be verified is one to say so
              about, not one to quietly count.
            - A gap becomes a new child under this issue, filed with parentKey, not a fix
              made here: a work ticket (`"type":"work"`) under a work ticket, and a task
              under anything else. That puts the issue back to having an open child, so the
              next pass pulls the new child and the ceremony runs again when it lands.
              docs/hatch-planning.md has the shape.
            - Every criterion met: comment the verdict, opening with one sentence
              saying whether the ticket does what it asked, then each child, where to
              look and what was checked - and move the issue on. Only the operator
              decides that something shipped.
            """;

        /// <summary>The build row as it stands today: a frozen copy of <see cref="RewordStockRowsForTheSpecification.ImplementationReplaced"/>.</summary>
        public const string BuildStock = """
            You are implementing a ticket that has already been analysed. The brief is what
            the prompt hands you, its acceptance criteria are the definition of done, and
            its child tasks are the plan.

            - Read what has already happened to it - its comments and its events - so that
              you continue the work rather than start it again. A previous run may have been
              aborted partway; if it ran to completion and only the status was left behind,
              say so and move it on.
            - If every child task already stands in a terminal or a deferred column, this
              ticket's work is already done, task by task: read each task's own comments
              and pull request, check this ticket's acceptance criteria one at a time
              against the trunk at the sha its tasks left it on, naming the task and the
              commit or pull request that met each. Comment the verdict, open the pull
              request if none of the tasks did or record the one that stands with
              `hatch pr`, and move this ticket on. A gap becomes a new task filed under
              this ticket, with parentKey, not a fix made here. Do not implement it
              again.
            - Start on the branch the prompt's "The branch" section names, and cut none of
              your own unless it tells you to: the runner has already put the tree on the
              issue's branch with the trunk merged in, or on the trunk with a name to cut,
              and that section overrides anything said here about where to branch from.
            - Work the child tasks in order, testing and committing along the way as it
              makes sense to. Read the pattern file the ticket names before writing the
              thing it patterns.
            - Build with make (make build, make test-api, make test-web), never a bare
              dotnet - the npm step needs the shell profile. No hardcoded domains,
              addresses, hostnames or people anywhere, including in comments.
            - Green before pushed: lint, build, tests. A change to a screen is rendered in
              the prescribed headless driver (docs/browser-testing.md) and what was seen
              goes on the ticket; never claim a screen works from the build alone. Work
              that is not green still leaves this machine - a branch nobody else can see
              is work the next runner starts again from nothing.
              - If the checks cannot run here at all (a toolchain this machine lacks),
                push, open the pull request as usual, and say on the ticket which check
                was not run and why. The pull request's own checks are the gate.
              - If something is red and you cannot fix it, commit what you have, push it,
                comment what is red, what you tried and where you would look next, and
                stop, leaving the ticket where it is. Never put a branch you know is red
                up for review.
            - Check the acceptance criteria one at a time and say which are met. A criterion
              you cannot verify is one to say out loud you cannot verify, not one to quietly
              count.
            - Commit and push, the subject in house style: an area, then what changed, as a
              sentence. If there is no code change, make no commit and push no branch: say
              what you found in a comment, then run `hatch pr <key> --none "<reason>"` so
              the board knows nothing is coming.
            - Comment the summary a reviewer needs, opening with one sentence saying
              what landed, then the branch, the sha, what changed, what to look at
              first, what did not land, and anything you are unsure about. If you
              opened a pull request, record it on the issue with hatch pr.
            - Move the child tasks you worked along with the issue. A task left standing in
              the column it started in reads as work nobody did.
            """;

        /// <summary>The build row, saying a gap under a work ticket is a work ticket.</summary>
        public const string BuildReplaced = """
            You are implementing a ticket that has already been analysed. The brief is what
            the prompt hands you, its acceptance criteria are the definition of done, and
            its child tasks are the plan.

            - Read what has already happened to it - its comments and its events - so that
              you continue the work rather than start it again. A previous run may have been
              aborted partway; if it ran to completion and only the status was left behind,
              say so and move it on.
            - If every child task already stands in a terminal or a deferred column, this
              ticket's work is already done, task by task: read each task's own comments
              and pull request, check this ticket's acceptance criteria one at a time
              against the trunk at the sha its tasks left it on, naming the task and the
              commit or pull request that met each. Comment the verdict, open the pull
              request if none of the tasks did or record the one that stands with
              `hatch pr`, and move this ticket on. A gap becomes a new child filed under
              this ticket, with parentKey, not a fix made here: a work ticket
              (`"type":"work"`) under a work ticket, and a task under anything else. Do not
              implement it again.
            - Start on the branch the prompt's "The branch" section names, and cut none of
              your own unless it tells you to: the runner has already put the tree on the
              issue's branch with the trunk merged in, or on the trunk with a name to cut,
              and that section overrides anything said here about where to branch from.
            - Work the child tasks in order, testing and committing along the way as it
              makes sense to. Read the pattern file the ticket names before writing the
              thing it patterns.
            - Build with make (make build, make test-api, make test-web), never a bare
              dotnet - the npm step needs the shell profile. No hardcoded domains,
              addresses, hostnames or people anywhere, including in comments.
            - Green before pushed: lint, build, tests. A change to a screen is rendered in
              the prescribed headless driver (docs/browser-testing.md) and what was seen
              goes on the ticket; never claim a screen works from the build alone. Work
              that is not green still leaves this machine - a branch nobody else can see
              is work the next runner starts again from nothing.
              - If the checks cannot run here at all (a toolchain this machine lacks),
                push, open the pull request as usual, and say on the ticket which check
                was not run and why. The pull request's own checks are the gate.
              - If something is red and you cannot fix it, commit what you have, push it,
                comment what is red, what you tried and where you would look next, and
                stop, leaving the ticket where it is. Never put a branch you know is red
                up for review.
            - Check the acceptance criteria one at a time and say which are met. A criterion
              you cannot verify is one to say out loud you cannot verify, not one to quietly
              count.
            - Commit and push, the subject in house style: an area, then what changed, as a
              sentence. If there is no code change, make no commit and push no branch: say
              what you found in a comment, then run `hatch pr <key> --none "<reason>"` so
              the board knows nothing is coming.
            - Comment the summary a reviewer needs, opening with one sentence saying
              what landed, then the branch, the sha, what changed, what to look at
              first, what did not land, and anything you are unsure about. If you
              opened a pull request, record it on the issue with hatch pr.
            - Move the child tasks you worked along with the issue. A task left standing in
              the column it started in reads as work nobody did.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{AnalysisReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{AnalysisStock}}$old$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{CloseoutReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{CloseoutStock}}$old$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{BuildReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{BuildStock}}$old$;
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
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{CloseoutStock}}$old$
                 WHERE "DefaultPrompt" = $new${{CloseoutReplaced}}$new$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{BuildStock}}$old$
                 WHERE "DefaultPrompt" = $new${{BuildReplaced}}$new$;
                """);
        }
    }
}
