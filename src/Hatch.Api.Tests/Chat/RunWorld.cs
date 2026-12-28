using System.Runtime.CompilerServices;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// What the tests of a run stand on: <see cref="DirectConversationWorld"/> with a workspace that has an app-level
/// token, the run's pieces, and a waiting list built by hand from the questions on the board so no scan is needed. The
/// list is what a reread would say, so an answered question leaves it, as it does the real one.
/// </summary>
internal sealed class RunWorld
{
    public const string Reply = "https://chat.example.test/reply";

    private int numbers;
    private int statusId;
    private bool wall;
    private bool moves;

    public DirectConversationWorld W { get; private set; } = null!;
    public HandBuiltList List { get; private set; } = null!;
    public StubFinisher Stub { get; } = new();
    /// <summary>The finishers the run was built with.</summary>
    public IWaitingFinisher[]? Finishers { get; private set; }

    public IWaitingFinisher FinisherFor(string kind) => Finishers!.First(f => f.Handles(kind));

    public ChatWaitingRun Run { get; private set; } = null!;
    public ChatWaitingRunStarter Starter { get; private set; } = null!;
    public ChatWaitingRunPress Press { get; private set; } = null!;
    public ChatLinks Links { get; private set; } = null!;
    public string ProjectKey { get; private set; } = "";

    /// <summary>The columns of a world made with <c>moves</c>, left to right: To Do, In Progress (implementation), In Review (awaiting review), Approved (protected), Done (terminal).</summary>
    public int ToDo { get; private set; }
    public int InProgress { get; private set; }
    public int InReview { get; private set; }
    public int Approved { get; private set; }
    public int Done { get; private set; }

    public HatchContext Db => W.Db;
    public FakeChatProvider Provider => W.Provider;

