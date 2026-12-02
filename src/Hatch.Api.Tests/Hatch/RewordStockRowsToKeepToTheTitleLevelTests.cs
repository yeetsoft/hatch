using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordStockRowsToKeepToTheTitleLevel;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The four stock rows that give the ticket in hand a title now keep to the
/// title's level, which the prompt names. Like
/// <see cref="RewordStockRowsToReviseTheSpecificationTests"/> this guards and
/// writes <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or
/// written, and <c>UpdatedAt</c> never moves. Each row is reworded and put back
/// on its own.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordStockRowsToKeepToTheTitleLevelTests
{
    /// <summary>A row by name: what it said, what it says now, and the constant its old text was copied from.</summary>
    private sealed record Reword(string Old, string New, string Source);

    private static readonly Dictionary<string, Reword> Rows = new()
    {
        ["Epic"] = new(
            Reworded.EpicStock, Reworded.EpicReplaced,
            RewordStockRowsToReviseTheSpecification.EpicReplaced),
        ["Story"] = new(
            Reworded.StoryStock, Reworded.StoryReplaced,
            RewordStockRowsToReviseTheSpecification.StoryReplaced),
        ["Task"] = new(
            Reworded.TaskStock, Reworded.TaskReplaced,
            RewordStockRowsToReviseTheSpecification.TaskReplaced),
        ["Shaping"] = new(
            Reworded.ShapingStock, Reworded.ShapingReplaced,
            RewordStockRowsForTheSpecification.ShapingReplaced),
    };

    public static TheoryData<string> Every => new() { "Epic", "Story", "Task", "Shaping" };

    public static TheoryData<string> HandfulOfWords => new() { "Epic", "Story", "Shaping" };

    [Theory]
    [MemberData(nameof(Every))]
    public void The_frozen_old_text_equals_the_constant_it_was_copied_from(string row)
    {
        Assert.Equal(Rows[row].Source, Rows[row].Old);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_new_text_differs_from_the_old_and_fits_the_column(string row)
    {
        Assert.NotEqual(Rows[row].Old, Rows[row].New);
        Assert.True(Rows[row].New.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Every_row_keeps_to_the_level_the_prompt_names(string row)
    {
        var text = Unwrapped(Rows[row].New);

        string[] words =
        [
            "Keep to the title's level, which the prompt names.",
            "At `rewrite`, or where the prompt says the board made the title up,",
            "At `tidy`, fix its spelling, grammar and length and leave it recognisably as written.",
            "At `locked`, leave it.",
            "Where the prompt names no level, read `titleLevel` and `titleStandIn` on `hatch api GET /api/issues/<KEY>`.",
        ];
        foreach (var phrase in words)
            Assert.Contains(phrase, text);
    }

    [Theory]
    [MemberData(nameof(HandfulOfWords))]
    public void The_epic_story_and_shaping_rows_still_ask_for_a_handful_of_words_at_rewrite(string row)
    {
        var text = Unwrapped(Rows[row].New);

        Assert.Contains("a title of a handful of words", text);
        Assert.DoesNotContain("one short line that names the change", text);
    }

    [Fact]
    public void The_shaping_row_titles_the_draft()
    {
        Assert.Contains("give the draft a title of a handful of words", Unwrapped(Rows["Shaping"].New));
    }

    [Fact]
    public void The_task_row_still_asks_for_one_short_line_that_names_the_change_at_rewrite()
    {
        var text = Unwrapped(Rows["Task"].New);

        Assert.Contains("give it a title of one short line that names the change.", text);
        Assert.DoesNotContain("a handful of words", text);
    }

    [Fact]
    public void The_epic_row_no_longer_tells_a_weave_by_its_letters()
    {
        Assert.DoesNotContain("Weave", Rows["Epic"].New);
        Assert.Contains("Weave: ", Rows["Epic"].Old);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void No_bullet_tells_the_session_to_give_the_ticket_a_title_without_the_level(string row)
    {
        var text = Unwrapped(Rows[row].New);

        // The bare asks the rows made before the level existed.
        foreach (var phrase in new[]
        {
            "- Give it a title", "- Give the draft a title", "Give it a title of a handful of words, the thing itself",
        })
            Assert.DoesNotContain(phrase, text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Nothing_but_the_title_words_changed(string row)
    {
        var before = Rows[row].Old.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet();
        var after = Rows[row].New.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

        // Every line the new text added is about the title level or is the epic and task rows' own rewrap of the sentence beside it.
        var added = after.Where(l => !before.Contains(l)).ToList();
        Assert.NotEmpty(added);
        Assert.True(added.Count <= 12, string.Join('\n', added));
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_added_words_name_no_board_column_repository_domain_or_person(string row)
    {
        var text = Unwrapped(Rows[row].New);
        var before = Unwrapped(Rows[row].Old);

        foreach (var phrase in new[] { "In Progress", "In Review", "To Do", "Backlog", "yeetsoft", "github.com", ".net", "@" })
        {
            if (!before.Contains(phrase, StringComparison.Ordinal))
                Assert.DoesNotContain(phrase, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_rows_that_title_what_a_session_files_are_left_as_they_are()
    {
        // The migration names four rows and no others: neither the final analysis nor the ambition pass.
        Assert.Equal(4, Rows.Count);
        Assert.Equal(4, new Probe().Forward.Count);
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
            // The SQL carries a JSON literal, and ExecuteSqlRawAsync reads braces as format
            // placeholders; escape them so the text reaches the database as written.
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
