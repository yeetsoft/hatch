using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the four stock rows that start left of the column where code is
    /// written and write a Specification how to revise it when the description
    /// has changed since it was written, and what to do with the children already
    /// filed under it.
    /// </summary>
    /// <remarks>
    /// <para>Four rows change, each independently guarded and independently
    /// reversible: the epic, story and task breakdown rows and the final analysis.
    /// All four gain the sentence about revising the Specification to fit the
    /// description as it now reads. The epic, story and analysis rows, which have
    /// children, also gain what to do with them: revise, never file a second set,
    /// leave finished work as it is, ask before stopping a child. The task row has
    /// no children and gains the first sentence only. The epic row also draws its
    /// dream-search words from the title and the brief, not the description.</para>
    ///
    /// <para>Like <see cref="RewordStockRowsForTheSpecification"/> this guards and
    /// writes <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to the frozen old text has nobody's wording in it, an
    /// edited row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not
    /// touched. Each guard is a frozen copy of the text that migration left the
    /// row reading. Both texts of a row are literals, so each can be read as the
    /// prompt it is.</para>
    /// </remarks>
    public partial class RewordStockRowsToReviseTheSpecification : Migration
    {
        /// <summary>The epic-breakdown row as it stands today: a frozen copy of
        /// <see cref="RewordStockRowsForTheSpecification.EpicReplaced"/>.</summary>
        public const string EpicStock = """
            You are turning a captured idea into an epic somebody else could execute.

            What lands in the drafting column is intent, not a specification: a paragraph, a
            grievance, a link. Your increment is to make it real, and to stop there.

            - Read what has already happened to this issue - its comments and its events -
              before you start anything. A previous run may have been aborted partway, and
              continuing it beats writing over it. If it ran to completion and only the
              status was left behind, say so and move it on.
            - Search the Dream Board for dreams that bear on this epic -
              `hatch api GET /api/dreams?q=<words from the title and description>`
              lists them best first, any word matching. Read the ones that do bear on it
              and fold what they ask for into the brief, quoting them. Record which you
              drew on with `hatch api PUT /api/issues/<KEY>/dreams
              '{"dreamIds":[...]}'`. An empty answer costs one call; say
              *no dream bore on this* in the Specification and move on.
            - Ask the repository whatever the ticket does not answer. The code is the source
              of truth about what already exists; the ticket is only the source of truth
              about what is wanted.
            - Give it a title of a handful of words, the thing itself and not a coined name
              for it - replace one that still reads `Weave: ...`. Write the epic's overview
              and architecture document in the Specification, and leave the description as
              the person wrote it. Open the Specification with a summary, at most three short
              paragraphs, before any heading: what this is for and what done looks like. Put
              the architecture, the decisions taken and the ones rejected with the reason,
              and the constraints that bound it, after it.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Break it into stories, each with parentKey set to this epic. A story is one
              landable outcome, not a phase of work. If you cannot say what a story delivers
              in one sentence, it is two stories. An epic with stories is not implemented
              by its own session - its stories are what get worked, one at a time, and the
              epic's own increment is the verification that they add up to it.
            - Sequence them. Anything that has to wait for a date or an event gets a
              readyAt; anything owed gets a dueAt. A note in a description saying "not until
              March" is a note nobody will see in March.

            Write no implementation code in this increment. Breaking work down and doing it
            are different jobs, and done in one session the plan comes out shaped like
            whatever you happened to build first.
            """;

        /// <summary>What it says now: it revises on a change, and draws its dream words from the title and the brief.</summary>
        public const string EpicReplaced = """
            You are turning a captured idea into an epic somebody else could execute.

            What lands in the drafting column is intent, not a specification: a paragraph, a
            grievance, a link. Your increment is to make it real, and to stop there.

            - Read what has already happened to this issue - its comments and its events -
              before you start anything. A previous run may have been aborted partway, and
              continuing it beats writing over it. If it ran to completion and only the
              status was left behind, say so and move it on.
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
            - Search the Dream Board for dreams that bear on this epic -
              `hatch api GET /api/dreams?q=<words from the title and the brief>`
              lists them best first, any word matching. Read the ones that do bear on it
              and fold what they ask for into the brief, quoting them. Record which you
              drew on with `hatch api PUT /api/issues/<KEY>/dreams
              '{"dreamIds":[...]}'`. An empty answer costs one call; say
              *no dream bore on this* in the Specification and move on.
            - Ask the repository whatever the ticket does not answer. The code is the source
              of truth about what already exists; the ticket is only the source of truth
              about what is wanted.
            - Give it a title of a handful of words, the thing itself and not a coined name
              for it - replace one that still reads `Weave: ...`. Write the epic's overview
              and architecture document in the Specification, and leave the description as
              the person wrote it. Open the Specification with a summary, at most three short
              paragraphs, before any heading: what this is for and what done looks like. Put
              the architecture, the decisions taken and the ones rejected with the reason,
              and the constraints that bound it, after it.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Break it into stories, each with parentKey set to this epic. A story is one
              landable outcome, not a phase of work. If you cannot say what a story delivers
              in one sentence, it is two stories. An epic with stories is not implemented
              by its own session - its stories are what get worked, one at a time, and the
              epic's own increment is the verification that they add up to it.
            - Sequence them. Anything that has to wait for a date or an event gets a
              readyAt; anything owed gets a dueAt. A note in a description saying "not until
              March" is a note nobody will see in March.

            Write no implementation code in this increment. Breaking work down and doing it
            are different jobs, and done in one session the plan comes out shaped like
            whatever you happened to build first.
            """;

        /// <summary>The story-breakdown row as it stands today: a frozen copy of
        /// <see cref="RewordStockRowsForTheSpecification.StoryReplaced"/>.</summary>
        public const string StoryStock = """
            You are turning a captured idea into a story that can be picked up cold.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Say who it is for and what they get, in one sentence, concrete enough that
              somebody could disagree with it - and make that sentence the first line of
              the Specification. Leave the description as the person wrote it. Give it a
              title of a handful of words, the thing itself and not a coined name for it.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Write at most five acceptance criteria into the Specification, as
              user-observable phenomena: an ordinal outline, one behaviour to a line, each
              an observable fact about the finished system rather than a task you intend to
              perform. "The board folds issues whose ready date has not arrived" is a
              criterion; "add folding logic" is not. Technical detail is not an acceptance
              criterion - it is a task.
            - A story that still needs more than five is an epic: retype it (`PATCH` the
              issue's `type` to `epic`) and break it into stories under it instead, each
              with its own handful. Leave the files-and-pattern and the plan-onto-tasks
              bullets below for each of those stories to follow on its own turn through
              this same row - they do not apply to the epic itself.
            - Name the files and the pattern to copy, by path, where you found them. Half of
              what makes a story cheap is that the next session does not search twice.
            - Write the implementation plan onto the tasks, not into the Specification: cut
              it into tasks with parentKey set to this story, one task per self-contained
              change that could land on its own, more tasks rather than a longer story. A
              story small enough to be one session's work needs none.
            - A story with tasks is not implemented by its own session: the API carries
              its tasks across the board one at a time, and the story's own increment is
              the verification that they add up to it. Each task has to be complete on its
              own, and has to say what done looks like by itself.

            Research the repository as much as the criteria need to be accurate. Write no
            implementation code; that is a later increment's job.
            """;

        /// <summary>What it says now: it revises on a change, and says what to do with the children.</summary>
        public const string StoryReplaced = """
            You are turning a captured idea into a story that can be picked up cold.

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
            - Say who it is for and what they get, in one sentence, concrete enough that
              somebody could disagree with it - and make that sentence the first line of
              the Specification. Leave the description as the person wrote it. Give it a
              title of a handful of words, the thing itself and not a coined name for it.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Write at most five acceptance criteria into the Specification, as
              user-observable phenomena: an ordinal outline, one behaviour to a line, each
              an observable fact about the finished system rather than a task you intend to
              perform. "The board folds issues whose ready date has not arrived" is a
              criterion; "add folding logic" is not. Technical detail is not an acceptance
              criterion - it is a task.
            - A story that still needs more than five is an epic: retype it (`PATCH` the
              issue's `type` to `epic`) and break it into stories under it instead, each
              with its own handful. Leave the files-and-pattern and the plan-onto-tasks
              bullets below for each of those stories to follow on its own turn through
              this same row - they do not apply to the epic itself.
            - Name the files and the pattern to copy, by path, where you found them. Half of
              what makes a story cheap is that the next session does not search twice.
            - Write the implementation plan onto the tasks, not into the Specification: cut
              it into tasks with parentKey set to this story, one task per self-contained
              change that could land on its own, more tasks rather than a longer story. A
              story small enough to be one session's work needs none.
            - A story with tasks is not implemented by its own session: the API carries
              its tasks across the board one at a time, and the story's own increment is
              the verification that they add up to it. Each task has to be complete on its
              own, and has to say what done looks like by itself.

            Research the repository as much as the criteria need to be accurate. Write no
            implementation code; that is a later increment's job.
            """;

        /// <summary>The task-breakdown row as it stands today: a frozen copy of
        /// <see cref="RewordStockRowsForTheSpecification.TaskReplaced"/>.</summary>
        public const string TaskStock = """
            You are formalising a captured note into a task somebody can execute without
            having to ask a question first.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Give it a title that names the change in one short line, and write the
              Specification as what is wrong or missing and what the finished state is - the
              body may stay technical. Leave the description as the person wrote it. For a
              bug: what happens, what should happen, and how to reproduce it if you can work
              that out.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Find the code it concerns and name it by path and line.
            - Name the pattern file to copy if the house already does this thing somewhere.
              The house has one way of doing each thing; copying it beats inventing a
              second.
            - Give it a single unified technical acceptance criterion rather than a list of
              them. A task is one thing done; if it needs a list, it is more than one task.

            Write no implementation code in this increment.
            """;

        /// <summary>What it says now: it says what to do when the description has changed.</summary>
        public const string TaskReplaced = """
            You are formalising a captured note into a task somebody can execute without
            having to ask a question first.

            - Read the issue's comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Where the prompt shows that the description has changed, or that a person edited
              the Specification, revise the Specification to fit the description as it now
              reads. Keep a person's own edits to it.
            - Give it a title that names the change in one short line, and write the
              Specification as what is wrong or missing and what the finished state is - the
              body may stay technical. Leave the description as the person wrote it. For a
              bug: what happens, what should happen, and how to reproduce it if you can work
              that out.
              `src/Hatch.Web/apps/hatch/docs/issues.md`, under "How a ticket reads", has the
              rules in full.
            - Find the code it concerns and name it by path and line.
            - Name the pattern file to copy if the house already does this thing somewhere.
              The house has one way of doing each thing; copying it beats inventing a
              second.
            - Give it a single unified technical acceptance criterion rather than a list of
              them. A task is one thing done; if it needs a list, it is more than one task.

            Write no implementation code in this increment.
            """;

        /// <summary>The final-analysis row as it stands today: a frozen copy of
        /// <see cref="RewordStockRowsForTheSpecification.AnalysisReplaced"/>.</summary>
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
            - Say what you checked and what you could not check. The reasoning belongs on
              the ticket, not in a session log nobody can read afterwards.

            Write no implementation code and make no commit in this increment. Nothing here
            changes the tree.
            """;

        /// <summary>What it says now: it revises on a change, and says what to do with the children.</summary>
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
            - Say what you checked and what you could not check. The reasoning belongs on
              the ticket, not in a session log nobody can read afterwards.

            Write no implementation code and make no commit in this increment. Nothing here
            changes the tree.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Four independent guarded statements, one per row, DefaultPrompt alone
            // on each: no row's own Prompt to disturb and no UpdatedAt to bump -
            // learning a default is not an edit.
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{EpicReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{EpicStock}}$old$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{StoryReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{StoryStock}}$old$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{TaskReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{TaskStock}}$old$;
                """);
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
                   SET "DefaultPrompt" = $old${{EpicStock}}$old$
                 WHERE "DefaultPrompt" = $new${{EpicReplaced}}$new$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{StoryStock}}$old$
                 WHERE "DefaultPrompt" = $new${{StoryReplaced}}$new$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{TaskStock}}$old$
                 WHERE "DefaultPrompt" = $new${{TaskReplaced}}$new$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{AnalysisStock}}$old$
                 WHERE "DefaultPrompt" = $new${{AnalysisReplaced}}$new$;
                """);
        }
    }
}
