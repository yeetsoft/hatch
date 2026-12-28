using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordDesignRowToAskWithPictures;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock design row now ties each mockup to the option that shows it. Like
/// <see cref="RewordBreakdownRowsToKeepTheDesignTests"/> this guards and writes
/// <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or written,
/// and <c>UpdatedAt</c> never moves.
/// </summary>
public class RewordDesignRowToAskWithPicturesTests
{
    private const string Anchor = "two or three choices named and one recommended, and stop.";

    private const string Sentence =
        " Where a choice is a mockup you drew, give its option that picture: `--picture` with the link "
        + "`hatch attachment add` printed, straight after the option, so the person chooses by looking.";

    [Fact]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from()
    {
        Assert.Equal(SeedDesignPlaybook.Stock, Reworded.DesignStock);
    }

    [Fact]
    public void The_new_text_is_the_old_with_one_sentence_added_to_the_ask_bullet()
    {
        var old = Reworded.DesignStock.Split('\n');
        var now = Reworded.DesignReplaced.Split('\n');
        Assert.Equal(old.Length, now.Length);

        var changed = Enumerable.Range(0, old.Length).Where(i => old[i] != now[i]).ToList();
        var at = Assert.Single(changed);
        Assert.StartsWith("- Where the brief leaves a creative choice", old[at], StringComparison.Ordinal);
        Assert.Equal(old[at].Replace(Anchor, Anchor + Sentence, StringComparison.Ordinal), now[at]);
        Assert.Contains("`--picture`", now[at], StringComparison.Ordinal);
        Assert.Contains("`hatch attachment add`", now[at], StringComparison.Ordinal);
        Assert.True(Reworded.DesignReplaced.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_added_words_name_no_board_column_repository_domain_or_person()
    {
        foreach (var phrase in new[] { "In Progress", "In Review", "To Do", "Backlog", "yeetsoft", "github.com", ".net", "@" })
            Assert.DoesNotContain(phrase, Sentence, StringComparison.Ordinal);
    }

    // The whole statement, so neither direction can name a column besides DefaultPrompt.

    [Fact]
    public void Up_guards_and_writes_DefaultPrompt_alone()
    {
        Assert.Equal(
            [Statement(set: ("new", Reworded.DesignReplaced), where: ("old", Reworded.DesignStock))],
            Sql(new Probe().Forward));
    }

    [Fact]
    public void Down_is_Up_mirrored()
    {
        Assert.Equal(
            [Statement(set: ("old", Reworded.DesignStock), where: ("new", Reworded.DesignReplaced))],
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
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: Reworded.DesignStock);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Null(read.Prompt);
        Assert.Equal(Reworded.DesignReplaced, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_with_its_own_Prompt_keeps_it_byte_for_byte_and_still_learns_the_new_default()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Reworded.DesignStock);

        await RunAsync(db, new Probe().Forward);

        var read = await ReadAsync(db, id);
        Assert.Equal(EditedPrompt, read.Prompt);
        Assert.Equal(Reworded.DesignReplaced, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task A_row_whose_default_does_not_match_the_stock_text_is_left_alone()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: UnrelatedDefault);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var read = await ReadAsync(db, id);
        Assert.Equal(UnrelatedDefault, read.DefaultPrompt);
        Assert.Equal(Seeded, read.UpdatedAt);
    }

    [SkippableFact]
    public async Task Running_Up_twice_leaves_the_state_running_it_once_did()
    {
        await using var db = await OpenAsync();
        var id = await AddRowAsync(db, prompt: null, defaultPrompt: Reworded.DesignStock);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Forward);

        Assert.Equal(Reworded.DesignReplaced, (await ReadAsync(db, id)).DefaultPrompt);
    }

    [SkippableFact]
    public async Task Down_after_Up_returns_every_row_to_what_it_was_without_touching_UpdatedAt()
    {
        await using var db = await OpenAsync();
        var unedited = await AddRowAsync(db, prompt: null, defaultPrompt: Reworded.DesignStock);
        var edited = await AddRowAsync(db, prompt: EditedPrompt, defaultPrompt: Reworded.DesignStock);

        await RunAsync(db, new Probe().Forward);
        await RunAsync(db, new Probe().Backward);

        var uneditedRow = await ReadAsync(db, unedited);
        Assert.Null(uneditedRow.Prompt);
        Assert.Equal(SeedDesignPlaybook.Stock, uneditedRow.DefaultPrompt);
        Assert.Equal(Seeded, uneditedRow.UpdatedAt);

        var editedRow = await ReadAsync(db, edited);
        Assert.Equal(EditedPrompt, editedRow.Prompt);
        Assert.Equal(SeedDesignPlaybook.Stock, editedRow.DefaultPrompt);
        Assert.Equal(Seeded, editedRow.UpdatedAt);
    }

    private static string Statement((string Tag, string Text) set, (string Tag, string Text) where) =>
        $"""
        UPDATE hatch."Playbooks"
           SET "DefaultPrompt" = ${set.Tag}${set.Text}${set.Tag}$
         WHERE "DefaultPrompt" = ${where.Tag}${where.Text}${where.Tag}$;
        """;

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
            // ExecuteSqlRawAsync reads braces as format placeholders; escape them so
            // the text reaches the database as written.
            await db.Database.ExecuteSqlRawAsync(operation.Sql.Replace("{", "{{").Replace("}", "}}"));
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