    /// <param name="database">Postgres, where a lock holds; skips where there is none.</param>
    /// <param name="wall">Whether the wall is up: a person's scope then narrows what they may answer.</param>
    /// <param name="appToken">Whether the workspace has an app-level token, which a press needs to arrive at all.</param>
    /// <param name="moves">Whether the four finishers that move a ticket, and the stalled and finding finishers, stand in place of the stub, over a board of the columns above.</param>
    public static async Task<RunWorld> NewAsync(
        bool database = false, bool wall = false, bool appToken = true, bool moves = false, [CallerFilePath] string owner = "")
    {
        var r = new RunWorld { W = await DirectConversationWorld.NewAsync(database, wall, owner: owner) };
        var w = r.W;

        if (appToken)
        {
            (await w.Db.ChatWorkspaces.SingleAsync(x => x.Id == w.Workspace)).AppToken = "sealed-app-token";
            await w.Db.SaveChangesAsync();
        }

        r.ProjectKey = (await w.Db.Projects.SingleAsync(p => p.Id == w.Project)).Key;
        r.statusId = (await w.Db.Statuses.FirstAsync()).Id;
        r.Links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = DirectConversationWorld.Origin }));

        r.wall = wall;
        r.moves = moves;
        if (moves) await r.SeedBoardAsync();
        r.List = new HandBuiltList(w.Db);
        (r.Run, r.Starter, r.Press) = r.Build(w.Db, w.AppDb, w.Filer, r.List);
        return r;
    }

    /// <summary>The run's pieces over one context, as a request's scope would make them.</summary>
    private (ChatWaitingRun Run, ChatWaitingRunStarter Starter, ChatWaitingRunPress Press) Build(
        HatchContext db, AppDbContext appDb, ChatMentionFiler filer, IWaitingForPerson list)
    {
        var answers = new QuestionAnswers(db, W.Time, new ChatOutbox(db, W.Time), Links);
        var roster = RosterSeed.For(db, appDb, wall);
        var presses = new QuestionPresses(db, roster, answers, Options.Create(new AuthOptions { Enabled = wall }));

        var question = new QuestionFinisher(db, presses, roster, Links);
        var prose = new ProseQuestionFinisher(db);
        IWaitingFinisher[] finishers = moves ? [question, prose, .. MoveFinishers(db, roster)] : [question, prose, Stub];
        Finishers ??= finishers;
        var run = new ChatWaitingRun(db, list, finishers, filer, W.Provider, Links, W.Time, NullLogger<ChatWaitingRun>.Instance);
        var conversations = W.ConversationsFor(db, appDb);
        var router = new ChatConversationRouter(db, appDb, conversations, W.Time);
        var auth = Options.Create(new AuthOptions { Enabled = wall });
        var typed = new RunTypedWords(db, answers, roster, auth, Links, W.Time);
        var starter = new ChatConversationStarter(db, conversations, W.Time);
        var ask = new RunAsk(db, appDb, conversations, starter, Links, W.Time);
        return (run, new ChatWaitingRunStarter(router, run, new ChatWaitingRunReply(db, run, filer, Links, W.Time)), new ChatWaitingRunPress(
            db, finishers, run, filer, typed, ask, W.Provider, Links, W.Time, NullLogger<ChatWaitingRunPress>.Instance));
    }

    /// <summary>The finishers that move a ticket, over one context, as a request's scope would make them.</summary>
    private IWaitingFinisher[] MoveFinishers(HatchContext db, ChatLinkRoster roster)
    {
        var chat = new ChangelogMessages(new ChatOutbox(db, W.Time), Links, db);
        var issueMoves = new IssueMoves(db, new StubActorDirectory(), TestClaims.With(), new RankService(db), W.Time, chat);
        var auth = Options.Create(new AuthOptions { Enabled = wall });
        return
        [
            new ReviewFinisher(db, issueMoves, roster, auth), new CloseFinisher(db, issueMoves, roster, auth),
            new HumanWorkFinisher(db, issueMoves, roster, auth), new AmbitionFinisher(db, issueMoves, roster, auth),
            new StalledFinisher(db, roster, auth, W.Time),
            new FindingFinisher(db, new FindingBugFiler(
                db, new RankService(db), new StubActorDirectory(), TestClaims.With(), W.Time, Options.Create(new HatchOptions())), roster, auth),
        ];
    }

    private async Task SeedBoardAsync()
    {
        EfHatchStatus Column(string name, int order, Action<EfHatchStatus>? set = null)
        {
            var status = new EfHatchStatus { Name = name, SortOrder = order };
            set?.Invoke(status);
            Db.Statuses.Add(status);
            return status;
        }

        var todo = Column("To Do", 20);
        var progress = Column("In Progress", 30, s => { s.IsImplementation = true; s.IsWip = true; });
        var review = Column("In Review", 40, s => s.IsWip = true);
        var approved = Column("Approved", 50, s => s.IsProtected = true);
        var done = Column("Done", 60, s => s.IsTerminal = true);
        await Db.SaveChangesAsync();
        (ToDo, InProgress, InReview, Approved, Done) = (todo.Id, progress.Id, review.Id, approved.Id, done.Id);
    }

    /// <summary>A ticket in a column, with a pull request where <paramref name="pullRequest"/> is given.</summary>
    public async Task<EfHatchIssue> TicketAsync(int statusId, string type = "story", string? pullRequest = null, string? title = null)
    {
        var number = ++numbers;
        var issue = new EfHatchIssue
        {
            ProjectId = W.Project, Number = number, Type = type, Title = title ?? $"Ticket {number}", Description = "",
            StatusId = statusId, Rank = 1024 * number, PullRequestUrl = pullRequest,
            CreatedBy = "operator", CreatedAt = W.Time.GetUtcNow(), UpdatedAt = W.Time.GetUtcNow(),
        };
        Db.Issues.Add(issue);
        await Db.SaveChangesAsync();
        return issue;
    }

    /// <summary>Ann's role on the project, which decides whether she may move a ticket into a protected column.</summary>
    public async Task GiveAnnAsync(string role)
    {
        Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = W.Project, PersonId = W.Ann.Id, Role = role, CreatedAt = W.Time.GetUtcNow() });
        await Db.SaveChangesAsync();
    }

    /// <summary>A press handler on a context of its own, for two presses that must not share one.</summary>
    public ChatWaitingRunPress PressOn(HatchContext db, AppDbContext appDb) =>
        Build(db, appDb, W.FilerFor(db, appDb), new HandBuiltList(db)).Press;

    /// <summary>A run starter (which offers replies) on a context of its own, for two copies of a message that must not share one.</summary>
    public ChatWaitingRunStarter StarterOn(HatchContext db, AppDbContext appDb) =>
        Build(db, appDb, W.FilerFor(db, appDb), new HandBuiltList(db)).Starter;

    public string Key(int number) => IssueKey.Format(ProjectKey, number);

    /// <summary>A ticket with a question on it that has options, the first recommended. Returns the ticket's number and the question.</summary>
    public async Task<(int Number, EfHatchIssue Issue, EfHatchComment Question)> AskAsync(
        string body, params string[] options)
    {
        var number = ++numbers;
        var issue = new EfHatchIssue
        {
            ProjectId = W.Project, Number = number, Type = "task", Title = $"Ticket {number}", Description = "",
            StatusId = statusId, Rank = 1024 * number, CreatedBy = "operator", CreatedAt = W.Time.GetUtcNow(), UpdatedAt = W.Time.GetUtcNow(),
        };
        Db.Issues.Add(issue);
        await Db.SaveChangesAsync();

        return (number, issue, await AddQuestionAsync(issue, body, options));
    }

    /// <summary>A ticket with a question on it that has no options. Returns the ticket's number and the question.</summary>
    public async Task<(int Number, EfHatchIssue Issue, EfHatchComment Question)> AskProseAsync(string body)
    {
        var (number, issue, question) = await AskAsync(body);
        question.Options = null;
        await Db.SaveChangesAsync();
        return (number, issue, question);
    }

    /// <summary>The waiting item for a prose question, as the list would give it; it stands while the question is unanswered.</summary>
    public WaitingItemDto ProseItem(EfHatchIssue issue, EfHatchComment question)
    {
        var item = Item(WaitingKinds.QuestionProse, Key(issue.Number), 1);
        List.Extra.Add(item);
        List.Stands = async i => i.Kind != WaitingKinds.QuestionProse || !await Db.Comments.AnyAsync(a => a.AnswersId == question.Id);
        return item;
    }

    /// <summary>Another question on a ticket already filed, asked a little later than the last.</summary>
    public async Task<EfHatchComment> AddQuestionAsync(EfHatchIssue issue, string body, params string[] options)
    {
        var labels = options.Length == 0 ? ["yes", "no"] : options;
        var question = new EfHatchComment
        {
            IssueId = issue.Id, Author = "hatch-agent", AuthorKind = ActorKind.Key, Body = body,
            Kind = EfHatchComment.Question, Level = QuestionLevels.HoldName,
            Options = Questions.WriteOptions(labels.Select((l, i) => new QuestionOptionDto(l, Recommended: i == 0)).ToList()),
            CreatedAt = W.Time.GetUtcNow().AddSeconds(++numbers),
        };
        Db.Comments.Add(question);
        await Db.SaveChangesAsync();
        return question;
    }

    /// <summary>A message from Ann in a direct message that starts its own thread, run through every handler in order.</summary>
    public async Task<ChatMessagePosted> SayAsync(string text, string? thread = null, string member = "U1", string? id = null)
    {
        var message = W.Said(text, id: id, thread: thread, member: member);
        await W.Filer.HandleAsync(W.Workspace, message, default);
        await W.Handler.HandleAsync(W.Workspace, message, default);
        await W.Direct.HandleAsync(W.Workspace, message, default);
        await Starter.HandleAsync(W.Workspace, message, default);
        return message;
    }

    public Task<List<EfHatchChatWaitingRun>> RunsAsync() =>
        Db.ChatWaitingRuns.AsNoTracking().Where(r => r.WorkspaceId == W.Workspace).OrderBy(r => r.Id).ToListAsync();

    public Task<List<EfHatchChatWaitingRunItem>> ItemsAsync() =>
        Db.ChatWaitingRunItems.AsNoTracking().Where(i => i.Run!.WorkspaceId == W.Workspace).OrderBy(i => i.Id).ToListAsync();

    /// <summary>The press of a button on an item's message.</summary>
    public ChatPress Pressed(EfHatchChatWaitingRunItem item, string verb, string member = "U1", string? message = null) =>
        new(member, DirectConversationWorld.Channel, message ?? item.MessageId!, ChatRunAction.Write(item.Id, verb), null, Reply);

    public async Task PressAsync(EfHatchChatWaitingRunItem item, string verb, string member = "U1") =>
        await Press.HandleAsync(W.Workspace, Pressed(item, verb, member), default);

    /// <summary>The ids of the buttons on a posted message, in order.</summary>
    public static List<ChatRunTarget> Buttons(ChatMessageContent content) =>
        (content.Actions ?? []).Select(a => ChatRunAction.Read(a.Id)!).ToList();

    public Task<List<EfHatchComment>> AnswersAsync() =>
        Db.Comments.AsNoTracking().Where(c => c.Kind == EfHatchComment.Answer).OrderBy(c => c.Id).ToListAsync();

    /// <summary>The waiting list, from the questions on the board, with <see cref="Extra"/> items before them.</summary>
    internal sealed class HandBuiltList(HatchContext db) : IWaitingForPerson
    {
        /// <summary>Items that are no question's, ahead of the questions.</summary>
        public List<WaitingItemDto> Extra { get; } = [];

        /// <summary>Whether an extra item still stands, asked at each read, as the real list drops what was cleared. Null keeps them all.</summary>
        public Func<WaitingItemDto, Task<bool>>? Stands { get; set; }

        public int Reads { get; private set; }

        public async Task<WaitingDto> ReadAsync(Guid personId, CancellationToken ct)
        {
            Reads++;

            var open = await Questions.Open(db)
                .Where(c => c.Options != null)
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .Select(c => new { c.IssueId, ProjectKey = c.Issue!.Project!.Key, c.Issue.Number, c.Issue.Title, c.Body, c.CreatedAt })
                .ToListAsync(ct);

            var items = open.GroupBy(q => q.IssueId).Select(g =>
            {
                var first = g.First();
                var key = IssueKey.Format(first.ProjectKey, first.Number);
                return new WaitingItemDto(
                    WaitingKinds.QuestionOptions, key, first.ProjectKey, first.Title, $"Pick an option for the question on {key}.",
                    first.Body, first.CreatedAt, 1, 1, 1, WaitingClearers.Person, []);
            });

            var extra = new List<WaitingItemDto>();
            foreach (var item in Extra)
                if (Stands is null || await Stands(item)) extra.Add(item);

            return new WaitingDto([.. extra, .. items]);
        }
    }

    /// <summary>A finisher for a kind that takes ten minutes, so the run's clock has something to refuse.</summary>
    internal sealed class StubFinisher : IWaitingFinisher
    {
        public List<string> Offered { get; } = [];
        public List<string> Finished { get; } = [];

        public bool Handles(string kind) => kind == WaitingKinds.Review;

        public Task<WaitingOffer?> OfferAsync(WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct)
        {
            Offered.Add(item.Key ?? "");
            return Task.FromResult<WaitingOffer?>(new WaitingOffer("stub", ["Read the pull request."], [new WaitingButton("ok", "Approve", Primary: true)]));
        }

        public Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct)
        {
            Finished.Add(row.IssueKey ?? "");
            return Task.FromResult<WaitingFinish>(new WaitingFinish.Finished($"Approved {row.IssueKey}."));
        }
    }

    /// <summary>An item of <paramref name="kind"/> for a ticket, as the waiting list would give it.</summary>
    public static WaitingItemDto Item(string kind, string key, int minutes, IReadOnlyList<WaitingTicketDto>? tickets = null) =>
        new(kind, key, "P", "A ticket", $"Do the thing on {key}.", "It waits for a person.",
            ChatOutboxTests.Now, minutes, 1, 1, WaitingClearers.Person, [], tickets);

    public static WaitingItemDto Review(string key, int minutes = 10) =>
        new(WaitingKinds.Review, key, "P", "A review", $"Review the pull request for {key}.", "It waits for a person.",
            ChatOutboxTests.Now, minutes, 3, 3, WaitingClearers.Approver, []);
}
