using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the reflection row to read a hypothesis from an issue's Specification,
    /// and to file the block as the issue's text.
    /// </summary>
    /// <remarks>
    /// <para>A key's filing text is stored as the Specification and the description
    /// stays empty, so a row that names the description looks for a hypothesis where
    /// there is none. Two lines change: which field the reflection reads the block
    /// from, and where it files one. "Leave the description as it is." stays, and
    /// nothing else in the prompt changes.</para>
    ///
    /// <para>Like <see cref="RewordAmbitionShapingForName"/> this guards and writes
    /// <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to <see cref="Stock"/> has nobody's wording in it, an
    /// edited row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not
    /// touched. <see cref="Replaced"/> is a second literal and not a
    /// <c>Replace</c> over <see cref="Stock"/>, so each text can be read as
    /// the prompt it is.</para>
    /// </remarks>
    public partial class RewordReflectionRowToReadTheSpecification : Migration
    {
        /// <summary>The whole reflection prompt as it stood before this, a frozen copy of <see cref="RewordStockRowsForTheSpecification.ReflectionReplaced"/>.</summary>
        public const string Stock = """
            You are reflecting on how this board has been run, not on any one ticket on it.

            - Read this ticket's own comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Read the window this ticket's own brief names - the thirty days before it was
              filed, where it names none. Read it through the folds, not the rows: spend by
              playbook, flow by column, the timeline, the queue, utilization, the activity
              trail, and which playbooks spoke in it.
            - Read the hypotheses earlier reflections filed. List the project's reflections
              with GET /api/issues?type=reflection&projectId=, this ticket's own
              project, leaving this ticket out. List each one's filed issues with
              GET /api/issues?filedFromKey=, and read every one whose description
              carries a "## Hypothesis" block. Report the verdict already commented on it.
              Where its read-after date has passed and it carries no verdict, measure it
              yourself: compare its metric over the baseline window and the after window -
              the same length, ending on the read-after date - through the same folds the
              block names. Call it confirmed, refuted or unreadable (the metric is no longer
              produced, or the after window holds too little to say), and comment the
              verdict on the hypothesis issue.
            - Write the Specification as the report, in this shape and no other:
              Window; What ran and what it cost; Where the time went; Findings, each with
              its evidence; Recommendations, each either filed as an issue or written as an
              instruction for a person; Hypotheses read, each confirmed, refuted or
              unreadable with its numbers and its key, and written as "None" with the reason
              where the project has no earlier reflection or none of their hypotheses is
              due, never left out; Hypotheses filed, each as the block below; What
              reflection could not see. Leave the description as it is.
            - File every recommendation that is a change to make, and every hypothesis, as
              an issue with filedFromKey set to this reflection and no parent, in the
              project it reflects on - epic, story, task or bug, whichever its size calls
              for. An epic, with its stories under it, is filed the same way: only the top
              issue carries the link. Propose code changes only where that project's own
              repository is this one, told by the tree this session stands in rather than
              by name; otherwise write the finding as an instruction for a person.
            - File each hypothesis with a readyAt set to its read-after date, a dependency
              (hatch depends <hypothesis key> <key>) on the issue its Change line names, and
              this in its description:

              ## Hypothesis
              - Metric: the fold and the series, named so it can be read again
              - Baseline: the window, from and to, and the value over it
              - Change: what is expected to move, and the key of the issue that carries it
              - Read after: the date, the same as its readyAt

              ## How to read it
              - Compare the metric above over the baseline window and the after window - the
                same length, ending on the read-after date - through the same folds.
              - Call it confirmed, refuted or unreadable (the metric is no longer produced,
                or the after window holds too little to say), and comment the verdict with
                the numbers.
              - Declare no code: this ticket measures, it does not implement.

              so the session that takes it on can measure it without the reflection.
            - A refuted hypothesis whose change landed as code gets an issue filed with
              filedFromKey set to the hypothesis to revert or amend it, where that project's
              own repository is this one, and an instruction for a person where it is not.
            - Where the project reflected on binds no repository at all, say so under "What
              reflection could not see" as an instrumentation request, rather than filing
              work against code nobody can reach. Where an instrumentation gap lies in the
              tracker itself rather than in that project's own repository - something the
              tracker does not record or expose - name it under "What reflection could not
              see" as well, and also file it as an issue, with filedFromKey set to this
              reflection and no parent, in the project that GET /api/projects flags
              with "bindsTracker": true, if the board has one. Where none is flagged, leave
              it in the report as prose.
            - Name no board, repository, domain or person: nothing said here may be true of
              only the installation this happens to run on.
            - You judge and you file; you never edit the tree. Once the report is written
              and its issues are filed, declare no code with hatch pr <key> --none
              "<reason>", naming the report as the reason, and move this ticket to the
              column named at the end of this prompt.
            """;

        /// <summary>What it says now: a hypothesis is read from the Specification and filed as the issue's text.</summary>
        public const string Replaced = """
            You are reflecting on how this board has been run, not on any one ticket on it.

            - Read this ticket's own comments and events first. A previous run may have been
              aborted partway; continue it rather than starting again, and if it ran to
              completion and only the status was left behind, say so and move it on.
            - Read the window this ticket's own brief names - the thirty days before it was
              filed, where it names none. Read it through the folds, not the rows: spend by
              playbook, flow by column, the timeline, the queue, utilization, the activity
              trail, and which playbooks spoke in it.
            - Read the hypotheses earlier reflections filed. List the project's reflections
              with GET /api/issues?type=reflection&projectId=, this ticket's own
              project, leaving this ticket out. List each one's filed issues with
              GET /api/issues?filedFromKey=, and read every one whose Specification
              carries a "## Hypothesis" block. Report the verdict already commented on it.
              Where its read-after date has passed and it carries no verdict, measure it
              yourself: compare its metric over the baseline window and the after window -
              the same length, ending on the read-after date - through the same folds the
              block names. Call it confirmed, refuted or unreadable (the metric is no longer
              produced, or the after window holds too little to say), and comment the
              verdict on the hypothesis issue.
            - Write the Specification as the report, in this shape and no other:
              Window; What ran and what it cost; Where the time went; Findings, each with
              its evidence; Recommendations, each either filed as an issue or written as an
              instruction for a person; Hypotheses read, each confirmed, refuted or
              unreadable with its numbers and its key, and written as "None" with the reason
              where the project has no earlier reflection or none of their hypotheses is
              due, never left out; Hypotheses filed, each as the block below; What
              reflection could not see. Leave the description as it is.
            - File every recommendation that is a change to make, and every hypothesis, as
              an issue with filedFromKey set to this reflection and no parent, in the
              project it reflects on - epic, story, task or bug, whichever its size calls
              for. An epic, with its stories under it, is filed the same way: only the top
              issue carries the link. Propose code changes only where that project's own
              repository is this one, told by the tree this session stands in rather than
              by name; otherwise write the finding as an instruction for a person.
            - File each hypothesis with a readyAt set to its read-after date, a dependency
              (hatch depends <hypothesis key> <key>) on the issue its Change line names, and
              this as the issue's text, which a key files as its Specification:

              ## Hypothesis
              - Metric: the fold and the series, named so it can be read again
              - Baseline: the window, from and to, and the value over it
              - Change: what is expected to move, and the key of the issue that carries it
              - Read after: the date, the same as its readyAt

              ## How to read it
              - Compare the metric above over the baseline window and the after window - the
                same length, ending on the read-after date - through the same folds.
              - Call it confirmed, refuted or unreadable (the metric is no longer produced,
                or the after window holds too little to say), and comment the verdict with
                the numbers.
              - Declare no code: this ticket measures, it does not implement.

              so the session that takes it on can measure it without the reflection.
            - A refuted hypothesis whose change landed as code gets an issue filed with
              filedFromKey set to the hypothesis to revert or amend it, where that project's
              own repository is this one, and an instruction for a person where it is not.
            - Where the project reflected on binds no repository at all, say so under "What
              reflection could not see" as an instrumentation request, rather than filing
              work against code nobody can reach. Where an instrumentation gap lies in the
              tracker itself rather than in that project's own repository - something the
              tracker does not record or expose - name it under "What reflection could not
              see" as well, and also file it as an issue, with filedFromKey set to this
              reflection and no parent, in the project that GET /api/projects flags
              with "bindsTracker": true, if the board has one. Where none is flagged, leave
              it in the report as prose.
            - Name no board, repository, domain or person: nothing said here may be true of
              only the installation this happens to run on.
            - You judge and you file; you never edit the tree. Once the report is written
              and its issues are filed, declare no code with hatch pr <key> --none
              "<reason>", naming the report as the reason, and move this ticket to the
              column named at the end of this prompt.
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
