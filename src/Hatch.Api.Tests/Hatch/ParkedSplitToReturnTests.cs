using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Parked work from its split to its return, in one walk on a real database: a person splits an epic and names a
/// day to look again, the question comes back on the Ballot that day, the answer leaves the work parked, and
/// lifting the pause puts every ticket back in its column with the first session told what it missed. A second case
/// lifts the pause first. Each step is a call another story has already tested alone; this pins that they still
/// fit together. The last cases put a story of a second project under the epic, and read it once the pause is
/// lifted and nothing on the epic's row says who paused it.
///
/// <para>It points at <c>HATCH_TEST_DATABASE_URL</c>, which is dropped and recreated, so it must never name a
/// database anybody uses. Run it with <c>make test-api-db API_FILTER=ParkedSplitToReturnTests</c>.</para>
/// </summary>
/// <remarks>
/// The prompt a session is given from <see cref="WorkDto.WhileParked"/> is composed in <c>Hatch.Cli</c>, which
/// this project does not reference. The walk stops at the <see cref="WorkDto"/>; the prompt's
/// <c>## While it was parked</c> section, and its absence on a read with no <c>WhileParked</c>, are pinned by
/// <c>PromptTests</c> in <c>Hatch.Cli.Tests</c>.
/// </remarks>
public class ParkedSplitToReturnTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Ten days out from <see cref="Now"/>, as a person writes it.</summary>
    private const string LookAgainOn = "2027-01-10";

    private static readonly DateTimeOffset TheDay = new(2027, 1, 10, 0, 0, 0, TimeSpan.Zero);

    private const string SkipReason =
        "HATCH_TEST_DATABASE_URL is unset - this walks a real Postgres. Run `make test-api-db`, " +
        "or point the variable at a scratch database that may be dropped.";

    [SkippableFact]
    public async Task AQuestionAnsweredFirst_StaysParked_UntilAPersonLiftsThePause_ThenTheFirstSessionIsToldWhatItMissed()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await Rig.SeedAsync();
        var parked = await rig.SplitAsync(LookAgainOn);

        // ---- The split ----

        Assert.Equal(TheDay, (await rig.RowAsync(parked.Epic.Key)).LookAgainOn);
        Assert.Equal(PriorityLevels.Paused, (await rig.RowAsync(parked.Epic.Key)).Priority);
        // Nothing left its column: the new epic stands where the old one did, and the two stories where they were.
        Assert.Equal(rig.Todo, parked.Epic.StatusId);
        Assert.Equal(rig.Todo, parked.Blocked.StatusId);
        Assert.Equal(rig.Todo, parked.Waiting.StatusId);

        // ---- Before the day ----

        await rig.AssertNotOnTheBallotAsync();
        await rig.AssertNoneOfferedAsync(parked);

        rig.Time.Advance(TheDay - rig.Time.GetUtcNow() - TimeSpan.FromSeconds(1));
        await rig.AssertNotOnTheBallotAsync();
        await rig.AssertNoneOfferedAsync(parked);

        // ---- The day ----

        rig.Time.Advance(TimeSpan.FromSeconds(1));
        var card = Assert.Single((await rig.BallotAsync()).Questions);
        Assert.Equal((parked.Epic.Key, LookAgainOn), (card.LookAgain!.Key, card.LookAgain.On));
        Assert.Equal(parked.Epic.Key, card.Question.IssueKey);
        Assert.Equal("which processor?", card.Question.Body);
        Assert.Null(card.Split);

        var attention = await rig.AttentionAsync();
        Assert.Equal(1, attention.ParkedOnBallot);
        Assert.Empty(attention.Questions);
        Assert.DoesNotContain(await rig.WaitingKeysAsync(), k => parked.Keys.Contains(k));
        Assert.Equal(0, await rig.DecisionsOwedAsync());
        await rig.AssertNoneOfferedAsync(parked);

        // The health strip and the time split read the same with the card on as with it off, at the same instant:
        // the day moves out a week and back, straight on the row, so the only difference is the card.
        var withCard = await rig.OtherCountsAsync();
        await rig.SetDayAsync(parked.Epic.Key, TheDay.AddDays(7));
        Assert.Empty((await rig.BallotAsync()).Questions);
        Assert.Equal(withCard, await rig.OtherCountsAsync());
        await rig.SetDayAsync(parked.Epic.Key, TheDay);
        Assert.Single((await rig.BallotAsync()).Questions);

        // ---- The answer, from the Ballot ----

        await rig.AnswerAsync(card.Question, "the bank's own");

        Assert.Empty((await rig.BallotAsync()).Questions);
        Assert.Equal(0, (await rig.AttentionAsync()).ParkedOnBallot);
        foreach (var ticket in new[] { parked.Epic, parked.Blocked, parked.Waiting })
        {
            var read = await rig.WorkAsync(ticket.Key);
            var answered = read.Issue.Parked?.WaitsFor?.Answered;
            Assert.True(answered is not null, $"{ticket.Key} does not read answered while it is parked");
            Assert.Equal("the bank's own", answered!.Body);
            Assert.Null(read.WhileParked);
        }

        Assert.Equal(PriorityLevels.Paused, (await rig.RowAsync(parked.Epic.Key)).Priority);
        await rig.AssertNoneOfferedAsync(parked);
        await rig.AssertColumnsAsync(parked);

        // ---- The pause lifted, by a person ----

        var liftedAt = rig.Time.GetUtcNow();
        await rig.LiftAsync(parked.Epic.Key);

        var lifted = await rig.RowAsync(parked.Epic.Key);
        Assert.Null(lifted.Priority);
        Assert.Null(lifted.LookAgainOn);
        await rig.AssertColumnsAsync(parked);

        // ---- The first read of each ticket that came back ----

        rig.Time.Advance(TimeSpan.FromMinutes(1));
        foreach (var ticket in new[] { parked.Blocked, parked.Waiting })
        {
            var first = await rig.WorkAsync(ticket.Key);
            var told = first.WhileParked;
            Assert.True(told is not null, $"the first read of {ticket.Key} says nothing of the pause");
            Assert.Equal((Now, liftedAt), (told!.From, told.To));
            Assert.True(told.WaitedForQuestion);
            Assert.Equal("which processor?", told.Question!.Body);
            Assert.Equal(parked.Epic.Key, told.Question.IssueKey);
            Assert.Equal("the bank's own", Assert.Single(told.Question.Answers).Body);
        }

        // A session takes the claim; the next read is not its first.
        await rig.TakeClaimAsync(parked.Blocked);
        Assert.Null((await rig.WorkAsync(parked.Blocked.Key)).WhileParked);
    }

    [SkippableFact]
    public async Task ThePauseLiftedFirst_PutsTheWorkBack_AndTheOpenQuestionHoldsItAsAnyAtItsLevelDoes()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await Rig.SeedAsync();
        var parked = await rig.SplitAsync(LookAgainOn);

        rig.Time.Advance(TimeSpan.FromDays(2));
        await rig.AssertNoneOfferedAsync(parked);
        await rig.LiftAsync(parked.Epic.Key);

        var lifted = await rig.RowAsync(parked.Epic.Key);
        Assert.Null(lifted.Priority);
        Assert.Null(lifted.LookAgainOn);
        await rig.AssertColumnsAsync(parked);

        // The question is still open, and it holds the epic and what is under it at its level: nobody is offered them.
        await using (var db = rig.Context())
        {
            var open = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == parked.QuestionId);
            Assert.Null(open.AskedAgainId);
            Assert.False(await db.Comments.AnyAsync(c => c.AnswersId == parked.QuestionId));
        }

        await rig.AssertNoneOfferedAsync(parked);

        // It is an ordinary question now: on the Ballot for what it holds, with no day and no mark.
        var card = Assert.Single((await rig.BallotAsync()).Questions);
        Assert.Null(card.LookAgain);
        Assert.Null(card.Split);
        Assert.Equal(parked.Epic.Key, card.Question.IssueKey);
        Assert.Equal(0, (await rig.AttentionAsync()).ParkedOnBallot);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASplitAcrossProjects_LiftedByAPerson_TellsTheOtherProjectsStoryWhatItMissed(bool splitByAKey)
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var (rig, parked, liftedAt) = await SplitAnswerAndLiftAsync(splitByAKey);

        var told = (await rig.WorkAsync(parked.Other!.Key)).WhileParked;

        Assert.True(told is not null, $"the first read of {parked.Other.Key} says nothing of the pause");
        Assert.Equal((Now, liftedAt), (told!.From, told.To));
        Assert.True(told.WaitedForQuestion);
        Assert.Equal("which processor?", told.Question!.Body);
        Assert.Equal(parked.Epic.Key, told.Question.IssueKey);
        Assert.Equal("the bank's own", Assert.Single(told.Question.Answers).Body);
    }

    [SkippableFact]
    public async Task APauseWhoseSetterHasNoSayInTheOtherProject_IsNotCountedThere()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await Rig.SeedAsync(acrossProjects: true);
        var parked = await rig.SplitAsync(lookAgainOn: null);

        // Who may set a level is judged as it stands at the read, so this is the split by somebody with no say there.
        await rig.NarrowThePersonToTheEpicsProjectAsync();
        rig.Time.Advance(TimeSpan.FromDays(2));
        await rig.LiftAsync(parked.Epic.Key);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        Assert.Null((await rig.WorkAsync(parked.Other!.Key)).WhileParked);
        Assert.NotNull((await rig.WorkAsync(parked.Blocked.Key)).WhileParked);
    }

    [SkippableFact]
    public async Task AReaderWhoCannotSeeTheEpicsProject_IsToldOfThePause_AndNothingOfTheEpic()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var (rig, parked, liftedAt) = await SplitAnswerAndLiftAsync(splitByAKey: true);

        var told = (await rig.WorkAsync(parked.Other!.Key, sees: rig.OtherProjectId)).WhileParked;

        Assert.Equal(new WorkWhileParkedDto(Now, liftedAt, true), told);
    }

    [SkippableFact]
    public async Task APauseTheLocalPersonSet_HoldsAStoryInAnotherProject_ForAKeyThatBelongsToNobody()
    {
        Skip.IfNot(HatchDatabase.Available, SkipReason);
        var rig = await Rig.SeedAsync(acrossProjects: true, localWriter: true);
        var parked = await rig.SplitAsync(lookAgainOn: null);
        var other = parked.Other!;
        var paused = $"paused from {parked.Epic.Key}";

        // ---- Parked: the queue, the scan and the work read say the same of the other project's story ----

        var entry = await rig.QueueEntryAsync(other.Key);
        Assert.True(entry?.Blocked is not null, $"the queue does not hold {other.Key}");
        Assert.StartsWith(paused, entry!.Blocked);

        var row = await rig.ScanRowAsync(other.Id);
        Assert.True(row?.Blocked is not null, $"the scan does not hold {other.Key}");
        Assert.StartsWith(paused, row!.Blocked);

        var read = await rig.WorkAsync(other.Key);
        Assert.StartsWith(paused, read.Blocked);

        // The story also waits on the blocked one, and the pause is still what each sentence says first.
        await using (var db = rig.Context())
            Assert.True(await db.Dependencies.AnyAsync(d => d.IssueId == other.Id && d.DependsOnId == parked.Blocked.Id));

        // ---- Lifted: the first read is told what it missed ----

        rig.Time.Advance(TimeSpan.FromDays(2));
        var liftedAt = rig.Time.GetUtcNow();
        await rig.AnswerAsync(
            (await rig.WorkAsync(parked.Epic.Key)).Issue.Parked!.WaitsFor!.IssueKey, parked.QuestionId, "the bank's own");
        await rig.LiftAsync(parked.Epic.Key);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        var told = (await rig.WorkAsync(other.Key)).WhileParked;
        Assert.True(told is not null, $"the first read of {other.Key} says nothing of the pause");
        Assert.Equal((Now, liftedAt), (told!.From, told.To));
        Assert.Equal("which processor?", told.Question!.Body);
        Assert.Equal("the bank's own", Assert.Single(told.Question.Answers).Body);
    }

    private static async Task<(Rig Rig, Parked Parked, DateTimeOffset LiftedAt)> SplitAnswerAndLiftAsync(bool splitByAKey)
    {
        var rig = await Rig.SeedAsync(acrossProjects: true);
        var parked = await rig.SplitAsync(lookAgainOn: null, byAKey: splitByAKey);

        rig.Time.Advance(TimeSpan.FromDays(2));
        await rig.AnswerAsync(
            (await rig.WorkAsync(parked.Epic.Key)).Issue.Parked!.WaitsFor!.IssueKey, parked.QuestionId, "the bank's own");
        var liftedAt = rig.Time.GetUtcNow();
        await rig.LiftAsync(parked.Epic.Key);
        rig.Time.Advance(TimeSpan.FromMinutes(1));

        return (rig, parked, liftedAt);
    }

    // ---- The world ----

    private sealed record Ticket(long Id, string Key, int StatusId);

    /// <summary>What a split made: the new epic, the two stories moved under it, and the question it waits for.</summary>
    private sealed record Parked(Ticket Epic, Ticket Blocked, Ticket Waiting, long QuestionId, Ticket? Other = null)
    {
        public IReadOnlyList<string> Keys => [Epic.Key, Blocked.Key, Waiting.Key];
    }

    private sealed class Rig
    {
        public required string Connection { get; init; }
        public required Ticket Original { get; init; }
        public required Ticket Blocked { get; init; }
        public required Ticket Waiting { get; init; }
        public required long QuestionId { get; init; }
        public required int Todo { get; init; }

        /// <summary>The second project's story under the epic, waiting on the blocked one; null where there is no second project.</summary>
        public Ticket? Other { get; init; }

        /// <summary>The second project's id, where there is one.</summary>
        public int OtherProjectId { get; init; }

        /// <summary>The one person who writes. Live to the reads too, so a level set by them can cross a project line.</summary>
        private Actor ada = new(ActorKind.Person, Guid.NewGuid(), "Ada");

        /// <summary>Whether the writer is the local person and the reads are a real directory's, asked as a key that belongs to nobody.</summary>
        private bool localWriter;

        /// <summary>The one clock every controller reads, so the walk can move it.</summary>
        public FakeTimeProvider Time { get; } = new(Now);

        // What reads: no caller, as the wall off leaves one.
        private readonly StubActorDirectory readers = new();
        private readonly AuthOptions auth = new();
        private readonly Runners runners = new(Options.Create(new HatchOptions()), Options.Create(new AuthOptions()), new StubHatchRevision());
        private readonly GooseWatch watch = new();
        private IAuthService? keys;
        private RunnerSessions? sessions;
        private BackupService? backup;

        private IAuthService Keys => keys ??= new AuthService(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
            Options.Create(new AuthOptions()), Time, NullLogger<AuthService>.Instance);

        private RunnerSessions Sessions => sessions ??= new RunnerSessions(runners);

        private BackupService Backup => backup ??= AttentionControllerTests.NewBackup(Time, "").Service;

        public HatchContext Context() =>
            new(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).Options);

        public static async Task<Rig> SeedAsync(bool acrossProjects = false, bool localWriter = false)
        {
            var connection = await HatchDatabase.PrepareAsync();
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);

            var project = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now, DecisionsLimit = 1 };
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 10 };
            var doing = new EfHatchStatus { Name = "in progress", SortOrder = 20 };
            var done = new EfHatchStatus { Name = "done", SortOrder = 30, IsTerminal = true };
            db.AddRange(project, todo, doing, done);
            await db.SaveChangesAsync();
            db.Playbooks.Add(new EfHatchPlaybook
            {
                FromStatusId = todo.Id, ToStatusId = doing.Id, Types = "", Shape = "any", Prompt = "do the thing",
                Model = "sonnet", Effort = "high", CreatedAt = Now, UpdatedAt = Now,
            });

            var number = 0;
            EfHatchIssue Issue(string type, string title, EfHatchStatus status, EfHatchIssue? parent) => new()
            {
                ProjectId = project.Id, Number = ++number, Type = type, Title = title, StatusId = status.Id,
                Parent = parent, Rank = number * RankService.Gap, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
            };

            // An epic with two stories done, one held by an open question the epic asks, and one waiting on that.
            var epic = Issue("epic", "Payments", todo, null);
            var firstDone = Issue("story", "the form", done, epic);
            var secondDone = Issue("story", "the receipt page", done, epic);
            var blocked = Issue("story", "the charge", todo, epic);
            var waiting = Issue("story", "the refund", todo, epic);
            db.Issues.AddRange(epic, firstDone, secondDone, blocked, waiting);
            project.NextIssueNumber = number + 1;
            await db.SaveChangesAsync();

            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = waiting.Id, DependsOnId = blocked.Id, CreatedBy = "a person", CreatedAt = Now });
            var question = new EfHatchComment
            {
                IssueId = epic.Id, Author = "runner", Body = "which processor?",
                Kind = EfHatchComment.Question, Level = QuestionLevels.HoldName, CreatedAt = Now,
            };
            db.Comments.Add(question);
            await db.SaveChangesAsync();

            Ticket Of(EfHatchIssue i) => new(i.Id, IssueKey.Format(project.Key, i.Number), i.StatusId);

            Ticket? other = null;
            var otherProjectId = 0;
            if (acrossProjects)
            {
                var second = new EfHatchProject { Key = "BRW", Name = "Brew", CreatedAt = Now };
                db.Projects.Add(second);
                await db.SaveChangesAsync();
                otherProjectId = second.Id;

                // Numbered apart from the first project's, so a number alone still names one ticket here.
                var story = new EfHatchIssue
                {
                    ProjectId = second.Id, Number = 101, Type = "story", Title = "the ledger", StatusId = todo.Id,
                    Parent = epic, Rank = 101 * RankService.Gap, CreatedBy = "a person", CreatedAt = Now, UpdatedAt = Now,
                };
                db.Issues.Add(story);
                second.NextIssueNumber = 102;
                await db.SaveChangesAsync();
                db.Dependencies.Add(new EfHatchIssueDependency { IssueId = story.Id, DependsOnId = blocked.Id, CreatedBy = "a person", CreatedAt = Now });
                await db.SaveChangesAsync();
                other = new Ticket(story.Id, IssueKey.Format(second.Key, story.Number), story.StatusId);
            }

            var rig = new Rig
            {
                Connection = connection,
                Other = other,
                OtherProjectId = otherProjectId,
                Original = Of(epic),
                Blocked = Of(blocked),
                Waiting = Of(waiting),
                QuestionId = question.Id,
                Todo = todo.Id,
            };
            if (localWriter)
            {
                // The person sign-in off names, who no directory lists for a key: the reads must count them on their own.
                rig.ada = new Actor(ActorKind.Person, LocalCaller.PersonId, "Ada");
                rig.localWriter = true;
            }
            else
            {
                rig.readers.Live.Add(rig.ada);
            }

            return rig;
        }

        /// <summary>Takes the second project out of the writer's scope.</summary>
        public async Task NarrowThePersonToTheEpicsProjectAsync()
        {
            await using var db = Context();
            var first = await db.Projects.AsNoTracking().SingleAsync(p => p.Key == "AER");
            db.PersonScopes.Add(new EfHatchPersonScope { PersonId = ada.Id, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = Now });
            db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = ada.Id, ProjectId = first.Id });
            await db.SaveChangesAsync();
        }

        // ---- Writing, as a person ----

        private StubActorDirectory Writers(out StubCallerIdentity caller)
        {
            var actors = new StubActorDirectory();
            actors.Live.Add(ada);
            actors.Me = ada;
            caller = new StubCallerIdentity { Local = ada };
            return actors;
        }

        /// <summary>Plans the split of the original epic around the blocked story, then makes it, with a day to look again.</summary>
        public async Task<Parked> SplitAsync(string? lookAgainOn, bool byAKey = false)
        {
            if (byAKey) await ClaimOriginalAsync();

            await using var db = Context();
            var actors = Writers(out var person);
            ICallerIdentity caller = person;
            if (byAKey)
            {
                actors.Me = null;
                caller = new WorkControllerTests.StubCallerIdentity
                {
                    Key = new EfApiKey { Name = "a-session", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now },
                };
            }
            var claims = TestClaims.With();
            var dispatch = new Dispatch(db, actors, claims, Time);

            var plan = (await new IssueSplitController(db, actors, claims, dispatch, Time)
                .GetSplit(Original.Key, [Blocked.Key], null, default)).Value
                ?? throw new InvalidOperationException("the split was not planned");

            var result = await new IssueSplitWriteController(db, actors, claims, dispatch, new RankService(db), caller, Time)
                .PostSplit(
                    Original.Key,
                    new SplitRequest([Blocked.Key], null, QuestionId, null, null, plan.Stamp, null, false, lookAgainOn),
                    default);
            Assert.True(result.Result is CreatedResult, $"the split was refused: {(result.Result as ObjectResult)?.Value}");

            await using var read = Context();
            var epic = await read.Issues.AsNoTracking().SingleAsync(i => i.FiledFromId == Original.Id);
            var project = await read.Projects.AsNoTracking().SingleAsync(p => p.Id == epic.ProjectId);
            var moved = await read.Issues.AsNoTracking().Where(i => i.ParentId == epic.Id).ToListAsync();
            var expected = new List<long> { Blocked.Id, Waiting.Id };
            if (Other is not null) expected.Add(Other.Id);
            Assert.Equal(expected.Order(), moved.Select(i => i.Id).Order());
            var question = await read.Comments.AsNoTracking().SingleAsync(c => c.Id == epic.WaitsForQuestionId);

            Ticket Of(EfHatchIssue i) => new(i.Id, IssueKey.Format(project.Key, i.Number), i.StatusId);
            return new Parked(
                Of(epic), Of(moved.Single(i => i.Id == Blocked.Id)), Of(moved.Single(i => i.Id == Waiting.Id)), question.Id,
                Other);
        }

        /// <summary>The claim a key's split is let in on.</summary>
        private async Task ClaimOriginalAsync()
        {
            await using var db = Context();
            var epic = await db.Issues.SingleAsync(i => i.Id == Original.Id);
            (epic.ClaimToken, epic.ClaimedBy, epic.ClaimRunner) = (Guid.NewGuid(), "a-session", "runner-1");
            (epic.ClaimedAt, epic.ClaimHeartbeatAt) = (Time.GetUtcNow(), Time.GetUtcNow());
            await db.SaveChangesAsync();
        }

        /// <summary>Answers a question as a person, the way the Ballot does.</summary>
        public Task AnswerAsync(QuestionDto question, string body) => AnswerAsync(question.IssueKey, question.Id, body);

        /// <summary>The same, for a question named by the ticket it is on and its id.</summary>
        public async Task AnswerAsync(string issueKey, long questionId, string body)
        {
            await using var db = Context();
            IssueKey.TryParse(issueKey, out _, out var number);
            var on = await db.Issues.AsNoTracking().SingleAsync(i => i.Number == number);
            var written = await new QuestionAnswers(db, Time).WriteAsync(
                on.Id, questionId, body, new AnsweringActor("Ada", ActorKind.Person), null, default);
            Assert.NotNull(written);
        }

        /// <summary>Puts the ticket back to inherit, as a person does on the board.</summary>
        public async Task LiftAsync(string key)
        {
            await using var db = Context();
            var actors = Writers(out var caller);
            var result = await new IssueExpediteController(db, actors, TestClaims.With(), caller, Time)
                .PutIssuePriority(key, new PriorityRequest("inherit"), default);
            Assert.True(result.Result is null, $"the pause was not lifted: {(result.Result as ObjectResult)?.Value}");
        }

        /// <summary>Writes the day straight onto the row, with no event: a way to compare a read with the card and without.</summary>
        public async Task SetDayAsync(string key, DateTimeOffset? day)
        {
            await using var db = Context();
            IssueKey.TryParse(key, out _, out var number);
            (await db.Issues.SingleAsync(i => i.Number == number)).LookAgainOn = day;
            await db.SaveChangesAsync();
        }

        /// <summary>A session's claim on the ticket, as the trail records it.</summary>
        public async Task TakeClaimAsync(Ticket ticket)
        {
            await using var db = Context();
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = ticket.Id, Actor = "a-session", Kind = EfHatchIssueEvent.ClaimTaken, At = Time.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }

        // ---- Reading ----

        public async Task<EfHatchIssue> RowAsync(string key)
        {
            await using var db = Context();
            IssueKey.TryParse(key, out _, out var number);
            return await db.Issues.AsNoTracking().SingleAsync(i => i.Number == number);
        }

        public async Task<BallotDto> BallotAsync()
        {
            await using var db = Context();
            return await Ballot.BuildAsync(db, readers, Time, [], default);
        }

        public async Task<AttentionDto> AttentionAsync()
        {
            await using var db = Context();
            var dispatch = new Dispatch(db, readers, TestClaims.With(), Time, Keys, Sessions);
            var attention = new AttentionController(
                db, readers, runners, Time, dispatch, Backup, Keys, watch, Options.Create(new HatchOptions()),
                new StubCallerIdentity(), Sessions, Options.Create(auth));
            return (await attention.GetAttention(default)).Value!;
        }

        /// <summary>The keys of everything on the waiting list.</summary>
        public async Task<IReadOnlyList<string?>> WaitingKeysAsync()
        {
            await using var db = Context();
            var claims = TestClaims.With();
            var caller = new StubCallerIdentity();
            var options = Options.Create(new HatchOptions());
            var dispatch = new Dispatch(db, readers, claims, Time, Keys, Sessions);
            var attention = new AttentionRead(
                db, readers, runners, Time, dispatch, Backup, Keys, watch, options, caller, Sessions, Options.Create(auth));
            var stuck = new StuckList(db, new ReadyWork(dispatch, db, runners, claims, Time), Time);
            var waiting = new Waiting(db, readers, Time, dispatch, attention, stuck, caller, Keys);

            return (await waiting.ReadAsync(false, [], default)).Items.Select(i => i.Key).ToList();
        }

        /// <summary>How many decisions the project owes, against its limit.</summary>
        public async Task<int> DecisionsOwedAsync()
        {
            await using var db = Context();
            var tree = await PriorityTree.ForAsync(db, readers, default, ignoreFilters: true);
            return Assert.Single((await DecisionsOwed.ReadAsync(db, tree, default)).Values).Owed;
        }

        /// <summary>The health strip and where the time went, as JSON, so a change in either shows.</summary>
        public async Task<string> OtherCountsAsync()
        {
            await using var db = Context();
            var dispatch = new Dispatch(db, readers, TestClaims.With(), Time, Keys, Sessions);
            var health = new BoardHealthController(
                db, readers, runners, dispatch, Time, new ColumnNormals(), new WaitHistory(), new StubCallerIdentity(),
                Options.Create(auth), Keys, new RunnerStateLog(runners), Sessions);
            var split = new TimeSplitController(db, readers, dispatch, new RunnerStateLog(runners), Keys, Time);

            var strip = (await health.GetBoardHealth(null, null, default)).Value!;
            var time = (await split.GetTimeSplit(null, null, null, null, default)).Value!;
            return JsonSerializer.Serialize(new { strip, time });
        }

        /// <summary>A runner's read of one ticket by key, the way a session is given it.</summary>
        /// <param name="sees">The one project the reader's scope holds; every project where null.</param>
        public async Task<WorkDto> WorkAsync(string key, int? sees = null)
        {
            await using var db = sees is { } project
                ? new HatchContext(
                    new DbContextOptionsBuilder<HatchContext>().UseNpgsql(Connection).Options,
                    new RequestScope { Current = new VisibleProjects(false, new HashSet<int> { project }) })
                : Context();
            var result = await WorkController(db).GetWork(key, null, default);
            return Assert.IsType<WorkDto>(result.Value ?? (result.Result as OkObjectResult)?.Value);
        }

        /// <summary>
        /// Who a runner's read asks, and who it says is calling: the stub directory and a stub caller, or - for the local
        /// person's own writes - a real directory and identity over a request that presents a key with no owner. New for
        /// each read, as a request's are.
        /// </summary>
        private (IActorDirectory Actors, ICallerIdentity Caller) Reading()
        {
            var key = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now };
            if (!localWriter) return (readers, new WorkControllerTests.StubCallerIdentity { Key = key });

            var context = new DefaultHttpContext();
            context.SetApiKey(key);
            var options = Options.Create(new AuthOptions());
            var settings = new StubSiteSettings();
            var caller = new CallerIdentity(
                new HttpContextAccessor { HttpContext = context }, new StubAuthService(), options, settings);

            return (new ActorDirectory(RosterSeed.NewAppDb(), caller, Time, settings, options), caller);
        }

        private WorkController WorkController(HatchContext db)
        {
            var (actors, caller) = Reading();
            return new WorkController(
                db, actors, TestClaims.With(), Time, Options.Create(new HatchOptions()), new RankService(db), caller,
                runners, Keys, Sessions);
        }

        /// <summary>The queue a runner's key reads, and the entry for one ticket in it.</summary>
        public async Task<QueueEntryDto?> QueueEntryAsync(string key)
        {
            await using var db = Context();
            var result = await WorkController(db).GetQueue(ct: default);
            var queue = Assert.IsAssignableFrom<IReadOnlyList<QueueEntryDto>>(result.Value ?? (result.Result as OkObjectResult)?.Value);
            return queue.FirstOrDefault(e => e.Issue.Key == key);
        }

        /// <summary>The ticket the dispatcher would send a runner next, or null where it sends none.</summary>
        public async Task<string?> NextOfferedAsync()
        {
            await using var db = Context();
            var result = await WorkController(db).GetNextWork(0, null, null, default);
            if (result.Result is NoContentResult) return null;

            return Assert.IsType<WorkDto>(result.Value ?? (result.Result as OkObjectResult)?.Value).Issue.Key;
        }

        public async Task<ScanRow?> ScanRowAsync(long id)
        {
            await using var db = Context();
            var dispatch = new Dispatch(db, Reading().Actors, TestClaims.With(), Time);
            var scan = await dispatch.ScanAsync(ScanCaller.Next, 0, null, null, RepositoryDeclaration.Undeclared, false, default);
            return scan.Rows.FirstOrDefault(r => r.Issue.Id == id);
        }

        // ---- What the walk keeps asserting ----

        public async Task AssertNotOnTheBallotAsync()
        {
            Assert.Empty((await BallotAsync()).Questions);
            Assert.Equal(0, (await AttentionAsync()).ParkedOnBallot);
        }

        /// <summary>
        /// No runner is sent at a ticket of the parked half, by the next-work read or by the scan under it. The original
        /// epic, left with only done stories in its column, is the board's to offer and is not what this is about.
        /// </summary>
        public async Task AssertNoneOfferedAsync(Parked parked)
        {
            var offered = await NextOfferedAsync();
            Assert.True(offered is null || !parked.Keys.Contains(offered), $"a runner is offered {offered}");

            foreach (var ticket in new[] { parked.Epic, parked.Blocked, parked.Waiting })
            {
                var row = await ScanRowAsync(ticket.Id);
                Assert.True(row is { Blocked: not null }, $"{ticket.Key} is offered");
            }
        }

        /// <summary>Each ticket of the parked half stands in the column it stood in when it was split.</summary>
        public async Task AssertColumnsAsync(Parked parked)
        {
            foreach (var ticket in new[] { parked.Epic, parked.Blocked, parked.Waiting })
                Assert.Equal((ticket.Key, ticket.StatusId), (ticket.Key, (await RowAsync(ticket.Key)).StatusId));

            // And where they stood before there was a split at all.
            Assert.Equal(Todo, (await RowAsync(parked.Epic.Key)).StatusId);
            Assert.Equal((Blocked.StatusId, Waiting.StatusId), ((await RowAsync(Blocked.Key)).StatusId, (await RowAsync(Waiting.Key)).StatusId));
        }
    }
}
