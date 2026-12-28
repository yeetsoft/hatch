using System.Data.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The part's proposals where a database holds them: two presses at once do it once, and a pass that ends
/// plans its proposals in its own transaction. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.
/// </summary>
public class PartProposalsDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private const string Kind = SetHumanWork.Name;

    [SkippableFact(Timeout = 120_000)]
    public async Task TwoPressesAtOnce_DoItOnce()
    {
        await using var h = await NewAsync();
        var id = await h.ProposeAsync();

        var presses = await Task.WhenAll(Enumerable.Range(0, 4).Select(async i =>
        {
            await using var db = h.Connect();
            return await h.Proposals(db).PressAsync(id, h.Ann.Id, "Ann", PartProposals.Do, default);
        }));

        Assert.Equal(1, presses.Count(p => p.Case == PartPressCase.Done));
        Assert.Equal(3, presses.Count(p => p.Case == PartPressCase.NotOpen));
        await using var read = h.Connect();
        var events = await read.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync();
        Assert.Equal("Ann", Assert.Single(events).Actor);
        Assert.Equal(EfHatchPartProposal.Pressed, (await read.PartProposals.SingleAsync()).State);
    }

    /// <summary>
    /// A press that read the proposal while it was open, and then finds the ticket already as asked, lost the race:
    /// somebody else ended the proposal, so it says that, not that the proposal went stale.
    /// </summary>
    [SkippableFact(Timeout = 120_000)]
    public async Task ALosingPress_ThatFindsTheTicketAlreadyAsAsked_AnswersNotOpen()
    {
        await using var h = await NewAsync();
        var id = await h.ProposeAsync();

        PartPressResult? winner = null;
        var between = new BetweenReads(async () =>
        {
            await using var db = h.Connect();
            winner = await h.Proposals(db).PressAsync(id, h.Ann.Id, "Ann", PartProposals.Do, default);
        });

        PartPressResult loser;
        await using (var db = h.Connect(between))
            loser = await h.Proposals(db).PressAsync(id, h.Ann.Id, "Ann", PartProposals.Do, default);

        Assert.Equal(PartPressCase.Done, winner?.Case);
        Assert.Equal(PartPressCase.NotOpen, loser.Case);
        await using var read = h.Connect();
        var events = await read.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged).ToListAsync();
        Assert.Equal("Ann", Assert.Single(events).Actor);
        Assert.Equal(EfHatchPartProposal.Pressed, (await read.PartProposals.SingleAsync()).State);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task TwoUndosAtOnce_PutItBackOnce()
    {
        await using var h = await NewAsync();
        await h.LevelAsync(EfHatchPartLevel.Do);
        var id = await h.ProposeAsync();

        var undos = await Task.WhenAll(Enumerable.Range(0, 3).Select(async i =>
        {
            await using var db = h.Connect();
            return await h.Proposals(db).UndoAsync(id, h.Ann.Id, "Ann", default);
        }));

        Assert.Equal(1, undos.Count(p => p.Case == PartPressCase.Done));
        await using var read = h.Connect();
        Assert.Null((await read.Issues.SingleAsync()).HumanWork);
        Assert.Equal(["Chief of Staiff, for Ada", "Ann"], (await read.IssueEvents.Where(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged)
            .OrderBy(e => e.Id).Select(e => e.Actor).ToListAsync()).ToArray());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APassThatEnds_PlansItsProposalsInItsTransaction_AndItsWhyNamesWhatWasDropped()
    {
        await using var h = await NewAsync();
        var pass = await h.TakenPassAsync();

        var end = await h.EndAsync(pass, $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{Kind}}","ticket":"AER-1","reason":"a person must"},{"kind":"{{Kind}}","ticket":"AER-1","reason":"again"},{"kind":"{{Kind}}","ticket":"AER-9","reason":"none"}],"read":[]}""");

        Assert.Equal("done", end.Outcome);
        Assert.Contains($"{Kind} on AER-1: already proposed", end.Why);
        Assert.Contains($"{Kind} on AER-9: there is no such ticket", end.Why);
        await using var read = h.Connect();
        var row = await read.PartProposals.SingleAsync();
        Assert.Equal((pass, "a person must", EfHatchPartProposal.Open), (row.PassId, row.Reason, row.State));
        Assert.Equal(end.Why, (await read.PartPasses.SingleAsync(p => p.Id == pass)).Why);
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APassThatAsksToReadFirst_PlansNothing_UntilItsLongerLookEnds()
    {
        await using var h = await NewAsync();
        var glance = await h.TakenPassAsync();
        var answer = $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{Kind}}","ticket":"AER-1","reason":"r"}],"read":["AER-1"]}""";

        var first = await h.EndAsync(glance, answer);

        Assert.True(first.LongerLook);
        await using (var read = h.Connect()) Assert.Empty(await read.PartProposals.ToListAsync());

        Assert.Equal(glance, (await h.Runner().Next(0, default)).Value!.Id);
        var second = await h.EndAsync(glance, answer, EfHatchPartPass.Look);

        Assert.Equal("done", second.Outcome);
        await using var after = h.Connect();
        Assert.Single(await after.PartProposals.ToListAsync());
    }

    [SkippableFact(Timeout = 120_000)]
    public async Task APassThatEnds_AtADoLevel_ActsUnderThePartsName_AndARefusedAnswerActsOnNothing()
    {
        await using var h = await NewAsync();
        await h.LevelAsync(EfHatchPartLevel.DoAndReport);

        var refused = await h.TakenPassAsync();
        var bad = await h.EndAsync(refused, $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{Kind}}","ticket":"AER-1","reason":"r"}],"read":[],"extra":1}""");
        Assert.Equal("refused", bad.Outcome);
        await using (var read = h.Connect())
        {
            Assert.Null((await read.Issues.SingleAsync()).HumanWork);
            Assert.Empty(await read.PartProposals.ToListAsync());
        }

        var good = await h.TakenPassAsync();
        await h.EndAsync(good, $$"""{"notebook":[],"say":[],"propose":[{"kind":"{{Kind}}","ticket":"AER-1","reason":"r"}],"read":[]}""");

        await using var after = h.Connect();
        Assert.True((await after.Issues.SingleAsync()).HumanWork);
        Assert.Equal("Chief of Staiff, for Ada", (await after.IssueEvents.SingleAsync(e => e.Kind == EfHatchIssueEvent.HumanWorkChanged)).Actor);
        Assert.Equal(EfHatchPartProposal.DoneAlone, (await after.PartProposals.SingleAsync()).State);
    }

    /// <summary>A press the move itself refuses: the claim goes with the transaction, so the proposal is open again.</summary>
    [SkippableFact(Timeout = 120_000)]
    public async Task APressTheMoveRefuses_RollsItsClaimBack()
    {
        await using var h = await NewAsync();
        await h.AmbitionAsync();
        long id;
        await using (var db = h.Connect())
        {
            await h.Proposals(db).PlanAsync(1, [new PartProposal(StartAmbition.Name, "AER-2", "ready")], Now, default);
            id = (await db.PartProposals.SingleAsync()).Id;
        }

        await using (var db = h.Connect())
        {
            var pressed = await h.Proposals(db).PressAsync(id, h.Ann.Id, "Ann", PartProposals.Do, default);

            Assert.Equal(PartPressCase.Refused, pressed.Case);
            Assert.Equal(EfHatchPartProposal.Open, pressed.Proposal!.State);
        }

        await using var read = h.Connect();
        var row = await read.PartProposals.SingleAsync();
        Assert.Equal((EfHatchPartProposal.Open, null, null, null), (row.State, row.EndedAt, row.EndedBy, row.ActedForId));
        Assert.Equal("to do", (await read.Issues.Include(i => i.Status).SingleAsync(i => i.Number == 2)).Status!.Name);
    }

    /// <summary>A move saves itself, inside the pass's own transaction, and its arguments and basis survive the database.</summary>
    [SkippableFact(Timeout = 120_000)]
    public async Task APassThatEnds_AtADoLevel_MovesACard_AndAnUndoPutsItBack()
    {
        await using var h = await NewAsync();
        await h.AmbitionAsync();
        await h.LevelAsync(EfHatchPartLevel.Do, ReorderCard.Name);
        var pass = await h.TakenPassAsync();

        await h.EndAsync(pass, """{"notebook":[],"say":[],"propose":[{"kind":"reorder-card","ticket":"AER-2","reason":"r","with":{"place":"top"}}],"read":[]}""");

        long id;
        await using (var read = h.Connect())
        {
            Assert.Equal([2, 1], await read.Issues.OrderBy(i => i.Rank).Select(i => i.Number).ToListAsync());
            var row = await read.PartProposals.SingleAsync();
            Assert.Equal(EfHatchPartProposal.DoneAlone, row.State);
            id = row.Id;
        }

        await using (var db = h.Connect())
            Assert.Equal(PartPressCase.Done, (await h.Proposals(db).UndoAsync(id, h.Ann.Id, "Ann", default)).Case);

        await using var after = h.Connect();
        Assert.Equal([1, 2], await after.Issues.OrderBy(i => i.Rank).Select(i => i.Number).ToListAsync());
    }

    /// <summary>
    /// A proposal about a finding has no ticket, and its press files the bug before it claims the proposal, on the filer's
    /// own connection and lock. Four presses at once file one bug, and none is refused.
    /// </summary>
    [SkippableFact(Timeout = 120_000)]
    public async Task ABugForAFinding_PressedFourTimesAtOnce_IsFiledOnce()
    {
        await using var h = await NewAsync();
        long finding;
        await using (var db = h.Connect())
        {
            // The seed filed AER-1 by hand, so the project's next number is told to follow it.
            var project = await db.Projects.SingleAsync();
            project.NextIssueNumber = 2;
            var row = new EfHatchGooseFinding
            {
                Check = "train-ready", Subject = "AER", Token = "AER-1", ProjectId = project.Id,
                BeganAt = Now.AddHours(-2), OpenedAt = Now.AddHours(-1), Sentence = "a head has stood ready",
            };
            db.GooseFindings.Add(row);
            await db.SaveChangesAsync();
            finding = row.Id;

            Assert.Null(await h.ProposalsWithFiler(db).PlanAsync(
                1, [new PartProposal(FileBug.Name, PartSubjects.OfFinding(finding), "r")], Now, default));
        }

        long id;
        await using (var db = h.Connect())
        {
            var proposed = await db.PartProposals.SingleAsync();
            Assert.Equal((null, PartSubjects.OfFinding(finding), 0L), (proposed.IssueId, proposed.Subject, proposed.StatusIdAtProposal));
            id = proposed.Id;
        }

        var presses = await Task.WhenAll(Enumerable.Range(0, 4).Select(async i =>
        {
            await using var db = h.Connect();
            return await h.ProposalsWithFiler(db).PressAsync(id, h.Ann.Id, "Ann", PartProposals.Do, default);
        }));

        Assert.All(presses, p => Assert.True(p.Case is PartPressCase.Done or PartPressCase.NotOpen or PartPressCase.Stale, $"{p.Case}: {p.Why}"));
        await using var read = h.Connect();
        var bug = await read.Issues.SingleAsync(i => i.Type == "bug");
        Assert.Equal(("Ann", "Merge train standing behind AER-1"), (bug.CreatedBy, bug.Title));
        Assert.Equal(bug.Id, (await read.GooseFindings.SingleAsync()).BugIssueId);
        Assert.NotEqual(EfHatchPartProposal.Open, (await read.PartProposals.SingleAsync()).State);
    }

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the rules here are the database's. " +
            "Run `make test-api-db`, or point the variable at a scratch database that may be dropped.");

        var h = new Harness(await HatchDatabase.PrepareAsync());
        await h.SeedAsync();
        return h;
    }

    private sealed class Harness(string connectionString) : IAsyncDisposable
    {
        private readonly List<HatchContext> open = [];
        private readonly DbContextOptions<AppDbContext> peopleOptions =
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        public DbContextOptions<HatchContext> Options { get; } = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;

        public FakeTimeProvider Time { get; } = new(Now);

        public EfApiKey Key { get; } = new() { Id = Guid.NewGuid(), Name = "runner-one", Prefix = "hatch_ak_000", Hash = new byte[32], CreatedAt = Now };

        public EfPerson Ann { get; } = new() { Name = "Ann", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };

        public EfPerson Ada { get; } = new() { Name = "Ada", Role = PersonRole.Admin, CreatedAt = Now, UpdatedAt = Now };

        public HatchContext Connect(IInterceptor? interceptor = null)
        {
            var options = interceptor is null
                ? Options
                : new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).AddInterceptors(interceptor).Options;
            var db = new HatchContext(options);
            lock (open) open.Add(db);
            return db;
        }

        /// <summary>The rules over <paramref name="db"/>, with a roster on a context of its own over the same people.</summary>
        public PartProposals Proposals(HatchContext db) => PartTestWorld.Proposals(db, Time, new AppDbContext(peopleOptions));

        /// <summary>The rules with the filer a bug for a finding is filed by.</summary>
        public PartProposals ProposalsWithFiler(HatchContext db)
        {
            var actors = new StubActorDirectory();
            return new PartProposals(
                db, Chat.RosterSeed.For(db, new AppDbContext(peopleOptions)), Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = false }),
                Time, PartTestWorld.Moves(db, Time), actors,
                filer: new FindingBugFiler(db, new RankService(db), actors, TestClaims.With(), Time, Microsoft.Extensions.Options.Options.Create(new HatchOptions())));
        }

        public PartPassesController Runner()
        {
            var db = Connect();
            return new PartPassesController(
                db, new StubCallerIdentity { ApiKey = Key }, Time, new PartNotebook(db), Proposals(db), new RunnerWake());
        }

        public async Task SeedAsync()
        {
            await using (var people = new AppDbContext(peopleOptions))
            {
                people.People.AddRange(Ann, Ada);
                await people.SaveChangesAsync();
            }

            await using var db = Connect();
            var project = new EfHatchProject { Key = "AER", Name = "Aer", CreatedAt = Now };
            var status = new EfHatchStatus { Name = "to do", SortOrder = 20 };
            db.AddRange(project, status, new EfHatchPart { Name = EfHatchPart.Board, ApiKeyId = Key.Id, GlanceModel = "small", LookModel = "large" });
            await db.SaveChangesAsync();

            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = "task", Title = "sort the keys", Description = "", StatusId = status.Id,
                Rank = 1, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
            });
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = Ann.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        /// <summary>AER-2, a ready ambition under AER-1, and a column to start it into that asks for a pull request.</summary>
        public async Task AmbitionAsync()
        {
            await using var db = Connect();
            var first = await db.Issues.SingleAsync();
            db.Statuses.Add(new EfHatchStatus { Name = "doing", SortOrder = 30, IsImplementation = true, MergesPullRequest = true });
            var ambition = new EfHatchIssue
            {
                ProjectId = first.ProjectId, Number = 2, Type = "ambition", Title = "a quiet house", Description = "",
                StatusId = first.StatusId, Rank = 2, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
            };
            db.Issues.Add(ambition);
            await db.SaveChangesAsync();
            db.Capabilities.Add(new EfHatchCapability
            {
                IssueId = ambition.Id, ProjectId = ambition.ProjectId, Position = 1, Statement = "it does", HowToTell = "look",
                CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        public async Task LevelAsync(string level, string kind = Kind)
        {
            await using var db = Connect();
            db.PartLevels.Add(new EfHatchPartLevel { Kind = kind, Level = level, SetBy = Ada.Name, SetById = Ada.Id, SetAt = Now });
            await db.SaveChangesAsync();
        }

        /// <summary>One open proposal for AER-1 - or, at a do level, one done alone - and its id.</summary>
        public async Task<long> ProposeAsync()
        {
            await using var db = Connect();
            await Proposals(db).PlanAsync(1, [new PartProposal(Kind, "AER-1", "r")], Time.GetUtcNow(), default);
            return await db.PartProposals.Select(p => p.Id).SingleAsync();
        }

        public async Task<long> TakenPassAsync()
        {
            await using (var db = Connect())
            {
                db.PartPasses.Add(new EfHatchPartPass
                {
                    PartId = (await db.Parts.SingleAsync()).Id, CreatedAt = Now, Head = "head\n", GlanceText = "head\ntext\n",
                    GlanceModel = "small", NotebookBefore = "[]",
                });
                await db.SaveChangesAsync();
            }

            var taken = (await Runner().Next(0, default)).Value!;
            return taken.Id;
        }

        public async Task<PartPassEndDto> EndAsync(long id, string answer, string stage = EfHatchPartPass.Glance) =>
            (await Runner().End(id, new PartPassEndRequest(stage, PartPassesController.Answered, answer), default)).Value!;

        public async ValueTask DisposeAsync()
        {
            foreach (var db in open) await db.DisposeAsync();
        }
    }

    /// <summary>Runs <paramref name="action"/> once, as the first read of the proposals table finishes.</summary>
    private sealed class BetweenReads(Func<Task> action) : DbCommandInterceptor
    {
        private int fired;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"PartProposals\"") && Interlocked.Exchange(ref fired, 1) == 0)
            {
                // The reader holds the loser's read open; the winner runs on a connection of its own.
                await action();
            }

            return result;
        }
    }
}
