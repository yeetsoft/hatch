using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A brainstorm, a reflection, a screening or a shaping standing in the breakdown column is aimed at the
/// review column where a row naming its type runs there, and every other ticket
/// is aimed at the next column as it always was (HA-3553). Driven through the
/// scan, which is where the aim is chosen.
///
/// <para>On Postgres, as <see cref="BriefIsTheSpecificationTests"/> is: they point at
/// <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and recreated.</para>
/// </summary>
public class ReviewReachScanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - the scan reads a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    private const string ReviewModel = "opus";
    private const string BacklogModel = "sonnet";

    [SkippableFact]
    public async Task ABrainstormAndAReflectionInBreakdown_AreAimedAtReview_AndAStoryStillAtBacklog()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var h = await SeedAsync(reviewRow: "brainstorm,reflection,screening,shaping");

        var scan = await ScanAsync(h.ConnectionString);
        var byTitle = scan.Rows.ToDictionary(r => r.Issue.Title);

        Assert.Equal(h.Review.Id, byTitle["a brainstorm"].To!.Id);
        Assert.Equal(ReviewModel, byTitle["a brainstorm"].Model);
        Assert.Equal(h.Review.Id, byTitle["a reflection"].To!.Id);
        Assert.Equal(ReviewModel, byTitle["a reflection"].Model);
        Assert.Equal(h.Review.Id, byTitle["a screening"].To!.Id);
        Assert.Equal(ReviewModel, byTitle["a screening"].Model);
        Assert.Equal(h.Review.Id, byTitle["a shaping"].To!.Id);
        Assert.Equal(ReviewModel, byTitle["a shaping"].Model);

        Assert.Equal(h.Backlog.Id, byTitle["a story"].To!.Id);
        Assert.Equal(BacklogModel, byTitle["a story"].Model);
    }

    [SkippableFact]
    public async Task ABrainstormWithOnlyABreakdownToBacklogRow_KeepsItsBacklogRoute()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var h = await SeedAsync(reviewRow: null);

        var scan = await ScanAsync(h.ConnectionString);
        var byTitle = scan.Rows.ToDictionary(r => r.Issue.Title);

        Assert.Equal(h.Backlog.Id, byTitle["a brainstorm"].To!.Id);
        Assert.Equal(BacklogModel, byTitle["a brainstorm"].Model);
        Assert.Equal(h.Backlog.Id, byTitle["a reflection"].To!.Id);
        Assert.Equal(h.Backlog.Id, byTitle["a screening"].To!.Id);
        Assert.Equal(h.Backlog.Id, byTitle["a shaping"].To!.Id);
    }

    [SkippableFact]
    public async Task AReviewEdgeRowWithEmptyTypes_DoesNotTakeABrainstorm()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var h = await SeedAsync(reviewRow: "");

        var scan = await ScanAsync(h.ConnectionString);
        var byTitle = scan.Rows.ToDictionary(r => r.Issue.Title);

        Assert.Equal(h.Backlog.Id, byTitle["a brainstorm"].To!.Id);
        Assert.Equal(BacklogModel, byTitle["a brainstorm"].Model);
    }

    private static Task<Scan> ScanAsync(string connectionString) =>
        Run(connectionString);

    private static async Task<Scan> Run(string connectionString)
    {
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
        return await new Dispatch(db, new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now))
            .ScanAsync(new ScanCaller("test"), 0, null, null, RepositoryDeclaration.Undeclared, false, default);
    }

    private sealed record Seeded(string ConnectionString, EfHatchStatus Backlog, EfHatchStatus Review);

    /// <summary>
    /// Breakdown, Backlog, Doing, Review, Done; a row from Breakdown to Backlog for stories
    /// and the four types, and one from Breakdown to Review where <paramref name="reviewRow"/>
    /// gives its types; one issue of each type and a story in Breakdown.
    /// </summary>
    private static async Task<Seeded> SeedAsync(string? reviewRow)
    {
        var connectionString = await HatchDatabase.PrepareAsync();
        await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);

        var breakdown = new EfHatchStatus { Name = "breakdown", SortOrder = 10 };
        var backlog = new EfHatchStatus { Name = "backlog", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "doing", SortOrder = 30, IsWip = true, IsImplementation = true };
        var review = new EfHatchStatus { Name = "review", SortOrder = 35, IsWip = true };
        var done = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
        db.AddRange(breakdown, backlog, doing, review, done);

        var project = new EfHatchProject { Key = "AER", Name = "Alpha", CreatedAt = Now.AddDays(-90) };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        EfHatchPlaybook Playbook(int from, int to, string types, string model) => new()
        {
            FromStatusId = from, ToStatusId = to, Types = types, Shape = "any", Prompt = "do the thing", Model = model, Effort = "high",
            DeniedTools = EfHatchPlaybook.WriteDeniedTools(null), CreatedAt = Now, UpdatedAt = Now,
        };
        db.Playbooks.Add(Playbook(breakdown.Id, backlog.Id, "story,brainstorm,reflection,screening,shaping", BacklogModel));
        db.Playbooks.Add(Playbook(backlog.Id, doing.Id, "", BacklogModel));
        db.Playbooks.Add(Playbook(doing.Id, review.Id, "", BacklogModel));
        if (reviewRow is not null) db.Playbooks.Add(Playbook(breakdown.Id, review.Id, reviewRow, ReviewModel));

        var number = 0;
        var rank = 0L;
        foreach (var (type, title) in new[] { ("brainstorm", "a brainstorm"), ("reflection", "a reflection"), ("screening", "a screening"), ("shaping", "a shaping"), ("story", "a story") })
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, Description = "d", Specification = "s",
                StatusId = breakdown.Id, Rank = 1024L * ++rank, CreatedBy = "bo", CreatedAt = Now.AddDays(-30), UpdatedAt = Now.AddDays(-1),
            });

        await db.SaveChangesAsync();
        return new Seeded(connectionString, backlog, review);
    }
}
