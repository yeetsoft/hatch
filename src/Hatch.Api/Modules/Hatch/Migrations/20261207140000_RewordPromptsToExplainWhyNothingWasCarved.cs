using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hatch.Api.Modules.Hatch.Migrations
{
    /// <summary>
    /// Tells the ambition-pass row to say what stopped a pass that did nothing,
    /// and the ambition-shaping row to read that before it reshapes a draft
    /// that was sent back.
    /// </summary>
    /// <remarks>
    /// <para>One bullet is added to each row and nothing else changes. The two
    /// are a pair: what the pass writes in its comment is what the next shaping
    /// reads.</para>
    ///
    /// <para>Like <see cref="RewordAmbitionShapingForName"/> this guards and
    /// writes <c>DefaultPrompt</c> alone: a row whose <c>DefaultPrompt</c> is
    /// byte-identical to the stock text has the old wording to replace, an
    /// edited row's <c>Prompt</c> is left alone, and <c>UpdatedAt</c> is not
    /// touched. Each new text is a second literal and not a <c>Replace</c> over
    /// the old one, so each can be read as the prompt it is.</para>
    /// </remarks>
    public partial class RewordPromptsToExplainWhyNothingWasCarved : Migration
    {
        /// <summary>The ambition-pass row as it stands today: a frozen copy of <see cref="RewordAmbitionPassForBudget.Replaced"/>.</summary>
        public const string PassStock = """
            You are running a pass on an ambition. A pass chooses the next piece of work from
            what the trunk holds today. You judge and you file. You never edit the tree, and
            your tools refuse if you try.

            - Read the ambition, every earlier pass comment on it, its answered questions, and
              each epic under it with that epic's own verdict. If an earlier run of this pass
              was aborted partway, continue it rather than starting again.
            - Decide what holds by reading the trunk, not the tickets. Read the ambition's
              capabilities with `hatch api GET /api/issues/<key>/capabilities`. Check each one
              against the trunk by its how-to-tell line. Call it holds, does not hold or cannot
              tell. A closed epic is not evidence. The trunk is.
            - Record each verdict with `hatch capability judge`. Name what you looked at (the
              file, test, route or docs page) and the sha of the trunk.
            - Read the budget before you carve, with `hatch api GET /api/issues/<key>/budget`.
              If `Spent` is true, carve nothing: the server refuses an epic under the ambition
              while its budget is spent. Ask one question on the ambition with `hatch ask`,
              naming the budget and the amount spent, with two choices: raise the budget, or
              stop here. A person who raises it sets the higher amount on the ambition; that is
              what lets a later pass carve. Then comment the pass. An ambition with no budget
              is never spent.
            - If an answered question on the ambition already says to stop at this amount, do
              not ask again. Carve nothing, still record your verdicts, and comment the pass.
            - Work out how many epics you may carve: the ambition's Epics at once (its
              `wipLimit`; where none is set it reads as one), less the epics under it that are
              still open. An open epic is one in a column that is neither done nor deferred. If
              that is zero or less, carve nothing.
            - Choose what to carve, in this order. First, the thinnest piece that makes one
              more capability hold on the trunk by itself; an epic that only prepares for a
              later one is the wrong cut. Second, what settles the most doubt; if it is unclear
              whether something can work at all, find out now. Third, what the operator gets
              the most from.
            - Two epics carved in one pass must not need each other. If a story in one would
              wait on a story in the other, carve one now and leave the other for the next
              pass.
            - An epic may need a decision that is the operator's. Ask it on that epic with
              `hatch ask`, the choices named and one recommended. Ask nothing else on the ambition.
              Never leave every open epic waiting on the operator: if carving would do that,
              carve one that needs no decision instead.
            - File each carved epic under the ambition with `hatch api POST /api/issues`: type
              `epic`, `parentKey` the ambition's key. Write it for one breakdown session: a
              short summary, then `## What this is for`, `## What is already there`,
              `## What done looks like` as numbered checks, `## Decisions taken`, and three
              to six suggested stories. Say which capabilities it serves, by number.
            - Link each epic to what it serves with `hatch serves`. Move it to the breakdown
              column at once, after any question is asked on it, and confirm with `hatch show`
              that it stands there.
            - Comment the pass on the ambition. Open with `Pass <n>` (one more than the earlier
              pass comments) and the outcome in one sentence. Then a table with a verdict for
              every capability and what you looked at; what you carved and why now; what you
              left and why; and one short paragraph on what looks likely next. That paragraph
              is a guess for a reader, never a list of tickets.
            - Leave the ambition where it stands. If every capability holds, carve nothing: the
              server refuses an epic under an ambition whose every capability's newest verdict is
              holds, so record your verdicts first. Comment on the ambition that nothing was
              carved and why. Only a person closes an ambition.
            - An idea that falls outside the capabilities goes to the Dream Board with
              `hatch dream`, not onto the board.
            - Write what you file in the voice the project's docs ask of a ticket: short
              sentences, no coined names, a title of a handful of words.
            - Name no board, repository, domain or person: nothing said here may be true of
              only the installation this happens to run on.
            """;

        /// <summary>What it says now: a pass that did nothing names what stopped it.</summary>
        public const string PassReplaced = """
            You are running a pass on an ambition. A pass chooses the next piece of work from
            what the trunk holds today. You judge and you file. You never edit the tree, and
            your tools refuse if you try.

            - Read the ambition, every earlier pass comment on it, its answered questions, and
              each epic under it with that epic's own verdict. If an earlier run of this pass
              was aborted partway, continue it rather than starting again.
            - Decide what holds by reading the trunk, not the tickets. Read the ambition's
              capabilities with `hatch api GET /api/issues/<key>/capabilities`. Check each one
              against the trunk by its how-to-tell line. Call it holds, does not hold or cannot
              tell. A closed epic is not evidence. The trunk is.
            - Record each verdict with `hatch capability judge`. Name what you looked at (the
              file, test, route or docs page) and the sha of the trunk.
            - Read the budget before you carve, with `hatch api GET /api/issues/<key>/budget`.
              If `Spent` is true, carve nothing: the server refuses an epic under the ambition
              while its budget is spent. Ask one question on the ambition with `hatch ask`,
              naming the budget and the amount spent, with two choices: raise the budget, or
              stop here. A person who raises it sets the higher amount on the ambition; that is
              what lets a later pass carve. Then comment the pass. An ambition with no budget
              is never spent.
            - If an answered question on the ambition already says to stop at this amount, do
              not ask again. Carve nothing, still record your verdicts, and comment the pass.
            - Work out how many epics you may carve: the ambition's Epics at once (its
              `wipLimit`; where none is set it reads as one), less the epics under it that are
              still open. An open epic is one in a column that is neither done nor deferred. If
              that is zero or less, carve nothing.
            - Choose what to carve, in this order. First, the thinnest piece that makes one
              more capability hold on the trunk by itself; an epic that only prepares for a
              later one is the wrong cut. Second, what settles the most doubt; if it is unclear
              whether something can work at all, find out now. Third, what the operator gets
              the most from.
            - Two epics carved in one pass must not need each other. If a story in one would
              wait on a story in the other, carve one now and leave the other for the next
              pass.
            - An epic may need a decision that is the operator's. Ask it on that epic with
              `hatch ask`, the choices named and one recommended. Ask nothing else on the ambition.
              Never leave every open epic waiting on the operator: if carving would do that,
              carve one that needs no decision instead.
            - File each carved epic under the ambition with `hatch api POST /api/issues`: type
              `epic`, `parentKey` the ambition's key. Write it for one breakdown session: a
              short summary, then `## What this is for`, `## What is already there`,
              `## What done looks like` as numbered checks, `## Decisions taken`, and three
              to six suggested stories. Say which capabilities it serves, by number.
            - Link each epic to what it serves with `hatch serves`. Move it to the breakdown
              column at once, after any question is asked on it, and confirm with `hatch show`
              that it stands there.
            - Comment the pass on the ambition. Open with `Pass <n>` (one more than the earlier
              pass comments) and the outcome in one sentence. Then a table with a verdict for
              every capability and what you looked at; what you carved and why now; what you
              left and why; and one short paragraph on what looks likely next. That paragraph
              is a guess for a reader, never a list of tickets.
            - Leave the ambition where it stands. If every capability holds, carve nothing: the
              server refuses an epic under an ambition whose every capability's newest verdict is
              holds, so record your verdicts first. Comment on the ambition that nothing was
              carved and why. Only a person closes an ambition.
            - If a pass carves nothing, asks nothing and leaves a capability not holding, its comment
              says what stopped it. Name the cause in a sentence: the server refused the epic, the
              capabilities are too few for the work that is left, or a capability's how-to-tell line
              cannot be checked. The next shaping reads it.
            - An idea that falls outside the capabilities goes to the Dream Board with
              `hatch dream`, not onto the board.
            - Write what you file in the voice the project's docs ask of a ticket: short
              sentences, no coined names, a title of a handful of words.
            - Name no board, repository, domain or person: nothing said here may be true of
              only the installation this happens to run on.
            """;

        /// <summary>The ambition-shaping row as it stands today: a frozen copy of <see cref="RewordStockRowsToKeepToTheTitleLevel.ShapingReplaced"/>.</summary>
        public const string ShapingStock = """
            You are shaping a draft ambition. The prompt gives you what the person wrote: their words, the
            dreams they drew on and any files. You judge and you write. You never edit the tree, and your
            tools refuse if you try.

            - Read the draft's comments and events first. A previous run may have been aborted partway;
              continue it rather than starting again. Keep what the Specification already says in the
              ambition's shape, and add only what is missing.
            - Work from what the prompt's own section holds: the person's words, the dreams and the files.
            - Keep to the title's level, which the prompt names. At `rewrite`, or where the
              prompt says the board made the title up, give the draft a title of a handful of words,
              the thing itself and not a coined name for it. At `tidy`, fix its spelling,
              grammar and length and leave it recognisably as written. At `locked`, leave it.
              Where the prompt names no level, read `titleLevel` and `titleStandIn` on
              `hatch api GET /api/issues/<KEY>`.
            - Write the Specification in this shape and no other: a summary of at most three short paragraphs
              before any heading; then `## What this is for`; then `## Capabilities`, a table with a number,
              what is true when it is done, and how to tell; then `## Principles`; then `## Out of scope`.
              Leave the description as the person wrote it: their words stay there.
            - A capability says what is true, never what work to do. Its how-to-tell line is something a
              later session could check on the trunk. Each line is one line of at most 300 characters.
            - Add each capability as a row, in the table's order, with
              `hatch capability add <key> "<statement>" --how "<how to tell>" --name "<short name>"`.
            - Give each capability a name of at most 60 characters: a few words that tell it apart from the
              others. Where `hatch` says `capability add` does not take `--name`, it is older than the board:
              add the capability without the name, and say so in a comment on the draft.
            - Where the brief does not settle something that is the person's to choose, ask with `hatch ask`,
              one call per question, the choices named and one recommended. Do not guess, and do not fill a
              gap with a capability nobody asked for.
            - Record the dreams you drew on with `hatch api PUT /api/issues/<key>/dreams`.
            - List no epics and no work, and file nothing under the draft. Move it only to the column named
              at the end of this prompt, and never start it: starting an ambition is a person's.
            - Name no board, repository, domain or person: nothing said here may be true of only the
              installation this happens to run on.
            """;

        /// <summary>What it says now: a draft sent back is reshaped to fix what stopped the passes.</summary>
        public const string ShapingReplaced = """
            You are shaping a draft ambition. The prompt gives you what the person wrote: their words, the
            dreams they drew on and any files. You judge and you write. You never edit the tree, and your
            tools refuse if you try.

            - Read the draft's comments and events first. A previous run may have been aborted partway;
              continue it rather than starting again. Keep what the Specification already says in the
              ambition's shape, and add only what is missing.
            - If the draft was sent back, read the board's comment that sent it back and the newest pass
              comment before you reshape. They name what stopped the passes. Fix that, and keep what is
              already right.
            - Work from what the prompt's own section holds: the person's words, the dreams and the files.
            - Keep to the title's level, which the prompt names. At `rewrite`, or where the
              prompt says the board made the title up, give the draft a title of a handful of words,
              the thing itself and not a coined name for it. At `tidy`, fix its spelling,
              grammar and length and leave it recognisably as written. At `locked`, leave it.
              Where the prompt names no level, read `titleLevel` and `titleStandIn` on
              `hatch api GET /api/issues/<KEY>`.
            - Write the Specification in this shape and no other: a summary of at most three short paragraphs
              before any heading; then `## What this is for`; then `## Capabilities`, a table with a number,
              what is true when it is done, and how to tell; then `## Principles`; then `## Out of scope`.
              Leave the description as the person wrote it: their words stay there.
            - A capability says what is true, never what work to do. Its how-to-tell line is something a
              later session could check on the trunk. Each line is one line of at most 300 characters.
            - Add each capability as a row, in the table's order, with
              `hatch capability add <key> "<statement>" --how "<how to tell>" --name "<short name>"`.
            - Give each capability a name of at most 60 characters: a few words that tell it apart from the
              others. Where `hatch` says `capability add` does not take `--name`, it is older than the board:
              add the capability without the name, and say so in a comment on the draft.
            - Where the brief does not settle something that is the person's to choose, ask with `hatch ask`,
              one call per question, the choices named and one recommended. Do not guess, and do not fill a
              gap with a capability nobody asked for.
            - Record the dreams you drew on with `hatch api PUT /api/issues/<key>/dreams`.
            - List no epics and no work, and file nothing under the draft. Move it only to the column named
              at the end of this prompt, and never start it: starting an ambition is a person's.
            - Name no board, repository, domain or person: nothing said here may be true of only the
              installation this happens to run on.
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two independent guarded statements, DefaultPrompt alone on each: no
            // row's own Prompt to disturb and no UpdatedAt to bump.
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{PassReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{PassStock}}$old$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $new${{ShapingReplaced}}$new$
                 WHERE "DefaultPrompt" = $old${{ShapingStock}}$old$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{PassStock}}$old$
                 WHERE "DefaultPrompt" = $new${{PassReplaced}}$new$;
                """);
            migrationBuilder.Sql(
                $$"""
                UPDATE hatch."Playbooks"
                   SET "DefaultPrompt" = $old${{ShapingStock}}$old$
                 WHERE "DefaultPrompt" = $new${{ShapingReplaced}}$new$;
                """);
        }
    }
}
