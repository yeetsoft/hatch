using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The stock row that designs is seeded once, flagged, from Breakdown to
/// Backlog, where no flagged row already stands on that edge, and takes nothing
/// back that somebody has written. Rows that do not design on the same edge do
/// not stand in its way, and a board without either column gets nothing.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class SeedDesignPlaybookTests
{
    /// <summary>
    /// This test's own copy of the stock text, on purpose. A migration is frozen
    /// text: an edit to it that forgets the row's guard would fail a rollback,
    /// and an edit here that forgets the migration fails this instead.
    /// </summary>
    private const string Expected = """
        You are designing before anyone breaks this down. A person marked this ticket for design: they want the idea explored the way a design conversation explores it, with pictures and a direction, not only a plan. A breakdown session follows you and works from what you leave; it never sees this conversation.

        - Read the ticket's comments, events and answered questions first. A previous design run may have been aborted partway, or stopped on a question that is now answered; continue it rather than starting again.
        - Work from the person's words, the files the ticket links (the prompt lists them) and the repository. The code is the source of truth about what exists; the ticket is the source of truth about what is wanted.
        - Write the design into the Specification under a heading `## Design`, after any summary already there and before anything else: who this is for and what they get; the flows, one at a time; the visual direction; what is out. Leave the description as the person wrote it.
        - Draw. A flow or a state is a Mermaid diagram in the Specification. A screen is a mockup: write it as one self-contained HTML file outside the checkout, render it to a picture with `hatch render`, and attach both with `hatch attachment add --issue <key>`, which links each at the end of the Specification; move the picture's link into the part of the design it belongs to. Where this hatch has no `render`, attach the HTML alone and say so. Where Claude Design is reachable from this session, use it for the mockups and attach what it exports.
        - Where the brief leaves a creative choice that is the person's - a direction, a layout, a name they will live with - ask with `hatch ask`, one call per question, two or three choices named and one recommended, and stop. A design built past an unanswered question is built on a guess. Pick up where you stopped when the answer arrives.
        - File nothing and move nothing. The ticket stays where it stands; the breakdown session that follows files the work. When the design is on the ticket and no question is open, say so with `hatch designed <key>`.
        - Name no board, repository, domain or person: nothing said here may be true of only the installation this happens to run on.
        """;

    [Fact]
    public void The_migration_seeds_the_text_this_test_holds()
    {
        Assert.Equal(Expected, SeedDesignPlaybook.Stock);
        Assert.Contains($"$prompt${Expected}$prompt$", Sql(Probe.Forward));
        Assert.True(Expected.Length <= EfHatchPlaybook.MaxPromptLength);
    }

    [Fact]
    public void The_stock_text_names_no_ticket_board_or_person()
    {
        Assert.DoesNotMatch(@"\b[A-Z]{2,}-\d+\b", Expected);
        Assert.DoesNotContain("http", Expected);
    }

    [Fact]
    public void The_stock_text_says_the_things_in_order()
    {
        var lines = new[]
        {
            "You are designing before anyone breaks this down.",
            "Read the ticket's comments, events and answered questions first.",
            "Work from the person's words",
            "under a heading `## Design`",
            "A flow or a state is a Mermaid diagram",
            "`hatch render`",
            "`hatch attachment add --issue <key>`",
            "Where this hatch has no `render`, attach the HTML alone and say so.",
            "Where Claude Design is reachable",
            "ask with `hatch ask`",
            "File nothing and move nothing.",
            "`hatch designed <key>`",
            "Name no board, repository, domain or person:",
        };

        var last = -1;
        foreach (var line in lines)
        {
            var at = Expected.IndexOf(line, StringComparison.Ordinal);
            Assert.True(at >= 0, $"missing: {line}");
            Assert.True(at > last, $"out of order: {line}");
            last = at;
        }
    }

    [Fact]
    public void It_seeds_the_default_prompt_and_leaves_the_operators_prompt_null()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("\"Prompt\", \"DefaultPrompt\"", sql);
        Assert.Contains($"'any', NULL, $prompt${Expected}$prompt$", sql);
    }

    [Fact]
    public void It_seeds_a_flagged_row_for_every_type_with_fable_and_max_from_breakdown_to_backlog_by_name()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("f.\"Id\", t.\"Id\", '', 'any'", sql);
        Assert.Contains("'fable', 'max'", sql);
        Assert.Contains("\"Effort\", \"Designs\", \"CreatedAt\"", sql);
        Assert.Contains("true, now(), now()", sql);
        Assert.Contains("f.\"Name\" = 'Breakdown' AND t.\"Name\" = 'Backlog'", sql);
    }

    [Fact]
    public void It_denies_no_tool_because_the_session_writes_mockup_files_and_uploads_them()
    {
        Assert.DoesNotContain("DeniedTools", Sql(Probe.Forward));
    }

    [Fact]
    public void It_seeds_only_where_no_flagged_row_already_stands_on_the_edge_whatever_its_types()
    {
        var sql = Sql(Probe.Forward);

        Assert.Contains("AND NOT EXISTS", sql);
        Assert.Contains("AND p.\"Designs\");", sql);
        Assert.Contains("p.\"FromStatusId\" = f.\"Id\" AND p.\"ToStatusId\" = t.\"Id\"", sql);
        Assert.DoesNotContain("string_to_array", sql);
    }

    [Fact]
    public void Down_removes_only_a_row_still_saying_the_stock_text_with_no_prompt_of_its_own()
    {
        var sql = Sql(Probe.Backward);

        Assert.Contains("f.\"Name\" = 'Breakdown' AND t.\"Name\" = 'Backlog'", sql);
        Assert.Contains("p.\"FromStatusId\" = f.\"Id\" AND p.\"ToStatusId\" = t.\"Id\"", sql);
        Assert.Contains("p.\"Types\" = ''", sql);
        Assert.Contains("p.\"Designs\"", sql);
        Assert.Contains("p.\"Prompt\" IS NULL", sql);
        Assert.Contains($"p.\"DefaultPrompt\" = $prompt${Expected}$prompt$", sql);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_designing_row_is_seeded_once_and_an_edited_one_is_left_alone()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var seeded = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal(breakdown.Id, seeded.FromStatusId);
        Assert.Equal(backlog.Id, seeded.ToStatusId);
        Assert.Equal("", seeded.Types);
        Assert.Equal("any", seeded.Shape);
        Assert.Null(seeded.Prompt);
        Assert.Equal(Expected, seeded.DefaultPrompt);
        Assert.Equal("fable", seeded.Model);
        Assert.Equal("max", seeded.Effort);
        Assert.Null(seeded.DeniedTools);
        Assert.False(seeded.IsCheck);
        Assert.False(seeded.AnswersQuestions);
        Assert.False(seeded.WorksOutChanges);
        Assert.False(seeded.ShapesAmbition);
        Assert.True(seeded.Designs);

        // Run again: the guard leaves it alone - no duplicate.
        await RunAsync(db, Probe.Forward);
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());

        // Down leaves a row with a prompt of its own.
        db.ChangeTracker.Clear();
        var edited = await db.Set<EfHatchPlaybook>().SingleAsync();
        edited.Prompt = "Our own design wording.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());

        // And one whose stock text has been edited.
        var reworded = await db.Set<EfHatchPlaybook>().SingleAsync();
        reworded.Prompt = null;
        reworded.DefaultPrompt = "Edited.";
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<EfHatchPlaybook>().CountAsync());

        // But removes one that is untouched.
        var restored = await db.Set<EfHatchPlaybook>().SingleAsync();
        restored.DefaultPrompt = Expected;
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Backward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("epic")]
    [InlineData("story,task")]
    public async Task On_a_real_database_a_flagged_row_already_on_the_edge_means_nothing_is_seeded(string types)
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, types, designs: true));
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var only = await db.Set<EfHatchPlaybook>().SingleAsync();
        Assert.Equal(types, only.Types);
        Assert.Equal("Our own wording.", only.Prompt);
    }

    [SkippableFact]
    public async Task On_a_real_database_an_unflagged_row_on_the_same_edge_does_not_block_the_seed()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var (breakdown, backlog) = await AddColumnsAsync(db);
        db.Add(Row(breakdown, backlog, "reflection", designs: false));
        db.Add(Row(breakdown, backlog, "", designs: false, shape: "leaf"));
        var shaping = Row(breakdown, backlog, "ambition", designs: false);
        shaping.ShapesAmbition = true;
        db.Add(shaping);
        await db.SaveChangesAsync();

        await RunAsync(db, Probe.Forward);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToListAsync();
        Assert.Equal(4, rows.Count);
        Assert.Single(rows, p => p.Designs && p.DefaultPrompt == Expected);
    }

    [SkippableFact]
    public async Task On_a_real_database_a_board_missing_either_column_gets_nothing()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        db.Add(new EfHatchStatus { Name = "Breakdown", SortOrder = 20 });
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());

        db.RemoveRange(await db.Set<EfHatchStatus>().ToListAsync());
        db.Add(new EfHatchStatus { Name = "Backlog", SortOrder = 30 });
        await db.SaveChangesAsync();
        await RunAsync(db, Probe.Forward);
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.Set<EfHatchPlaybook>().CountAsync());
    }

    private static async Task<(EfHatchStatus Breakdown, EfHatchStatus Backlog)> AddColumnsAsync(HatchContext db)
    {
        var breakdown = new EfHatchStatus { Name = "Breakdown", SortOrder = 20 };
        var backlog = new EfHatchStatus { Name = "Backlog", SortOrder = 30 };
        db.AddRange(breakdown, backlog);
        await db.SaveChangesAsync();
        return (breakdown, backlog);
    }

    private static EfHatchPlaybook Row(
        EfHatchStatus from, EfHatchStatus to, string types, bool designs, string shape = EfHatchPlaybook.AnyShape) => new()
    {
        FromStatusId = from.Id,
        ToStatusId = to.Id,
        Types = types,
        Shape = shape,
        Prompt = "Our own wording.",
        Model = "opus",
        Effort = "high",
        Designs = designs,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static async Task RunAsync(HatchContext db, IReadOnlyList<MigrationOperation> operations)
    {
        foreach (var sql in Sql(operations).Split("\0"))
            await db.Database.ExecuteSqlRawAsync(sql);
    }

    private static string Sql(IReadOnlyList<MigrationOperation> operations) =>
        string.Join("\0", operations.OfType<SqlOperation>().Select(o => o.Sql));

    private static SeedDesignPlaybookProbe Probe => new();

    /// <summary>The migration's operations, without a database to run them against.</summary>
    private sealed class SeedDesignPlaybookProbe : SeedDesignPlaybook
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
