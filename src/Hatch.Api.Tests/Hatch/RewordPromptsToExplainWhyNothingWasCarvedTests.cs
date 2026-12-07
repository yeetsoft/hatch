using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordPromptsToExplainWhyNothingWasCarved;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The ambition-pass row now tells a pass that did nothing to say what stopped
/// it, and the ambition-shaping row tells the next session to read that before
/// it reshapes. Like <see cref="RewordStockRowsToKeepToTheTitleLevelTests"/>
/// this guards and writes <c>DefaultPrompt</c> alone - no row's own
/// <c>Prompt</c> is read or written, and <c>UpdatedAt</c> never moves.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordPromptsToExplainWhyNothingWasCarvedTests
{
    /// <summary>A frozen copy of the new pass text, held here and not read off the migration, so a change to one alone fails this test.</summary>
    private const string PassText = """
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

    /// <summary>The same for the new shaping text.</summary>
    private const string ShapingText = """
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

    /// <summary>The one bullet the pass row gains.</summary>
    private const string PassBullet = """
        - If a pass carves nothing, asks nothing and leaves a capability not holding, its comment
          says what stopped it. Name the cause in a sentence: the server refused the epic, the
          capabilities are too few for the work that is left, or a capability's how-to-tell line
          cannot be checked. The next shaping reads it.
        """;

    /// <summary>The one bullet the shaping row gains.</summary>
    private const string ShapingBullet = """
        - If the draft was sent back, read the board's comment that sent it back and the newest pass
          comment before you reshape. They name what stopped the passes. Fix that, and keep what is
          already right.
        """;

    /// <summary>A row by name: what it said, what it says now, and what the test holds it to.</summary>
    private sealed record Reword(string Old, string New, string Source, string Held, string Bullet, string Follows);

    private static readonly Dictionary<string, Reword> Rows = new()
    {
        ["Pass"] = new(
            Reworded.PassStock, Reworded.PassReplaced,
            RewordAmbitionPassForBudget.Replaced,
            PassText, PassBullet, "- Leave the ambition where it stands."),
        ["Shaping"] = new(
            Reworded.ShapingStock, Reworded.ShapingReplaced,
            RewordStockRowsToKeepToTheTitleLevel.ShapingReplaced,
            ShapingText, ShapingBullet, "- Read the draft's comments and events first."),
    };

    public static TheoryData<string> Every => new() { "Pass", "Shaping" };

    [Theory]
    [MemberData(nameof(Every))]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from(string row)
    {
        Assert.Equal(Rows[row].Source, Rows[row].Old);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_new_text_is_held_here_byte_for_byte_and_fits_the_column(string row)
    {
        Assert.Equal(Rows[row].Held, Rows[row].New);
        Assert.NotEqual(Rows[row].Old, Rows[row].New);
        Assert.True(Rows[row].New.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Nothing_but_the_one_bullet_is_added_and_it_follows_the_bullet_it_should(string row)
    {
        var after = Bullets(Rows[row].New);
        var added = Assert.Single(after, b => b == Unwrapped(Rows[row].Bullet));

        Assert.Equal(Bullets(Rows[row].Old), after.Where(b => b != added));
        Assert.StartsWith(Rows[row].Follows, after[after.IndexOf(added) - 1]);
    }

    [Fact]
    public void The_pass_row_names_what_stopped_a_pass_that_did_nothing()
    {
        var text = Unwrapped(Reworded.PassReplaced);

        string[] words =
        [
            "If a pass carves nothing, asks nothing and leaves a capability not holding, its comment says what stopped it.",
            "the server refused the epic",
            "the capabilities are too few for the work that is left",
            "a capability's how-to-tell line cannot be checked",
        ];
        foreach (var phrase in words)
            Assert.Contains(phrase, text);
    }

    [Fact]
    public void The_shaping_row_reads_why_the_draft_came_back_before_it_reshapes()
    {
        var text = Unwrapped(Reworded.ShapingReplaced);

        string[] words =
        [
            "If the draft was sent back",
            "the board's comment that sent it back",
            "the newest pass comment before you reshape",
            "Fix that, and keep what is already right.",
        ];
        foreach (var phrase in words)
            Assert.Contains(phrase, text);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_added_words_name_no_board_column_repository_domain_or_person(string row)
    {
        var added = Unwrapped(Rows[row].Bullet);

        foreach (var phrase in new[] { "In Progress", "In Review", "To Do", "Backlog", "Draft", "yeetsoft", "github.com", ".net", "@" })
            Assert.DoesNotContain(phrase, added, StringComparison.Ordinal);
    }

    // The whole statement, so neither direction can name a column besides DefaultPrompt.

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        Assert.Equal(
            Rows.Values.Select(r => Statement(set: ("new", r.New), where: ("old", r.Old))),
            Sql(new Probe().Forward));
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        Assert.Equal(
            Rows.Values.Select(r => Statement(set: ("old", r.Old), where: ("new", r.New))),
            Sql(new Probe().Backward));
    }

    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string EditedPrompt = "Do it your own way.";

    private const string UnrelatedDefault = "Something else entirely.";

    private static int _slot;

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task An_unedited_row_learns_the_new_default_and_keeps_Prompt_null(string row)
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Null(read.Prompt);
        Assert.Equal(Rows[row].New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default(string row)
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, read.Prompt);
        Assert.Equal(Rows[row].New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_a_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task Each_row_is_given_its_own_new_text_and_never_the_others()
    {
        await using var db = await OpenAsync();
        var pass = await AddRowAsync(db, prompt: null, defaultPrompt: Reworded.PassStock);
        var shaping = await AddRowAsync(db, prompt: null, defaultPrompt: Reworded.ShapingStock);

        await RunAsync(db, new Probe().Forward);

        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, Reworded.PassReplaced),
                (null, Reworded.ShapingReplaced),
            },
            await SnapshotAsync(db, pass, shaping));
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did(string row)
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);
        var once = await SnapshotAsync(db, unedited, edited);
        await RunAsync(db, new Probe().Forward);
        var twice = await SnapshotAsync(db, unedited, edited);

        Assert.Equal(once, twice);
        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, Rows[row].New),
                (EditedPrompt, Rows[row].New),
            },
            once);
    }

    [SkippableTheory]
    [MemberData(nameof(Every))]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt(string row)
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Rows[row].Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Rows[row].Old);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(Rows[row].Old, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(Rows[row].Old, editedRow.DefaultPrompt);
        Assert.Equal(Seeded, editedRow.UpdatedAt);
    }

    /// <summary>The text's bullets (and the opening paragraph), each on one line.</summary>
    private static List<string> Bullets(string text) =>
        System.Text.RegularExpressions.Regex.Split(text, @"\n(?=- )").Select(Unwrapped).ToList();

    /// <summary>The text on one line, so a phrase the prompt wraps still reads as a phrase.</summary>
    private static string Unwrapped(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Statement((string Tag, string Text) set, (string Tag, string Text) where) =>
        $"""
        UPDATE hatch."Playbooks"
           SET "DefaultPrompt" = ${set.Tag}${set.Text}${set.Tag}$
         WHERE "DefaultPrompt" = ${where.Tag}${where.Text}${where.Tag}$;
        """;

    private static async Task<List<(string? Prompt, string? DefaultPrompt)>> SnapshotAsync(HatchContext db, params int[] ids)
    {
        var rows = new List<(string?, string?)>();
        foreach (var id in ids)
        {
            var row = await ReadAsync(db, id);
            rows.Add((row.Prompt, row.DefaultPrompt));
        }

        return rows;
    }

    private static async Task<HatchContext> OpenAsync()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        return new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
    }

    /// <summary>
    /// A playbook in a slot of its own. The unique index is on the from, to, types and
    /// shape, so each row gets a status of its own to move to.
    /// </summary>
    private static async Task<int> AddRowAsync(HatchContext db, string? prompt, string? defaultPrompt)
    {
        var slot = Interlocked.Increment(ref _slot);
        var from = await db.Set<EfHatchStatus>().FirstOrDefaultAsync(s => s.Name == "From");
        if (from is null)
        {
            from = new EfHatchStatus { Name = "From", SortOrder = 1 };
            db.Add(from);
        }

        var to = new EfHatchStatus { Name = $"Slot {slot}", SortOrder = 100 + slot };
        db.Add(to);
        await db.SaveChangesAsync();

        var row = new EfHatchPlaybook
        {
            FromStatusId = from.Id, ToStatusId = to.Id,
            Types = "", Shape = "leaf", Prompt = prompt, DefaultPrompt = defaultPrompt,
            Model = "sonnet", Effort = "high", CreatedAt = Seeded, UpdatedAt = Seeded,
        };
        db.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var operation in operations.OfType<SqlOperation>())
            await db.Database.ExecuteSqlRawAsync(operation.Sql);
    }

    private static async Task<EfHatchPlaybook> ReadAsync(HatchContext db, int id)
    {
        db.ChangeTracker.Clear();
        return (await db.Set<EfHatchPlaybook>().FindAsync(id))!;
    }

    private static IEnumerable<string> Sql(IReadOnlyList<MigrationOperation> operations) =>
        operations.Cast<SqlOperation>().Select(o => o.Sql);

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class Probe : Reworded
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);

        public IReadOnlyList<MigrationOperation> Backward => Operations(Down);

        private static IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> step)
        {
            var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
            step(builder);
            return builder.Operations;
        }
    }
}
