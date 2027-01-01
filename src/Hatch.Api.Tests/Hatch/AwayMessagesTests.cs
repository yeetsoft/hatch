using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Hatch.Api.Tests.Hatch.GooseStuckCheckTests;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Who hears what while a person is away (HA-3983): a board run over two days with its owner away, by the
/// stuck check, the question clock and <see cref="AwayQuestionJob"/>. Nothing calls Slack.
/// </summary>
public class AwayMessagesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Until = Start.AddHours(49);
    private const string UntilSaid = "2026-12-19 13:00 UTC";

    private static readonly QuestionOptionDto[] NoneRecommended = [new("red"), new("blue")];
    private static readonly QuestionOptionDto[] Recommended = [new("red", Recommended: true), new("blue")];

    private static string Direct => ChatOutbox.KindName(ChatMessageKind.Direct);
    private static string Blocker => ChatOutbox.KindName(ChatMessageKind.Blocker);

    [Theory]
    [InlineData(null, true)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void APersonMayBeReached_UnlessTheirTimeIsStillToCome(int? minutes, bool reached)
    {
        DateTimeOffset? until = minutes is { } m ? Start.AddMinutes(m) : null;

        Assert.Equal(reached, AwayRule.MayReach(until, Start));
        Assert.True(AwayRule.MayReach(until, Start, cannotWait: true));
    }

    [Fact]
    public async Task OverTwoDaysAway_NothingThatCouldWaitIsSent()
    {
        var w = await World.NewAsync();
        await w.UseClockAsync();
        var (waiting, question) = await w.AskAsync(NoneRecommended);
        var (_, settles) = await w.AskAsync(Recommended, undo: QuestionUndo.Easy);

        await w.RunAsync(TimeSpan.FromHours(48));

        // One direct message in two days: the question that still holds, to the approver.
        var message = Assert.Single(await w.DirectAsync());
        Assert.Equal(w.BoLink, message.LinkId);
        Assert.Equal(AwayQuestionJob.SubjectOf(question.Id), message.Subject);
        var content = ChatMessageContent.Read(message.Content)!;
        Assert.Equal($"Ada is away until {UntilSaid}, so this comes to you.", content.Rich![0][0].Text);
        Assert.Equal(2, content.Actions!.Count);

        // The clock took the other one.
        Assert.NotNull((await w.H.Db.Comments.AsNoTracking().SingleAsync(c => c.Id == settles.Id)).SettledAt);

        // The stuck ticket is posted once, naming the owner as away and tagging nobody.
        var post = Assert.Single(await w.PostsAsync(), m => m.Subject == StuckOwnerMessages.SubjectOf(waiting.Id));
        var owners = Assert.Single(ChatMessageContent.Read(post.Content)!.Rich!);
        Assert.Equal($"Owners: Ada (away until {UntilSaid})", string.Concat(owners.Select(s => s.Text)));
        Assert.All(owners, s => Assert.Null(s.MemberId));

        var held = await w.HeldAsync();
        Assert.All(held, h => Assert.Equal(w.Ada, h.PersonId));
        Assert.Contains(held, h => h.Subject == AwayQuestionJob.SubjectOf(question.Id));
        Assert.Contains(held, h => h.Subject == StuckOwnerMessages.SubjectOf(waiting.Id));
        Assert.Equal(held.Count, held.Select(h => h.Subject).Distinct().Count());
    }

    [Fact]
    public async Task TheQuestionASplitNames_IsSentToNobody()
    {
        var w = await World.NewAsync();
        var (issue, question) = await w.AskAsync(NoneRecommended);
        issue.SplitAskedAt = Start;
        issue.SplitAskedQuestionId = question.Id;
        await w.H.Db.SaveChangesAsync();

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
    }

    [Fact]
    public async Task APressAnswersInTheApproversName_AndTheMessageSaysSo()
    {
        var w = await World.NewAsync();
        var (_, question) = await w.AskAsync(NoneRecommended);
        await w.JobAsync();

        var row = await w.H.Db.ChatMessages.SingleAsync(m => m.Kind == Direct);
        row.ExternalId = "1700000000.000300";
        row.SentRevision = row.Revision;
        await w.H.Db.SaveChangesAsync();
        var press = new ChatPress("U2", "D-U2", row.ExternalId, ChatPressAction.Write(question.Id, 1), null, "https://hooks.example/reply");

        await using var db = new HatchContext(w.H.DbOptions);
        var outcome = await PressWorld.Presses(db, w.H.AppDb).AnswerAsync(w.Workspace, press, default);

        Assert.Equal(PressCase.Answered, outcome.Case);
        var answer = await w.H.Db.Comments.AsNoTracking().SingleAsync(c => c.Kind == EfHatchComment.Answer);
        Assert.Equal("Bo", answer.Author);
        Assert.Equal(ActorKind.Person, answer.AuthorKind);
        Assert.Equal("blue", answer.Body);

        await w.JobAsync();

        var edited = Assert.Single(await w.DirectAsync());
        var content = ChatMessageContent.Read(edited.Content)!;
        Assert.Equal($"Ada is away until {UntilSaid}, so this comes to you.", content.Rich![0][0].Text);
        Assert.Null(content.Actions);
        Assert.Contains("picked by Bo", string.Concat(content.Rich.SelectMany(l => l).Select(s => s.Text)));

        // Unchanged since, so left alone.
        var revision = edited.Revision;
        await w.JobAsync();
        Assert.Equal(revision, Assert.Single(await w.DirectAsync()).Revision);
    }

    [Fact]
    public async Task AQuestionSetAside_IsSentToNobody()
    {
        var w = await World.NewAsync();
        var (_, question) = await w.AskAsync(Recommended);
        // Asked again on a closed ticket, so the copy waits on nobody either.
        var closed = await w.H.SeedAsync("task", w.H.Done);
        await QuestionSetAsideTests.SetAsideAsync(w.H.Db, question.Id, closed.Id);

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
    }

    [Fact]
    public async Task AQuestionMovedToAnotherLevel_HasItsMessageEdited()
    {
        var w = await World.NewAsync();
        var (_, question) = await w.AskAsync(Recommended);
        await w.JobAsync();

        (await w.H.Db.Comments.SingleAsync(c => c.Id == question.Id)).Level = QuestionLevels.MergeName;
        await w.H.Db.SaveChangesAsync();
        await w.JobAsync();

        var content = ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!;
        Assert.Equal($"Ada is away until {UntilSaid}, so this comes to you.", content.Rich![0][0].Text);
        Assert.Contains(content.Rich.SelectMany(l => l), s => s.Text == QuestionChatContent.LevelSentence(QuestionLevels.MergeName));
    }

    [Fact]
    public async Task EmergencyWorkWithNobodyElse_ReachesTheAwayOwnerOnce_AndNothingElseDoes()
    {
        var w = await World.NewAsync(approver: false);
        var (_, urgent) = await w.AskAsync(NoneRecommended, priority: PriorityLevels.Emergency);
        await w.AskAsync(NoneRecommended);

        await w.RunAsync(TimeSpan.FromHours(48));

        var message = Assert.Single(await w.DirectAsync());
        Assert.Equal(w.AdaLink, message.LinkId);
        Assert.Equal(AwayQuestionJob.SubjectOf(urgent.Id), message.Subject);
        var content = ChatMessageContent.Read(message.Content)!;
        Assert.Equal(
            $"You are away until {UntilSaid}. This holds emergency work and nobody else can be sent it.",
            content.Rich![0][0].Text);
        Assert.DoesNotContain(await w.HeldAsync(), h => h.Subject == message.Subject);
    }

    [Fact]
    public async Task EmergencyWorkWithAnApprover_GoesToTheApprover()
    {
        var w = await World.NewAsync();
        await w.UseClockAsync();
        // The clock would settle it, and emergency work does not wait for the clock.
        await w.AskAsync(Recommended, undo: QuestionUndo.Easy, priority: PriorityLevels.Emergency);

        await w.JobAsync();

        Assert.Equal(w.BoLink, Assert.Single(await w.DirectAsync()).LinkId);
    }

    [Fact]
    public async Task AQuestionTheClockWillSettle_IsLeftToTheClock()
    {
        var w = await World.NewAsync();
        await w.UseClockAsync();
        await w.AskAsync(Recommended, undo: QuestionUndo.Easy);

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
        Assert.Empty(await w.HeldAsync());
    }

    [Fact]
    public async Task AQuestionAtBuild_IsSent()
    {
        var w = await World.NewAsync();
        await w.UseClockAsync();
        await w.AskAsync(Recommended, undo: QuestionUndo.Easy, level: QuestionLevels.BuildName);

        await w.JobAsync();

        Assert.Equal(w.BoLink, Assert.Single(await w.DirectAsync()).LinkId);
    }

    [Fact]
    public async Task AQuestionAtMerge_IsNotSent()
    {
        var w = await World.NewAsync();
        await w.AskAsync(Recommended, level: QuestionLevels.MergeName);

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuestionOnPausedWork_IsNotSent(bool wholeProject)
    {
        var w = await World.NewAsync();
        if (wholeProject) await w.H.PauseProjectAsync();
        await w.AskAsync(NoneRecommended, priority: wholeProject ? null : PriorityLevels.Paused);

        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
    }

    public enum Nobody { NoApprover, ApproverAway, SwitchOff, NoConfirmedLink, CannotSeeTheProject }

    [Theory]
    [InlineData(Nobody.NoApprover)]
    [InlineData(Nobody.ApproverAway)]
    [InlineData(Nobody.SwitchOff)]
    [InlineData(Nobody.NoConfirmedLink)]
    [InlineData(Nobody.CannotSeeTheProject)]
    public async Task WithNoApproverToSendItTo_TheQuestionWaitsOnTheBallot(Nobody case_)
    {
        var w = await World.NewAsync(approver: false);
        var (_, question) = await w.AskAsync(NoneRecommended);
        if (case_ != Nobody.NoApprover)
        {
            var bo = await w.MemberAsync("Bo", ProjectMemberRole.Approver);
            await w.Seed.LinkAsync(
                w.Workspace, bo, "U2", confirmed: case_ != Nobody.NoConfirmedLink, stuckTickets: case_ != Nobody.SwitchOff);
            if (case_ == Nobody.ApproverAway) await w.AwayAsync(bo, Until);
            if (case_ == Nobody.CannotSeeTheProject)
            {
                w.H.Auth.Enabled = true;
                w.H.Db.PersonScopes.Add(new EfHatchPersonScope { PersonId = bo, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = Start });
                await w.H.Db.SaveChangesAsync();
            }
        }

        await w.JobAsync();
        await w.JobAsync();

        Assert.Empty(await w.DirectAsync());
        var held = Assert.Single(await w.HeldAsync());
        Assert.Equal((w.Ada, AwayQuestionJob.SubjectOf(question.Id)), (held.PersonId, held.Subject));
        Assert.Empty(await w.H.Db.ChatSubjects.AsNoTracking().ToListAsync());

        // Somebody who can be sent it turns up, and it goes on the next minute.
        var cy = await w.MemberAsync("Cy", ProjectMemberRole.Approver);
        var link = await w.Seed.LinkAsync(w.Workspace, cy, "U3");
        await w.JobAsync();

        Assert.Equal(link, Assert.Single(await w.DirectAsync()).LinkId);
    }

    [Fact]
    public async Task WithOneOfTwoOwnersAway_NoQuestionIsSent_AndThePostDoesNotTagThem()
    {
        var w = await World.NewAsync();
        var cy = await w.MemberAsync("Cy", ProjectMemberRole.Owner);
        await w.Seed.LinkAsync(w.Workspace, cy, "U3");
        await w.AskAsync(NoneRecommended);

        await w.RunAsync(TimeSpan.FromHours(2));

        Assert.Empty(await w.DirectAsync());
        var owners = Assert.Single(ChatMessageContent.Read(Assert.Single(await w.PostsAsync()).Content)!.Rich!);
        Assert.Equal($"Owners: Ada (away until {UntilSaid}), @Cy", string.Concat(owners.Select(s => s.Text)));
        Assert.Equal(["U3"], owners.Where(s => s.MemberId is not null).Select(s => s.MemberId!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailingRunnerOfAnAwayPerson_IsSentToThemNeverAndToNobodyWithTheWallUp(bool wall)
    {
        var w = await World.NewAsync();

        await w.FailAsync(wall);

        var direct = await w.DirectAsync();
        if (wall)
        {
            Assert.Empty(direct);
            Assert.Empty(await w.H.Db.ChatSubjects.AsNoTracking().Where(s => s.Kind == Direct).ToListAsync());
        }
        else
        {
            // With the wall down every link hears of a failure, and Bo is here.
            Assert.Equal(w.BoLink, Assert.Single(direct).LinkId);
        }

        Assert.Equal(w.Ada, Assert.Single(await w.HeldAsync()).PersonId);
    }

    [Fact]
    public async Task WithTheOwnerBack_StuckAndRunnerMessagesGoAsTheyDo()
    {
        var w = await World.NewAsync();
        var (issue, _) = await w.AskAsync(NoneRecommended);
        w.H.Time.Advance(Until - Start);

        await w.RunAsync(TimeSpan.FromHours(2));
        await w.FailAsync(wall: true);

        var direct = await w.DirectAsync();
        Assert.Equal(2, direct.Count);
        Assert.All(direct, m => Assert.Equal(w.AdaLink, m.LinkId));
        Assert.Contains(direct, m => m.Subject == StuckOwnerMessages.SubjectOf(issue.Id));
        Assert.Empty(await w.PostsAsync());
        Assert.Empty(await w.HeldAsync());
    }

    [Fact]
    public async Task AMessageAlreadySent_IsStillEditedForSomebodyWhoHasSinceGoneAway()
    {
        var w = await World.NewAsync(away: false);
        var outbox = new ChatOutbox(w.H.Db, w.H.Time);
        await outbox.QueueToLinksAsync(
            ChatMessageKind.Direct, "thing:1", [w.AdaLink], new ChatMessageContent("before", null, [], []), default);
        await w.H.Db.SaveChangesAsync();

        await w.AwayAsync(w.Ada, Until);
        await outbox.QueueToLinksAsync(ChatMessageKind.Direct, "thing:1", [], new ChatMessageContent("after", null, [], []), default);
        await w.H.Db.SaveChangesAsync();

        Assert.Equal("after", ChatMessageContent.Read(Assert.Single(await w.DirectAsync()).Content)!.Title);
        Assert.Empty(await w.HeldAsync());
    }

    /// <summary>
    /// The stuck check's board with a bound workspace, its blockers channel, an owner called Ada with a link and,
    /// unless told otherwise, an approver called Bo with one.
    /// </summary>
    private sealed class World
    {
        public Harness H { get; }
        public ChatOutboxSeed Seed { get; private init; } = null!;
        public int Workspace { get; private set; }
        public Guid Ada { get; private set; }
        public int AdaLink { get; private set; }
        public int BoLink { get; private set; }

        public static async Task<World> NewAsync(bool approver = true, bool away = true)
        {
            var h = new Harness();
            var w = new World(h) { Seed = new ChatOutboxSeed(h.Db, Start) };
            w.Workspace = await w.Seed.WorkspaceAsync("TACME", w.H.ProjectId);
            await w.Seed.RoomAsync(w.Workspace, "aer-blockers");
            w.Ada = await w.MemberAsync("Ada", ProjectMemberRole.Owner);
            w.AdaLink = await w.Seed.LinkAsync(w.Workspace, w.Ada, "U1");
            if (away) await w.AwayAsync(w.Ada, Until);
            if (approver) w.BoLink = await w.Seed.LinkAsync(w.Workspace, await w.MemberAsync("Bo", ProjectMemberRole.Approver), "U2");
            return w;
        }

        private World(Harness h) => H = h;

        public async Task<Guid> MemberAsync(string name, string role)
        {
            var id = Guid.NewGuid();
            H.AppDb.People.Add(new EfPerson { Id = id, Name = name, Role = PersonRole.User, CreatedAt = Start, UpdatedAt = Start });
            await H.AppDb.SaveChangesAsync();
            H.Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = H.ProjectId, PersonId = id, Role = role, CreatedAt = Start });
            await H.Db.SaveChangesAsync();
            return id;
        }

        public async Task AwayAsync(Guid person, DateTimeOffset until)
        {
            H.Db.PersonAways.Add(new EfHatchPersonAway { PersonId = person, Until = until, SetAt = Start });
            await H.Db.SaveChangesAsync();
        }

        /// <summary>An easy question waits an hour, and then the work is built.</summary>
        public async Task UseClockAsync()
        {
            var project = await H.Db.Projects.SingleAsync(p => p.Id == H.ProjectId);
            project.QuestionClockLevel = QuestionLevels.BuildName;
            project.QuestionClockEasyMinutes = 60;
            await H.Db.SaveChangesAsync();
        }

        /// <summary>A task in progress with one open question.</summary>
        public async Task<(EfHatchIssue Issue, EfHatchComment Question)> AskAsync(
            IReadOnlyList<QuestionOptionDto> options, string? undo = null, string? level = null, int? priority = null)
        {
            var (issue, question) = await H.SeedStuckQuestionAsync();
            issue.Priority = priority;
            question.Options = Questions.WriteOptions(options);
            question.Undo = undo;
            question.Level = level;
            await H.Db.SaveChangesAsync();
            return (issue, question);
        }

        public async Task JobAsync()
        {
            await using var db = new HatchContext(H.DbOptions);
            await new AwayQuestionJob(
                db, H.Time, new ChatOutbox(db, H.Time), H.Links, RosterSeed.For(db, H.AppDb, H.Auth.Enabled),
                new StubActorDirectory(), Options.Create(H.Auth), NullLogger<AwayQuestionJob>.Instance).RunAsync(default);
        }

        /// <summary>The board's sweeps every half hour for <paramref name="span"/>.</summary>
        public async Task RunAsync(TimeSpan span)
        {
            var end = H.Time.GetUtcNow() + span;
            while (H.Time.GetUtcNow() < end)
            {
                H.Time.Advance(TimeSpan.FromMinutes(30));
                await using (var db = new HatchContext(H.DbOptions))
                    await new QuestionSettleJob(db, H.Time, NullLogger<QuestionSettleJob>.Instance).RunAsync(default);
                H.Db.ChangeTracker.Clear();
                await H.SweepAsync();
                await JobAsync();
            }
        }

        /// <summary>A failure opens on a runner of Ada's, as a heartbeat opens one.</summary>
        public async Task FailAsync(bool wall)
        {
            var actors = new StubActorDirectory();
            foreach (var person in await H.AppDb.People.AsNoTracking().ToListAsync()) actors.AddPerson(person.Name, person.Id);
            var row = new EfHatchRunnerFailure
            {
                ApiKeyId = Guid.NewGuid(), Where = "host:/checkout", Kind = RunnerFailureKinds.All[0],
                BeganAt = H.Time.GetUtcNow(), LastReportedAt = H.Time.GetUtcNow(),
            };
            H.Db.RunnerFailures.Add(row);
            await RunnerFailureMessagesTests.For(H.Db, H.Time, wall: wall, actors: actors).OpenedAsync(row, "ada-laptop", Ada, default);
            await H.Db.SaveChangesAsync();
        }

        public Task<List<EfHatchChatMessage>> DirectAsync() =>
            H.Db.ChatMessages.AsNoTracking().Where(m => m.Kind == Direct).OrderBy(m => m.Id).ToListAsync();

        public Task<List<EfHatchChatMessage>> PostsAsync() =>
            H.Db.ChatMessages.AsNoTracking().Where(m => m.Kind == Blocker).OrderBy(m => m.Id).ToListAsync();

        public Task<List<EfHatchChatHeldMessage>> HeldAsync() => H.Db.ChatHeldMessages.AsNoTracking().ToListAsync();
    }
}
