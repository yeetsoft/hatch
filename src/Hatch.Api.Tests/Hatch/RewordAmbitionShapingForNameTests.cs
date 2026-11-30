using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The row that shapes an ambition now gives every capability a short name, and
/// says what to do where the runner's <c>hatch</c> cannot take one. Like
/// <see cref="RewordAmbitionPassForCompletionTests"/> this guards and writes
/// <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or written,
/// and <c>UpdatedAt</c> never moves.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordAmbitionShapingForNameTests
{
    /// <summary>A frozen copy of the new text, held here and not read off the migration, so a change to one alone fails this test.</summary>
    private const string NewText = """
        You are shaping a draft ambition. The prompt gives you what the person wrote: their words, the
        dreams they drew on and any files. You judge and you write. You never edit the tree, and your
        tools refuse if you try.

        - Read the draft's comments and events first. A previous run may have been aborted partway;
          continue it rather than starting again. Keep what the description already says in the
          ambition's shape, and add only what is missing.
        - Work from what the prompt's own section holds: the person's words, the dreams and the files.
        - Give the draft a title of a handful of words.
        - Write the description in this shape and no other: a summary of at most three short paragraphs
          before any heading; then `## What this is for`; then `## Capabilities`, a table with a number,
          what is true when it is done, and how to tell; then `## Principles`; then `## Out of scope`.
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

    [Fact]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from()
    {
        Assert.Equal(SeedAmbitionShapingPlaybook.Stock, RewordAmbitionShapingForName.Stock);
    }

    [Fact]
    public void The_new_text_is_held_here_byte_for_byte()
    {
        Assert.Equal(NewText, RewordAmbitionShapingForName.Replaced);
    }

    [Fact]
    public void The_new_text_names_each_capability_and_fits_the_column()
    {
        var replaced = RewordAmbitionShapingForName.Replaced;

        Assert.Contains("`hatch capability add <key> \"<statement>\" --how \"<how to tell>\" --name \"<short name>\"`", replaced);
        Assert.Contains("at most 60 characters", replaced);
        Assert.Contains("does not take `--name`", replaced);
        Assert.Contains("say so in a comment", replaced);
        Assert.True(replaced.Length <= EfHatchPlaybook.MaxPromptLength);
        Assert.NotEqual(RewordAmbitionShapingForName.Stock, replaced);
    }

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        var sql = Sql(new Probe().Forward);

        Assert.Contains($"WHERE \"DefaultPrompt\" = $old${RewordAmbitionShapingForName.Stock}$old$", sql);
        Assert.Contains($"SET \"DefaultPrompt\" = $new${RewordAmbitionShapingForName.Replaced}$new$", sql);

        Assert.DoesNotContain("\"Prompt\"", sql);
        Assert.DoesNotContain("UpdatedAt", sql);
        Assert.DoesNotContain("FromStatusId", sql);
        Assert.DoesNotContain("ToStatusId", sql);
        Assert.DoesNotContain("\"Types\"", sql);
        Assert.DoesNotContain("\"Shape\"", sql);
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        var sql = string.Join("\0", new Probe().Backward.OfType<SqlOperation>().Select(o => o.Sql));

        Assert.Contains($"WHERE \"DefaultPrompt\" = $new${RewordAmbitionShapingForName.Replaced}$new$", sql);
        Assert.Contains($"SET \"DefaultPrompt\" = $old${RewordAmbitionShapingForName.Stock}$old$", sql);

        Assert.DoesNotContain("\"Prompt\"", sql);
        Assert.DoesNotContain("UpdatedAt", sql);
    }

    private static readonly DateTimeOffset Seeded = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string EditedPrompt = "Do it your own way.";

    private const string UnrelatedDefault = "Something else entirely.";

    private static int _slot;

    [SkippableFact]
    public async Task An_unedited_row_learns_the_new_default_and_keeps_Prompt_null()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: RewordAmbitionShapingForName.Stock);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Null(row.Prompt);
        Assert.Equal(RewordAmbitionShapingForName.Replaced, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordAmbitionShapingForName.Stock);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, row.Prompt);
        Assert.Equal(RewordAmbitionShapingForName.Replaced, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_the_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);

        var row = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, row.DefaultPrompt);
        Assert.Equal(Seeded, row.UpdatedAt);
    }

    [SkippableFact]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: RewordAmbitionShapingForName.Stock);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordAmbitionShapingForName.Stock);
        var unrelated = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);
        var once = await SnapshotAsync(db, unedited, edited, unrelated);
        await RunAsync(db, new Probe().Forward);
        var twice = await SnapshotAsync(db, unedited, edited, unrelated);

        Assert.Equal(once, twice);
        Assert.Equal(
            new (string? Prompt, string? DefaultPrompt)[]
            {
                (null, RewordAmbitionShapingForName.Replaced),
                (EditedPrompt, RewordAmbitionShapingForName.Replaced),
                (null, UnrelatedDefault),
            },
            once);
    }

    [SkippableFact]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: RewordAmbitionShapingForName.Stock);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: RewordAmbitionShapingForName.Stock);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(RewordAmbitionShapingForName.Stock, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(RewordAmbitionShapingForName.Stock, editedRow.DefaultPrompt);
        Assert.Equal(Seeded, editedRow.UpdatedAt);
    }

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
            // The SQL carries a JSON literal, and ExecuteSqlRawAsync reads braces as format
            // placeholders; escape them so the text reaches the database as written.
            await db.Database.ExecuteSqlRawAsync(operation.Sql.Replace("{", "{{").Replace("}", "}}"));
    }

    private static async Task<EfHatchPlaybook> ReadAsync(HatchContext db, int id)
    {
        db.ChangeTracker.Clear();
        return (await db.Set<EfHatchPlaybook>().FindAsync(id))!;
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\0", operations.OfType<SqlOperation>().Select(o => o.Sql));

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class Probe : RewordAmbitionShapingForName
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
