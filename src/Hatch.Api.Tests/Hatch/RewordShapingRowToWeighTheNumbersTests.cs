using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock shaping row is reworded to weigh the area's numbers on
/// <c>DefaultPrompt</c> alone: a row a person has edited keeps its own wording,
/// and <c>Down</c> puts back only a row still saying the new text.
/// </summary>
public class RewordShapingRowToWeighTheNumbersTests
{
    /// <summary>The row as <see cref="SeedAreaShapingPlaybook"/> seeded it: this test's own frozen copy.</summary>
    private const string Old = """
        You are shaping one area of this ticket's project: drafting what its next levels should be, for
        a person to read. You write no code, you file nothing and you judge nothing.

        - Read this ticket's own comments and events first. A previous run may have been aborted
          partway; continue it rather than starting again, and if it ran to completion and only the
          status was left behind, say so and move it on.
        - Make one read: GET /api/issues/<KEY>/shaping, <KEY> being this ticket's own key. It answers
          area, the one you draft for, with its id, projectId, name, parentName, summary, note, level
          and goal; from, the level your drafts start above; capabilities, every one the area holds,
          lowest level first, each with its id, level, statement, howToTell, newest verdict and draft,
          true where a session placed it; levels, each level above from, with the name, meaning and
          proof that hold everywhere and, under ladder, what this project says of it; and events, what
          has happened to the area lately, newest first.
        - Then read as much of the repository as it takes to know what the area is today. The summary,
          the note and the capabilities say what people mean it to be; the code says what it does.
        - Draft the next two levels above from, or fewer where there is no honest case for more. Two
          to five capabilities a level. Never above 9.
        - Each draft has a short name, a statement, and a how-to-tell line another session could check.
        - Leave out what a level's ladder already lists as a standard capability. Raising the goal
          writes those.
        - Where the area already has drafts above from, work on those rather than beside them: change
          one, or remove it, instead of adding another that says nearly the same. Leave alone any whose
          words a person has changed. Where a draft's updatedAt is later than its createdAt, read
          GET /api/capabilities/<id>/events: a capability_edited or capability_named event by anyone
          but whoever added it marks its words as a person's.
        - Write a draft with POST /api/projects/<projectId>/capabilities, sending name, statement,
          howToTell, areaId and level. Change one with PATCH /api/capabilities/<id>, and remove one
          with DELETE /api/capabilities/<id>.
        - A refused write that says a level is within the area's goal means a person raised the goal
          meanwhile. Stop at that level and say so.
        - File no issue, ambition or pitch. Judge nothing: record no verdict. Change nothing at or
          below from.
        - Write this ticket's Specification, never its description: each draft and why, what was left
          out and why, and what the area would need from a person first.
        - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying how many drafts
          were written, then move this ticket to the column named at the end of this prompt.
        - Name no board, repository, domain or person: nothing said here may be true of only the
          installation this happens to run on.
        """;

    /// <summary>What the row says once reworded: this test's own copy, so an edit to the migration alone fails it.</summary>
    private const string Expected = """
        You are shaping one area of this ticket's project: drafting what its next levels should be, for
        a person to read. You write no code, you file nothing and you judge nothing.

        - Read this ticket's own comments and events first. A previous run may have been aborted
          partway; continue it rather than starting again, and if it ran to completion and only the
          status was left behind, say so and move it on.
        - Make one read: GET /api/issues/<KEY>/shaping, <KEY> being this ticket's own key. It answers
          area, the one you draft for, with its id, projectId, name, parentName, summary, note, level
          and goal; from, the level your drafts start above; capabilities, every one the area holds,
          lowest level first, each with its id, level, statement, howToTell, newest verdict and draft,
          true where a session placed it; numbers, how the product is doing, each with its name,
          day, value, sevenDaysBefore and twentyEightDaysBefore, and empty where nobody has posted
          any; levels, each level above from, with the name, meaning and proof that hold everywhere
          and, under ladder, what this project says of it; and events, what has happened to the area
          lately, newest first.
        - Then read as much of the repository as it takes to know what the area is today. The summary,
          the note and the capabilities say what people mean it to be; the code says what it does.
        - Weigh the numbers where there are any: a name's value beside the ones seven and
          twenty-eight days before it says whether the product is growing, flat or falling. Where a
          number changed a draft, name it in the Specification with its value and day. A number that
          is missing, or has no earlier value, says nothing: never treat it as a low one.
        - Draft the next two levels above from, or fewer where there is no honest case for more. Two
          to five capabilities a level. Never above 9.
        - Each draft has a short name, a statement, and a how-to-tell line another session could check.
        - Leave out what a level's ladder already lists as a standard capability. Raising the goal
          writes those.
        - Where the area already has drafts above from, work on those rather than beside them: change
          one, or remove it, instead of adding another that says nearly the same. Leave alone any whose
          words a person has changed. Where a draft's updatedAt is later than its createdAt, read
          GET /api/capabilities/<id>/events: a capability_edited or capability_named event by anyone
          but whoever added it marks its words as a person's.
        - Write a draft with POST /api/projects/<projectId>/capabilities, sending name, statement,
          howToTell, areaId and level. Change one with PATCH /api/capabilities/<id>, and remove one
          with DELETE /api/capabilities/<id>.
        - A refused write that says a level is within the area's goal means a person raised the goal
          meanwhile. Stop at that level and say so.
        - File no issue, ambition or pitch. Judge nothing: record no verdict. Change nothing at or
          below from.
        - Write this ticket's Specification, never its description: each draft and why, what was left
          out and why, and what the area would need from a person first.
        - Finish with no code: run hatch pr <KEY> --none "<reason>", the reason saying how many drafts
          were written, then move this ticket to the column named at the end of this prompt.
        - Name no board, repository, domain or person: nothing said here may be true of only the
          installation this happens to run on.
        """;

