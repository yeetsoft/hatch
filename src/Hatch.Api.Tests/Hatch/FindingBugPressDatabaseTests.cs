using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <em>File a bug</em> pressed twice in a chat run, and once from the web page at the same moment, files one bug: all
/// three wait on the finding's advisory lock, and the two that lose read the bug the first stored and file nothing.
///
/// <para><b>These run against a real Postgres, and skip without one.</b> The guarantee is a Postgres advisory lock,
/// which EF's in-memory provider cannot take. Point <c>HATCH_TEST_DATABASE_URL</c> at a scratch database, or run
/// <c>make test-api-db</c>. Each call has a context of its own, as each request does.</para>
/// </summary>
public class FindingBugPressDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task TwoPressesAndTheWebPageAtOnce_FileOneBug()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - the guard is a Postgres advisory lock.");
        var connectionString = await HatchDatabase.PrepareAsync();

        await using var seed = Open(connectionString);
        var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        seed.AddRange(project, new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await seed.SaveChangesAsync();
        var finding = new EfHatchGooseFinding
        {
            Check = "ready-unclaimed", Subject = "AER", Token = "AER", ProjectId = project.Id,
            BeganAt = Now.AddHours(-1), OpenedAt = Now.AddMinutes(-30), Sentence = "Ready work is waiting.",
            Evidence = GooseFindingEvidence.Write([new("ready", "3 issues")]),
        };
        seed.GooseFindings.Add(finding);
        await seed.SaveChangesAsync();

        var ann = new EfPerson { Id = Guid.NewGuid(), Name = "Ann", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        // One in-memory store of people, a context of its own for each call.
        var appOptions = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using (var people = new AppDbContext(appOptions))
        {
            people.People.Add(ann);
            await people.SaveChangesAsync();
        }

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contexts = new List<HatchContext>();

        Task<string> Press()
        {
            var db = Open(connectionString);
            contexts.Add(db);
            var finisher = new FindingFinisher(db, Filer(db), RosterSeed.For(db, new AppDbContext(appOptions)), Options.Create(new AuthOptions()));
            var row = new EfHatchChatWaitingRunItem { Kind = WaitingKinds.GooseFinding, State = EfHatchChatWaitingRunItem.Sent, Basis = finding.Id.ToString() };
            return Task.Run(async () =>
            {
                await go.Task;
                return (await finisher.FinishAsync(row, "bug", ann.Id, default)).GetType().Name;
            });
        }

        Task<string> Web()
        {
            var db = Open(connectionString);
            contexts.Add(db);
            var caller = new MergeCheckControllerTests.StubCallerIdentity
            {
                Person = new EfPerson { Name = "Nathan", CreatedAt = Now, UpdatedAt = Now },
            };
            var controller = new GooseFindingBugController(
                db, new RankService(db), new StubActorDirectory(), TestClaims.With(), caller, new FakeTimeProvider(Now),
                Options.Create(new HatchOptions())) { ControllerContext = new ControllerContext() };
            return Task.Run(async () =>
            {
                await go.Task;
                return (await controller.PostBug(finding.Id, null, default)).Value is null ? "Refused" : "Answered";
            });
        }

        var calls = new[] { Press(), Press(), Web() };
        go.SetResult();
        var outcomes = await Task.WhenAll(calls);

        // One press (or the page) filed it; the others were told it was filed, or answered the bug.
        Assert.DoesNotContain("Refused", outcomes);
        await using var read = Open(connectionString);
        var bug = Assert.Single(await read.Issues.AsNoTracking().Where(i => i.Type == "bug").ToListAsync());
        Assert.Equal(bug.Id, (await read.GooseFindings.AsNoTracking().SingleAsync()).BugIssueId);
        Assert.Single(await read.IssueEvents.Where(e => e.IssueId == bug.Id && e.Kind == EfHatchIssueEvent.Created).ToListAsync());

        foreach (var db in contexts) await db.DisposeAsync();
    }

    private static FindingBugFiler Filer(HatchContext db) =>
        new(db, new RankService(db), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now), Options.Create(new HatchOptions()));

    private static HatchContext Open(string connectionString) =>
        new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options);
}
