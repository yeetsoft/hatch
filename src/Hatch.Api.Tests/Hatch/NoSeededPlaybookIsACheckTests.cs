using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// No seeding migration turns a playbook into a check or denies it a tool, bar
/// the five that mean to (and <see cref="SeedDesignPlaybook"/>, which omits them on purpose, since its session writes files outside the tree): <see cref="SeedReflectionPlaybook"/>,
/// <see cref="SeedAmbitionPassPlaybook"/>, <see cref="SeedQuestionAnsweringPlaybook"/>
/// <see cref="SeedWorksOutChangesPlaybook"/> and <see cref="SeedAmbitionShapingPlaybook"/> deny their rows the tools that
/// edit the tree, so a reflection, an ambition pass, a question answer, a
/// change work-out and an ambition shaping judge and file rather than change. The review row still says
/// what <see cref="RewordReviewPlaybook"/> left it. <c>IsCheck</c> and
/// <c>DeniedTools</c> are columns whose defaults are the stock behaviour; a seed
/// that named <c>IsCheck</c> would make a fresh install differ from one that was
/// never seeded, and so would one that named <c>DeniedTools</c> on any row but
/// those five.
/// </summary>
public class NoSeededPlaybookIsACheckTests
{
    /// <summary>
    /// Runs under a plain <c>make test-api</c>: it reads the SQL each seeding
    /// migration emits and needs no database.
    /// </summary>
    [Fact]
    public void No_seeding_migration_names_IsCheck_and_only_the_reflection_ambition_and_question_answering_ones_name_DeniedTools()
    {
        var sql = string.Join("\n", Migrations.SelectMany(m => m.Forward));

        Assert.NotEmpty(sql);
        Assert.DoesNotContain("IsCheck", sql);

        var denying = Migrations.Where(m => m.Forward.Any(s => s.Contains("DeniedTools"))).ToList();
        Assert.Equal(
            [nameof(SeedReflectionPlaybook), nameof(SeedAmbitionPassPlaybook), nameof(SeedQuestionAnsweringPlaybook), nameof(SeedWorksOutChangesPlaybook), nameof(SeedAmbitionShapingPlaybook), nameof(SeedBrainstormPlaybook), nameof(SeedScreeningPlaybook), nameof(SeedAreaShapingPlaybook)],
            denying.Select(m => m.Name));
        // The screening row denies the same tools and four more, so it holds its own list.
        Assert.All(denying.Where(m => m.Name != nameof(SeedScreeningPlaybook)),
            m => Assert.Contains($"'{ExpectedDeniedTools}'::jsonb", string.Join("\n", m.Forward)));
        Assert.Contains($"'{ScreeningDeniedTools}'::jsonb", string.Join("\n", denying.Single(m => m.Name == nameof(SeedScreeningPlaybook)).Forward));
    }

    /// <summary>
    /// <see cref="SeedWorkPlaybooks"/> is not in <see cref="Migrations"/>: its copies name
    /// <c>IsCheck</c> and <c>DeniedTools</c> to carry a story row's own values across, and
    /// never a value of their own. Its breakdown row names neither, so it keeps the column defaults.
    /// </summary>
    [Fact]
    public void The_work_seeding_migration_names_IsCheck_and_DeniedTools_only_to_copy_them_from_a_story_row()
    {
        var statements = Sql(new SeedWorkPlaybooksProbe().Forward);

        Assert.Equal(2, statements.Count);
        Assert.DoesNotContain("IsCheck", statements[0]);
        Assert.DoesNotContain("DeniedTools", statements[0]);

        var copy = statements[1];
        // Read from the story row, and written back as it is read, with no literal in either place.
        Assert.Contains("p.\"MaxRunSeconds\", p.\"DeniedTools\", p.\"IsCheck\"", copy);
        Assert.Contains("\"DeniedTools\", \"IsCheck\", \"CreatedAt\"", copy);
        Assert.Matches(@"\""DeniedTools\"", \""IsCheck\"", now\(\), now\(\)\s+FROM chosen;", copy);
    }

    [SkippableFact]
    public async Task On_a_real_database_every_seeded_row_but_the_reflection_ambition_and_answering_ones_keep_the_column_defaults_and_the_review_row_is_the_reworded_one()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");

        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        // Stock names, which Playbooks joins on. The review status is added
        // here because the migration's own insert of it would trip the NOT NULL
        // bools EnsureCreated builds without defaults; with the row present its
        // guard skips it. Breakdown and Backlog are what SeedReflectionPlaybook
        // finds its transition by; without them it inserts nothing. The stock
        // In Progress, capitalised as SeedAmbitionPassPlaybook finds it, stands
        // beside the lowercase one for the same reason.
        db.AddRange(
            new EfHatchStatus { Name = "Breakdown", SortOrder = 5 },
            new EfHatchStatus { Name = "Backlog", SortOrder = 6 },
            new EfHatchStatus { Name = "inbox", SortOrder = 10 },
            new EfHatchStatus { Name = "todo", SortOrder = 20 },
            new EfHatchStatus { Name = "in progress", SortOrder = 30 },
            new EfHatchStatus { Name = "In Progress", SortOrder = 35 },
            new EfHatchStatus { Name = "review", SortOrder = 40 },
            new EfHatchStatus { Name = "done", SortOrder = 50, IsTerminal = true });
        await db.SaveChangesAsync();

        // RetireEpicStartPlaybook is left out on purpose: whether the epic-start
        // row goes depends on IsWip, which is that migration's own concern.
        foreach (var migration in Migrations)
            foreach (var sql in migration.Forward)
                await db.Database.ExecuteSqlRawAsync(sql);

        db.ChangeTracker.Clear();
        var rows = await db.Set<EfHatchPlaybook>().ToListAsync();

        // All over an empty list passes without checking anything.
        Assert.NotEmpty(rows);
        Assert.All(rows, p =>
        {
            Assert.False(p.IsCheck);
            if (p.Types != "reflection" && p.Types != "ambition" && p.Types != "brainstorm" && p.Types != "screening" && p.Types != "shaping")
                Assert.Null(p.DeniedTools);
        });

        var reflection = rows.Single(p => p.Types == "reflection");
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(reflection.DeniedTools));

