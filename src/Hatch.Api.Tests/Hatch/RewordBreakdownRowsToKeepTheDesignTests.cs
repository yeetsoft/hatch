using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Reworded = Hatch.Api.Modules.Hatch.Migrations.RewordBreakdownRowsToKeepTheDesign;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The three stock breakdown rows now keep a <c>## Design</c> section word for
/// word, and the epic and story rows hand each child its part and its pictures.
/// Like <see cref="RewordStockRowsToKeepToTheTitleLevelTests"/> this guards and
/// writes <c>DefaultPrompt</c> alone - no row's own <c>Prompt</c> is read or
/// written, and <c>UpdatedAt</c> never moves. Each row is reworded and put back
/// on its own.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class RewordBreakdownRowsToKeepTheDesignTests
{
    /// <summary>A row by name: what it said, what it says now, and the constant its old text was copied from.</summary>
    private sealed record Reword(string Old, string New, string Source);

    private static readonly Dictionary<string, Reword> Rows = new()
    {
        ["Epic"] = new(
            Reworded.EpicStock, Reworded.EpicReplaced,
            RewordStockRowsToKeepToTheTitleLevel.EpicReplaced),
        ["Story"] = new(
            Reworded.StoryStock, Reworded.StoryReplaced,
            RewordStockRowsToKeepToTheTitleLevel.StoryReplaced),
        ["Task"] = new(
            Reworded.TaskStock, Reworded.TaskReplaced,
            RewordStockRowsToKeepToTheTitleLevel.TaskReplaced),
    };

    public static TheoryData<string> Every => new() { "Epic", "Story", "Task" };

    public static TheoryData<string> WithChildren => new() { "Epic", "Story" };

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
    public void Each_new_text_is_the_old_text_with_the_item_added_after_the_second_bullet(string row)
    {
        var old = Rows[row].Old.Split('\n').ToList();
        var now = Rows[row].New.Split('\n').ToList();
        var anchor = old.FindIndex(l => l.TrimStart().StartsWith("- Where the prompt shows that the description has changed", StringComparison.Ordinal));
        Assert.True(anchor >= 0);
        var next = old.FindIndex(anchor + 1, l => l.StartsWith("- ", StringComparison.Ordinal));

        var added = now.Count - old.Count;
        Assert.Equal(row == "Task" ? 3 : 4, added);
        Assert.Equal(old.Take(next), now.Take(next));
        Assert.Equal(old.Skip(next), now.Skip(next + added));

        var item = now.Skip(next).Take(added).ToList();
        Assert.StartsWith("- Where the Specification carries a `## Design` section", item[0].TrimStart(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Every_row_keeps_the_design_word_for_word_and_does_not_redraw_it(string row)
    {
        var text = Unwrapped(Rows[row].New);

        Assert.Contains("## Design", text);
        Assert.Contains("word for word", text);
        Assert.Contains("Do not redraw what it drew.", text);
        Assert.DoesNotContain("## Design", Unwrapped(Rows[row].Old));
    }

    [Theory]
    [MemberData(nameof(WithChildren))]
    public void The_epic_and_story_rows_give_each_child_its_part_and_its_pictures(string row)
    {
        var text = Unwrapped(Rows[row].New);

        Assert.Contains("![name](/api/images/<id>)", text);
        Assert.Contains("Give each child the part of the design it is for", text);
    }

    [Fact]
    public void The_task_row_mentions_no_child_in_its_item()
    {
        var old = Rows["Task"].Old.Split('\n').ToHashSet();
        var item = string.Join(' ', Rows["Task"].New.Split('\n').Where(l => !old.Contains(l)).Select(l => l.Trim()));

        Assert.Contains("## Design", item);
        Assert.DoesNotContain("child", item, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("![name]", item);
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
    public void The_migration_names_three_rows_and_no_others()
    {
        Assert.Equal(3, Rows.Count);
        Assert.Equal(3, new Probe().Forward.Count);
        Assert.Equal(3, new Probe().Backward.Count);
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
