using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A board with a project its owner Ann, an admin Ada and a person not yet let in, Pat, each with a confirmed link in the
/// one workspace the project is bound to, and the part's chat pieces over it: what it says, who is told, the press, and
/// the real sender over <see cref="FakeChatProvider"/>. In memory; nothing calls Slack.
/// </summary>
internal sealed class PartChatWorld
{
    public const string Address = "https://hooks.example/reply-address";
    public const string Origin = "https://hatch.example";

    public static readonly DateTimeOffset Now = ChatOutboxTests.Now;

    private int number;

    private PartChatWorld(ChatSendJobTests.Harness chat, AppDbContext appDb)
    {
        Chat = chat;
        AppDb = appDb;
        Roster = RosterSeed.For(Db, appDb);
        Links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = Origin }));
        Proposals = new PartProposals(
            Db, Roster, Options.Create(new AuthOptions { Enabled = false }), Time, PartTestWorld.Moves(Db, Time),
            new StubActorDirectory());
        Messages = new PartProposalMessages(Db, Roster, Outbox, Links, NullLogger<PartProposalMessages>.Instance);
        Press = new PartProposalPress(
            Db, Proposals, Messages, Outbox, Roster, Provider, Links, NullLogger<PartProposalPress>.Instance);
    }

    public ChatSendJobTests.Harness Chat { get; }
    public AppDbContext AppDb { get; }
    public HatchContext Db => Chat.Db;
    public Microsoft.Extensions.Time.Testing.FakeTimeProvider Time => Chat.Time;
    public FakeChatProvider Provider => Chat.Provider;
    public ChatOutbox Outbox => Chat.Outbox;
    public ChatLinkRoster Roster { get; }
    public ChatLinks Links { get; }
    public PartProposals Proposals { get; }
    public PartProposalMessages Messages { get; }
    public PartProposalPress Press { get; }

    public EfPerson Ann { get; private set; } = null!;
    public EfPerson Ada { get; private set; } = null!;
    public EfPerson Pat { get; private set; } = null!;
    public EfHatchProject Project { get; private set; } = null!;
    public EfHatchStatus Todo { get; private set; } = null!;
    public EfHatchStatus Doing { get; private set; } = null!;
    public int Workspace { get; private set; }
    public int AnnLink { get; private set; }
    public int AdaLink { get; private set; }
    public int PatLink { get; private set; }

    public static async Task<PartChatWorld> NewAsync()
    {
        var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var world = new PartChatWorld(new ChatSendJobTests.Harness(db), RosterSeed.NewAppDb());
        await world.SeedAsync();
        return world;
    }

    private async Task SeedAsync()
    {
        Ann = Person("Ann", PersonRole.User);
        Ada = Person("Ada", PersonRole.Admin);
        Pat = Person("Pat", PersonRole.Pending);
        AppDb.People.AddRange(Ann, Ada, Pat);
        await AppDb.SaveChangesAsync();

        Project = new EfHatchProject { Key = "AER", Name = "Aer", CreatedAt = Now };
        Todo = new EfHatchStatus { Name = "to do", SortOrder = 20 };
        Doing = new EfHatchStatus { Name = "doing", SortOrder = 30 };
        Db.AddRange(Project, Todo, Doing);
        await Db.SaveChangesAsync();
        Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = Project.Id, PersonId = Ann.Id, Role = ProjectMemberRole.Owner, CreatedAt = Now });
        await Db.SaveChangesAsync();

        Workspace = await Chat.Seed.WorkspaceAsync("TACME", Project.Id);
        await Chat.SealAsync(Workspace);
        AnnLink = await Chat.Seed.LinkAsync(Workspace, Ann.Id, "UANN");
        AdaLink = await Chat.Seed.LinkAsync(Workspace, Ada.Id, "UADA");
        PatLink = await Chat.Seed.LinkAsync(Workspace, Pat.Id, "UPAT");
    }

    private static EfPerson Person(string name, PersonRole role) => new() { Name = name, Role = role, CreatedAt = Now, UpdatedAt = Now };

    public async Task<EfHatchIssue> IssueAsync()
    {
        var issue = new EfHatchIssue
        {
            ProjectId = Project.Id, Number = ++number, Type = "task", Title = $"ticket {number}", Description = "", StatusId = Todo.Id,
            Rank = number, CreatedBy = "Sam", CreatedAt = Now, UpdatedAt = Now,
        };
        Db.Issues.Add(issue);
        await Db.SaveChangesAsync();
        return issue;
    }

    public static string KeyOf(EfHatchIssue issue) => $"AER-{issue.Number}";

    /// <summary>Sets the kind's level, changing the row where it already has one, so a test can change the level later.</summary>
    public async Task SetLevelAsync(string level)
    {
        var row = await Db.PartLevels.SingleOrDefaultAsync(l => l.Kind == SetHumanWork.Name);
        if (row is null)
        {
            Db.PartLevels.Add(new EfHatchPartLevel
            {
                Kind = SetHumanWork.Name, Level = level, SetBy = Ada.Name, SetById = Ada.Id, SetAt = Now,
            });
        }
        else
        {
            row.Level = level;
            row.SetBy = Ada.Name;
            row.SetById = Ada.Id;
            row.SetAt = Time.GetUtcNow();
        }

        await Db.SaveChangesAsync();
    }

    /// <summary>A pass proposes human work for the ticket, as its answer is applied, and returns the proposal it made.</summary>
    public async Task<EfHatchPartProposal> ProposeAsync(EfHatchIssue issue, string reason = "because", long passId = 7)
    {
        Assert.Null(await Proposals.PlanAsync(passId, [new PartProposal(SetHumanWork.Name, KeyOf(issue), reason)], Time.GetUtcNow(), default));
        return await Db.PartProposals.IgnoreQueryFilters().AsNoTracking().Where(p => p.IssueId == issue.Id).OrderBy(p => p.Id).LastAsync();
    }

    public Task SweepAsync() => Messages.SweepAsync(Time.GetUtcNow(), default);

    /// <summary>Three days with no answer: every open proposal ends as expired.</summary>
    public async Task ExpireAsync()
    {
        Time.Advance(EfHatchPartProposal.Lifetime);
        await Proposals.ExpireAsync(Time.GetUtcNow(), default);
    }

    /// <summary>One tick of the real sender.</summary>
    public Task SendAsync() => Chat.TickAsync();

    public Task<List<EfHatchChatMessage>> RowsAsync() =>
        Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().OrderBy(m => m.Id).ToListAsync();

    public static ChatMessageContent ContentOf(EfHatchChatMessage row) => ChatMessageContent.Read(row.Content)!;

    /// <summary>The proposal's own message row, or null.</summary>
    public Task<EfHatchChatMessage?> RowOfAsync(EfHatchPartProposal proposal) =>
        Db.ChatMessages.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(m => m.Subject == PartProposalMessages.SubjectOf(proposal.Id));

    public async Task<EfHatchPartProposal> ReloadAsync(EfHatchPartProposal proposal) =>
        await Db.PartProposals.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.Id == proposal.Id);

    public async Task<EfHatchIssue> ReloadAsync(EfHatchIssue issue)
    {
        Db.ChangeTracker.Clear();
        return await Db.Issues.SingleAsync(i => i.Id == issue.Id);
    }

    /// <summary>The stuck check's own direct message about a ticket, to Ann's link, queued as the check queues it.</summary>
    public async Task<long> TicketMessageAsync(EfHatchIssue issue, int? link = null)
    {
        await Outbox.QueueToLinksAsync(
            ChatMessageKind.Direct, $"ticket:{issue.Id}", [link ?? AnnLink], new ChatMessageContent($"{KeyOf(issue)} stuck", null, [], []), default);
        await Db.SaveChangesAsync();
        return (await Db.ChatMessages.SingleAsync(m => m.Subject == $"ticket:{issue.Id}")).Id;
    }

    /// <summary>A press of a button on a proposal's message, from the member the message went to unless told otherwise.</summary>
    public ChatPress PressOf(string actionId, string messageId, string member = "UANN") =>
        new(member, $"D-{member}", messageId, actionId, null, Address);

    public static string Button(long proposalId, ChatProposalVerb verb) => ChatProposalAction.Write(proposalId, verb);

    // ---- The part ----

    private async Task<EfHatchPart> PartAsync()
    {
        var part = await Db.Parts.FirstOrDefaultAsync();
        if (part is not null) return part;

        part = new EfHatchPart { Name = EfHatchPart.Board, GlanceModel = "small", LookModel = "large", GapMinutes = 15, PassesPerDay = 48 };
        Db.Parts.Add(part);
        await Db.SaveChangesAsync();
        return part;
    }

    /// <summary>A pass that ended done at this moment, having said these things. The part is left as it was: off, if it was.</summary>
    public async Task<long> PassAsync(IReadOnlyList<PartSay> said)
    {
        var part = await PartAsync();
        var pass = new EfHatchPartPass
        {
            PartId = part.Id, CreatedAt = Time.GetUtcNow(), EndedAt = Time.GetUtcNow(), Outcome = EfHatchPartPass.Done, Head = "", GlanceText = "",
            NotebookBefore = "[]", Say = JsonSerializer.Serialize(said, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        Db.PartPasses.Add(pass);
        await Db.SaveChangesAsync();
        return pass.Id;
    }

    /// <summary>Turns the part on, with a pass open at this moment so a look makes none and reads no list.</summary>
    public async Task PartOnAsync()
    {
        (await PartAsync()).ApiKeyId = Guid.NewGuid();
        await OpenPassAsync();
    }

    public async Task OpenPassAsync()
    {
        Db.PartPasses.Add(new EfHatchPartPass { PartId = (await PartAsync()).Id, CreatedAt = Time.GetUtcNow(), Head = "", GlanceText = "", NotebookBefore = "[]" });
        await Db.SaveChangesAsync();
    }

    /// <summary>The part's job, over this world, with no list to read: it is only ever given a part with a pass open.</summary>
    public PartJob Job() =>
        new(Db, null!, new Gate(), Options.Create(new HatchOptions()), Time, NullLogger<PartJob>.Instance, Proposals, null, Messages);

    private sealed class Gate : IPartLock
    {
        public Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct) =>
            Task.FromResult<IAsyncDisposable?>(new Held());

        private sealed class Held : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