        var brainstorm = rows.Single(p => p.Types == "brainstorm");
        Assert.Equal(reflection.FromStatusId, brainstorm.FromStatusId);
        Assert.NotEqual(brainstorm.FromStatusId, brainstorm.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(brainstorm.DeniedTools));

        var screening = rows.Single(p => p.Types == "screening");
        Assert.Equal(reflection.FromStatusId, screening.FromStatusId);
        Assert.Equal(brainstorm.ToStatusId, screening.ToStatusId);
        Assert.Equal([.. ExpectedRules, "WebFetch", "WebSearch", "Bash(curl *)", "Bash(wget *)"], EfHatchPlaybook.ReadDeniedTools(screening.DeniedTools));

        var shaping = rows.Single(p => p.Types == "shaping");
        Assert.Equal(reflection.FromStatusId, shaping.FromStatusId);
        Assert.Equal(brainstorm.ToStatusId, shaping.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(shaping.DeniedTools));

        var ambition = rows.Single(p => p.Types == "ambition" && !p.AnswersQuestions && !p.WorksOutChanges && !p.ShapesAmbition);
        Assert.Equal(ambition.FromStatusId, ambition.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(ambition.DeniedTools));

        var answering = rows.Single(p => p.AnswersQuestions);
        Assert.Equal("ambition", answering.Types);
        Assert.Equal(answering.FromStatusId, answering.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(answering.DeniedTools));

        var worksOutChanges = rows.Single(p => p.WorksOutChanges);
        Assert.Equal("ambition", worksOutChanges.Types);
        Assert.Equal(worksOutChanges.FromStatusId, worksOutChanges.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(worksOutChanges.DeniedTools));

        var shapesAmbition = rows.Single(p => p.ShapesAmbition);
        Assert.Equal("ambition", shapesAmbition.Types);
        Assert.NotEqual(shapesAmbition.FromStatusId, shapesAmbition.ToStatusId);
        Assert.Equal(reflection.FromStatusId, shapesAmbition.FromStatusId);
        Assert.Equal(reflection.ToStatusId, shapesAmbition.ToStatusId);
        Assert.Equal(ExpectedRules, EfHatchPlaybook.ReadDeniedTools(shapesAmbition.DeniedTools));

        var designs = rows.Single(p => p.Designs);
        Assert.Equal("", designs.Types);
        Assert.Equal("fable", designs.Model);
        Assert.Equal("max", designs.Effort);
        Assert.Null(designs.DeniedTools);
        Assert.Equal(reflection.FromStatusId, designs.FromStatusId);
        Assert.Equal(reflection.ToStatusId, designs.ToStatusId);

