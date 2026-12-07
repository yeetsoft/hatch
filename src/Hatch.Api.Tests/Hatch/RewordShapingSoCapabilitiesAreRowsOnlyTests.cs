using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordShapingSoCapabilitiesAreRowsOnly;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The ambition-shaping row now says a capability lives as a row and nowhere
/// else: the Specification carries no capabilities table, and the session
/// keeps the rows current with <c>capability list</c>, <c>add</c> and
/// <c>edit</c>. Like <see cref="RewordPromptsToExplainWhyNothingWasCarvedTests"/>
/// this guards and writes <c>DefaultPrompt</c> alone - no row's own
/// <c>Prompt</c> is read or written, and <c>UpdatedAt</c> never moves.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordShapingSoCapabilitiesAreRowsOnlyTests
{
    /// <summary>A frozen copy of the new text, held here and not read off the migration, so a change to one alone fails this test.</summary>
    private const string NewText = """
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
          before any heading; then `## What this is for`; then `## Principles`; then `## Out of scope`.
          Leave the description as the person wrote it: their words stay there.
        - A capability says what is true, never what work to do. Its how-to-tell line is something a
          later session could check on the trunk. Each line is one line of at most 300 characters.
        - The draft's capabilities are its rows and nowhere else. Write no `## Capabilities` heading and no
          table of them in the Specification.
        - Read the rows first with `hatch capability list <key>`. Add each capability the rows lack with
          `hatch capability add <key> "<statement>" --how "<how to tell>" --name "<short name>"`, in the order
          you want them. Change one already there with
          `hatch capability edit <key> <id> --statement "..." --how "..." --name "..."`, and never add a
          second row for the same thing.
        - If the Specification still holds a `## Capabilities` table, one a person left behind, read it against
          the rows: add what the rows lack, edit what differs, and take the table out of the Specification.
        - Where a capability waits on a question you have asked, leave it out until the question is answered,
          and name that capability in the question.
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

    private static readonly string Old = Reworded.ShapingStock;

    private static readonly string New = Reworded.ShapingReplaced;

    [Fact]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from()
    {
        Assert.Equal(RewordPromptsToExplainWhyNothingWasCarved.ShapingReplaced, Old);
    }

    [Fact]
    public void The_new_text_is_held_here_byte_for_byte_and_fits_the_column()
    {
        Assert.Equal(NewText, New);
        Assert.NotEqual(Old, New);
        Assert.True(New.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_new_text_has_no_capabilities_table_in_the_Specification_shape()
    {
        var text = Unwrapped(New);

        Assert.DoesNotContain("a table with a number", text);
        Assert.DoesNotContain("then `## Capabilities`", text);
        Assert.DoesNotContain("in the table's order", text);
        Assert.Contains(
            "then `## What this is for`; then `## Principles`; then `## Out of scope`.",
            text);
    }

    [Fact]
    public void The_new_text_makes_the_rows_the_only_list_of_capabilities()
    {
        var text = Unwrapped(New);

        string[] words =
        [
            "The draft's capabilities are its rows and nowhere else.",
            "Write no `## Capabilities` heading and no table of them in the Specification.",
            "Read the rows first with `hatch capability list <key>`.",
            "Add each capability the rows lack with `hatch capability add <key> \"<statement>\" --how \"<how to tell>\" --name \"<short name>\"`",
            "Change one already there with `hatch capability edit <key> <id> --statement \"...\" --how \"...\" --name \"...\"`",
            "If the Specification still holds a `## Capabilities` table, one a person left behind, read it against the rows",
            "take the table out of the Specification.",
        ];
        foreach (var phrase in words)
            Assert.Contains(phrase, text);
    }

    [Fact]
    public void The_new_text_leaves_a_capability_out_until_the_question_on_it_is_answered()
    {
        Assert.Contains(
            "Where a capability waits on a question you have asked, leave it out until the question is answered, and name that capability in the question.",
            Unwrapped(New));
    }

    [Fact]
    public void Every_other_bullet_is_untouched()
    {
        string[] untouched =
        [
            "- Read the draft's comments and events first.",
            "- If the draft was sent back,",
            "- Work from what the prompt's own section holds",
            "- Keep to the title's level,",
            "- A capability says what is true, never what work to do.",
            "- Give each capability a name of at most 60 characters",
            "- Where the brief does not settle something",
            "- Record the dreams you drew on",
            "- List no epics and no work,",
            "- Name no board, repository, domain or person:",
        ];
        var before = Bullets(Old);
        var after = Bullets(New);

        foreach (var start in untouched)
            Assert.Equal(
                Assert.Single(before, b => b.StartsWith(start, StringComparison.Ordinal)),
                Assert.Single(after, b => b.StartsWith(start, StringComparison.Ordinal)));
    }

    [Fact]
    public void The_added_words_name_no_board_column_repository_domain_or_person()
    {
        var old = Bullets(Old);
        var added = Bullets(New).Where(b => !old.Contains(b)).ToList();

        Assert.NotEmpty(added);
        foreach (var bullet in added)
            foreach (var phrase in new[] { "In Progress", "In Review", "To Do", "Backlog", "Draft", "yeetsoft", "github.com", ".net", "@" })
                Assert.DoesNotContain(phrase, bullet, StringComparison.Ordinal);
    }

    // The whole statement, so neither direction can name a column besides DefaultPrompt.

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        Assert.Equal(
            [Statement(set: ("new", New), where: ("old", Old))],
            Sql(new Probe().Forward));
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        Assert.Equal(
            [Statement(set: ("old", Old), where: ("new", New))],
            Sql(new Probe().Backward));
    }

    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string EditedPrompt = "Do it your own way.";

    private const string UnrelatedDefault = "Something else entirely.";

    private static int _slot;

    [SkippableFact]
    public async Task An_unedited_row_learns_the_new_default_and_keeps_Prompt_null()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Null(read.Prompt);
        Assert.Equal(New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Old);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, read.Prompt);
        Assert.Equal(New, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_the_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Old);

        await RunAsync(db, new Probe().Forward);
        var once = await SnapshotAsync(db, unedited, edited);
        await RunAsync(db, new Probe().Forward);
        var twice = await SnapshotAsync(db, unedited, edited);

        Assert.Equal(once, twice);
        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, New),
                (EditedPrompt, New),
            },
            once);
    }

    [SkippableFact]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Old);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Old);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(Old, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(Old, editedRow.DefaultPrompt);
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