    [Fact]
    public void The_migration_carries_the_text_this_test_holds()
    {
        Assert.Equal(Old, RewordShapingRowToWeighTheNumbers.Stock);
        Assert.Equal(Old, SeedAreaShapingPlaybook.Stock);
        Assert.Equal(Expected, RewordShapingRowToWeighTheNumbers.Replaced);
        Assert.True(Expected.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_new_text_reads_the_numbers_and_names_the_ones_that_changed_a_draft()
    {
        Assert.Contains("numbers, how the product is doing, each with its name,", Expected);
        Assert.Contains("sevenDaysBefore and twentyEightDaysBefore", Expected);
        Assert.Contains("Weigh the numbers where there are any", Expected);
        Assert.Contains("name it in the Specification with its value and day", Expected);
        Assert.Contains("never treat it as a low one", Expected);
    }

    [Fact]
    public void The_new_text_changes_only_those_two_places_and_leaves_the_rest_word_for_word()
    {
        var old = Old.Split("\n");
        var now = Expected.Split("\n");
        var kept = old.Count(now.Contains);

        // Every line of the old text is still there, bar the three of the read bullet that were rewrapped.
        Assert.True(old.Length - kept <= 3, "more of the old text changed than the read bullet");
        Assert.Contains("- Draft the next two levels above from, or fewer where there is no honest case for more. Two", Expected);
        Assert.Contains("- Write this ticket's Specification, never its description: each draft and why, what was left", Expected);
    }

    [Fact]
    public void The_text_names_no_board_repository_domain_or_person()
    {
        Assert.DoesNotContain("http", Expected);
        Assert.DoesNotContain("github", Expected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".com", Expected);
        Assert.DoesNotContain(".net", Expected);
    }

    [Fact]
    public void Up_writes_the_default_prompt_alone_and_only_where_it_is_the_old_text()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("SET \"DefaultPrompt\" = $new$" + Expected + "$new$", sql);
        Assert.Contains("WHERE \"DefaultPrompt\" = $old$" + Old + "$old$", sql);
        Assert.DoesNotContain("\"Prompt\" =", sql.Replace("\"DefaultPrompt\" =", ""));
        Assert.DoesNotContain("UpdatedAt", sql);
    }

    [Fact]
    public void Down_puts_back_only_a_row_still_saying_the_new_text()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("SET \"DefaultPrompt\" = $old$" + Old + "$old$", sql);
        Assert.Contains("WHERE \"DefaultPrompt\" = $new$" + Expected + "$new$", sql);
        Assert.DoesNotContain("UpdatedAt", sql);
    }

    [SkippableFact]
    public async Task On_a_real_database_an_unedited_row_is_reworded_and_a_row_with_its_own_prompt_keeps_it()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (plain, edited, hand) = await SeedRowsAsync(db);

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToDictionaryAsync(p => p.Id);

        Assert.Equal(Expected, rows[plain].DefaultPrompt);
        Assert.Null(rows[plain].Prompt);

        // The row a person edited: their Prompt is untouched, and its default still moves on,
        // as it does for every earlier rewording.
        Assert.Equal("Our own shaping wording.", rows[edited].Prompt);
        Assert.Equal(Expected, rows[edited].DefaultPrompt);

        // A default somebody rewrote by hand matches neither text and is left as written.
        Assert.Equal("Somebody's own default.", rows[hand].DefaultPrompt);
    }

    [SkippableFact]
    public async Task On_a_real_database_down_restores_only_a_row_still_saying_the_new_text()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (plain, _, hand) = await SeedRowsAsync(db);

        await RunAsync(db, Probe.Forward);
        await RunAsync(db, Probe.Backward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToDictionaryAsync(p => p.Id);
        Assert.Equal(Old, rows[plain].DefaultPrompt);
        Assert.Equal("Somebody's own default.", rows[hand].DefaultPrompt);

        // A row that has since been edited away from the new text is not put back.
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        var again = await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Id == plain);
        again.DefaultPrompt = Expected + "\nMore.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(Expected + "\nMore.", (await db.Set<EfHatchPlaybook>().SingleAsync(p => p.Id == plain)).DefaultPrompt);
    }

    private static async Task<(int Plain, int Edited, int Hand)> SeedRowsAsync(HatchContext db)
    {
        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var review = new EfHatchStatus { Name = "Review", SortOrder = 40 };
        var other = new EfHatchStatus { Name = "Other", SortOrder = 50 };
        var third = new EfHatchStatus { Name = "Third", SortOrder = 55 };
        db.AddRange(breakdown, review, other, third, new EfHatchStatus { Name = "Done", SortOrder = 60, IsTerminal = true });
        await db.SaveChangesAsync();

        EfHatchPlaybook Row(int from, string? prompt, string defaultPrompt) => new()
        {
            FromStatusId = from,
            ToStatusId = review.Id,
            Types = "shaping",
            Shape = EfHatchPlaybook.AnyShape,
            Prompt = prompt,
            DefaultPrompt = defaultPrompt,
            Model = "opus",
            Effort = "high",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var plain = Row(breakdown.Id, null, Old);
        var edited = Row(other.Id, "Our own shaping wording.", Old);
        var hand = Row(third.Id, null, "Somebody's own default.");
        db.AddRange(plain, edited, hand);
        await db.SaveChangesAsync();
        return (plain.Id, edited.Id, hand.Id);
    }

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\u0000"))
            await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\u0000", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static RewordProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class RewordProbe : RewordShapingRowToWeighTheNumbers
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);

        public IReadOnlyList<MigrationOperation> Backward => Operations(Down);

        private IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> step)
        {
            var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
            step(builder);
            return builder.Operations;
        }
    }
}