        var review = rows.Single(p => p.FromStatusId == p.ToStatusId && p.Types != "ambition");
        Assert.Equal(RewordReviewPlaybook.Stock, review.Prompt);
    }

    /// <summary>
    /// Every migration that writes a playbook row, in migration order. Only the
    /// <see cref="SqlOperation"/>s: the table itself already exists by the time
    /// they run.
    /// </summary>
    private static IEnumerable<(string Name, IReadOnlyList<string> Forward)> Migrations =>
    [
        (nameof(Playbooks), Sql(new PlaybooksProbe().Forward)),
        (nameof(SeedConflictPlaybook), Sql(new SeedConflictPlaybookProbe().Forward)),
        (nameof(RewordReviewPlaybook), Sql(new RewordReviewPlaybookProbe().Forward)),
        (nameof(SeedCloseoutPlaybook), Sql(new SeedCloseoutPlaybookProbe().Forward)),
        (nameof(VerifyEpicPlaybook), Sql(new VerifyEpicPlaybookProbe().Forward)),
        (nameof(SeedReflectionPlaybook), Sql(new SeedReflectionPlaybookProbe().Forward)),
        (nameof(SeedAmbitionPassPlaybook), Sql(new SeedAmbitionPassPlaybookProbe().Forward)),
        (nameof(SeedQuestionAnsweringPlaybook), Sql(new SeedQuestionAnsweringPlaybookProbe().Forward)),
        (nameof(SeedWorksOutChangesPlaybook), Sql(new SeedWorksOutChangesPlaybookProbe().Forward)),
        (nameof(SeedAmbitionShapingPlaybook), Sql(new SeedAmbitionShapingPlaybookProbe().Forward)),
        (nameof(SeedDesignPlaybook), Sql(new SeedDesignPlaybookProbe().Forward)),
        (nameof(SeedBrainstormPlaybook), Sql(new SeedBrainstormPlaybookProbe().Forward)),
        (nameof(SeedScreeningPlaybook), Sql(new SeedScreeningPlaybookProbe().Forward)),
        (nameof(SeedAreaShapingPlaybook), Sql(new SeedAreaShapingPlaybookProbe().Forward)),
    ];

    // Held here rather than read off the migration, so an edit to the migration
    // alone fails a test; SeedReflectionPlaybookTests, SeedAmbitionPassPlaybookTests, SeedQuestionAnsweringPlaybookTests, SeedWorksOutChangesPlaybookTests and SeedAmbitionShapingPlaybookTests hold the same list.
    private const string ExpectedDeniedTools =
        """["Edit","Write","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)"]""";

    private const string ScreeningDeniedTools =
        """["Edit","Write","NotebookEdit","Bash(git add *)","Bash(git commit *)","Bash(git push *)","Bash(git checkout *)","Bash(git switch *)","Bash(git reset *)","Bash(git restore *)","Bash(git stash *)","Bash(git merge *)","Bash(git rebase *)","Bash(git cherry-pick *)","Bash(git clean *)","WebFetch","WebSearch","Bash(curl *)","Bash(wget *)"]""";

    private static readonly string[] ExpectedRules =
    [
        "Edit", "Write", "NotebookEdit",
        "Bash(git add *)", "Bash(git commit *)", "Bash(git push *)", "Bash(git checkout *)",
        "Bash(git switch *)", "Bash(git reset *)", "Bash(git restore *)", "Bash(git stash *)",
        "Bash(git merge *)", "Bash(git rebase *)", "Bash(git cherry-pick *)", "Bash(git clean *)",
    ];

    private static IReadOnlyList<string> Sql(IReadOnlyList<MigrationOperation> operations) =>
        operations.OfType<SqlOperation>().Select(o => o.Sql).ToList();

    private static IReadOnlyList<MigrationOperation> Operations(Action<MigrationBuilder> step)
    {
        var builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        step(builder);
        return builder.Operations;
    }

    private sealed class PlaybooksProbe : Playbooks
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedConflictPlaybookProbe : SeedConflictPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class RewordReviewPlaybookProbe : RewordReviewPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedCloseoutPlaybookProbe : SeedCloseoutPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class VerifyEpicPlaybookProbe : VerifyEpicPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedReflectionPlaybookProbe : SeedReflectionPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedBrainstormPlaybookProbe : SeedBrainstormPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedScreeningPlaybookProbe : SeedScreeningPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedAreaShapingPlaybookProbe : SeedAreaShapingPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedWorkPlaybooksProbe : SeedWorkPlaybooks
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedAmbitionPassPlaybookProbe : SeedAmbitionPassPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedQuestionAnsweringPlaybookProbe : SeedQuestionAnsweringPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedWorksOutChangesPlaybookProbe : SeedWorksOutChangesPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedAmbitionShapingPlaybookProbe : SeedAmbitionShapingPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }

    private sealed class SeedDesignPlaybookProbe : SeedDesignPlaybook
    {
        public IReadOnlyList<MigrationOperation> Forward => Operations(Up);
    }
}
