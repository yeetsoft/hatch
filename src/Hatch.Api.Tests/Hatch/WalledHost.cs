using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Quartz;

namespace Hatch.Api.Tests.Hatch;

/// <summary>A person made straight in the database, with the scope row that decides what they see.</summary>
internal sealed record WalledPerson(Guid Id, string Name, string Scope, PersonRole Role);

/// <summary>An API key, with the one secret it will ever show and the person who owns it, if any.</summary>
internal sealed record WalledKey(string Name, Guid? OwnerId, string Secret);

/// <summary>
/// Ids the seed does not hand back and a probe needs: a playbook and the
/// proposals on each side, a trunk build and a finding on each side, and two columns a
/// playbook can run between. The list's own playbook, proposals, finding and a
/// room bound to it alone sit beside them.
/// </summary>
/// <param name="ProposalsA">
/// Every pending proposal a caller scoped to project A reads. Deciding
/// proposals takes the exact pending set, so a probe naming only one would be
/// refused for the set and not for the project.
/// </param>
internal sealed record WalledIds(
    int PlaybookA, int PlaybookB, int[] ProposalsA, int[] ProposalsB, long TrunkBuildA, long TrunkBuildB,
    long FindingA, long FindingB, int Todo, int Done, int ChatWorkspaceId, int ChatRoomId, int ChatRoomOnlyA, int ChatRoomOnlyB,
    int PlaybookList, int[] ProposalsList, long FindingList, int ChatRoomOnlyList);

/// <summary>
/// The real host with the wall up, over a migrated scratch database that holds
/// the scope seed, three people and the two projects they are scoped against.
/// </summary>
/// <remarks>
/// Built the way <see cref="MinimalStartupTests"/> builds its host: two scratch
/// databases and the factory. The databases arrive migrated, each a copy of the template
/// the process migrates once (<see cref="MinimalDatabases.CreateMigratedAsync"/>):
/// a case here is about the wall, and replaying every migration for each one
/// is what ran the api job out of time in HA-3292. Nothing is mocked. A person
/// acts through a real grant and a key through a real secret, so the role gate
/// and the scope filter run exactly as they do for a browser and for a runner.
///
/// <para>The wall works over plain HTTP here: <c>Auth:EnforceInProcess</c>
/// defaults to true, the https redirect is only added when configured, and
/// <see cref="AuthCookie.ReadAll"/> matches the cookie by name alone, so a
/// hand-set <c>Cookie</c> header on the test server is read.</para>
/// </remarks>
internal sealed class WalledHost : IAsyncDisposable
{
    public const string HiddenMarker = "hidden-marker";
    public const string VisibleMarker = "visible-marker";

    /// <summary>On the list's issue, comment and dream: a body that holds it says a list's text got out.</summary>
    public const string ListMarker = "list-marker";

    private readonly string hatch;
    private readonly string quartz;
    private readonly MinimalFactory factory;
    private readonly Deadline deadline;
    private readonly CapturedLogs logs;
    private readonly List<HttpClient> clients = [];
    private bool started;

    private WalledHost(
        string hatch, string quartz, MinimalFactory factory, Deadline deadline, CapturedLogs logs, ScopeSeed seed, WalledIds ids,
        WalledPerson none, WalledPerson some, WalledPerson all)
    {
        this.hatch = hatch;
        this.quartz = quartz;
        this.factory = factory;
        this.deadline = deadline;
        this.logs = logs;
        Seed = seed;
        Ids = ids;
        None = none;
        Some = some;
        All = all;
    }

    /// <summary>The scratch database the host runs over, for a case that reads or writes a row the routes do not.</summary>
    public string ConnectionString => hatch;

    public ScopeSeed Seed { get; }

    public WalledIds Ids { get; }

    /// <summary>A user whose scope is <c>none</c>.</summary>
    public WalledPerson None { get; }

    /// <summary>An admin who owns project A, scoped to project A alone.</summary>
    public WalledPerson Some { get; }

    /// <summary>A user whose scope is <c>all</c>.</summary>
    public WalledPerson All { get; }

    /// <param name="webRoot">The directory the host serves bundles out of, for a case about a page rather than a route. Left out, it serves none.</param>
    /// <param name="services">Applied after the host's own registrations, for a case that needs something more than the host that ships - a controller of its own, say.</param>
    /// <param name="board">
    /// Run with the scratch database's connection string after the scope seed is written and before the host starts,
    /// for a case that counts what a route reads off a board of its own: it empties the Hatch tables
    /// (<see cref="HatchDatabase.EmptyAsync"/>) and writes that board. Nothing the scope seed made is left,
    /// so <see cref="Seed"/> and <see cref="Ids"/> name rows that are gone; the people and keys are not Hatch's and stay.
    /// </param>
    public static async Task<WalledHost> StartAsync(
        Deadline deadline, CapturedLogs logs, string? webRoot = null, Action<IServiceCollection>? services = null,
        Func<string, Task>? board = null)
    {
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);

        MinimalFactory? factory = null;
        try
        {
            var (seed, ids, none, some, all) = await deadline.BoundAsync("seeding", () => SeedAsync(hatch));
            if (board is not null) await deadline.BoundAsync("writing the board", () => board(hatch));

            // The report PDF route would need a browser, which not every machine has; its file is
            // answered as the text of the report it would print, so a body check reads what a file carries.
            factory = new MinimalFactory(hatch, quartz, logs, webRoot, walled: true, services: registrations =>
            {
                registrations.RemoveAll<IReportPrinter>();
                registrations.AddSingleton<IReportPrinter, SerializingReportPrinter>();
                services?.Invoke(registrations);
            });
            return new WalledHost(hatch, quartz, factory, deadline, logs, seed, ids, none, some, all);
        }
        catch
        {
            if (factory is not null) await factory.DisposeAsync();
            await MinimalDatabases.DropAsync(hatch, quartz);
            throw;
        }
    }

    /// <summary>
    /// The seed through an unscoped context, then the people. B's issue, comment,
    /// dream and pitch carry <see cref="HiddenMarker"/>, A's carry
    /// <see cref="VisibleMarker"/> and the list's carry <see cref="ListMarker"/>,
    /// so a body that holds one says whose text it is.
    /// </summary>
    /// <remarks>
    /// The list's rows are read and written through a context let through to
    /// the list: a list ignores scope, so a plain context cannot see them.
    /// </remarks>
    private static async Task<(ScopeSeed, WalledIds, WalledPerson, WalledPerson, WalledPerson)> SeedAsync(string hatch)
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
        await using var db = new HatchContext(options);

        var seed = await ScopeSeed.SeedAsync(db);

        // Let through to the list, so the markers can be written onto its rows.
        await using var inList = ScopeSeed.Request(options, VisibleProjects.Everything, [seed.List.Project]);

        foreach (var (issueId, dreamId, marker) in new[]
        {
            (seed.IssueA, seed.DreamA, VisibleMarker),
            (seed.IssueB, seed.DreamB, HiddenMarker),
            (seed.List.Issue, seed.List.Dream, ListMarker),
        })
        {
            var issue = await inList.Issues.SingleAsync(i => i.Id == issueId);
            issue.Title = $"{issue.Title} {marker}";
            issue.Description = $"{marker} description";

            var comment = await inList.Comments.FirstAsync(c => c.IssueId == issueId);
            comment.Body = $"{marker} comment";

            var dream = await inList.Dreams.SingleAsync(d => d.Id == dreamId);
            dream.Body = $"{marker} dream";
        }

        // A list holds no pitch, so only the boards' two carry a marker.
        foreach (var (pitchId, marker) in new[] { (seed.PitchA, VisibleMarker), (seed.PitchB, HiddenMarker) })
        {
            var pitch = await inList.Pitches.SingleAsync(p => p.Id == pitchId);
            pitch.Title = $"{marker} pitch";
            pitch.Body = $"{marker} pitch body";
        }

        await inList.SaveChangesAsync();

        var todo = await db.Statuses.SingleAsync(s => s.Name == "todo");
        var done = await db.Statuses.SingleAsync(s => s.Name == "done");
        var playbooks = await db.Playbooks.AsNoTracking().Where(p => p.FromStatusId == todo.Id).ToListAsync();
        var playbookA = playbooks.Single(p => p.ProjectId == seed.ProjectA);
        var playbookB = playbooks.Single(p => p.ProjectId == seed.ProjectB);
        var playbookGlobal = playbooks.Single(p => p.ProjectId is null);

        var proposals = await db.PlaybookProposals.AsNoTracking().Include(p => p.Changes).ToListAsync();
        var proposalsA = proposals
            .Where(p => p.IssueId == seed.IssueA
                || (p.IssueId is null && p.Changes.Any(c => c.PlaybookId == playbookA.Id || c.PlaybookId == playbookGlobal.Id)))
            .Select(p => p.Id).Order().ToArray();
        var proposalsB = proposals.Where(p => p.IssueId == seed.IssueB).Select(p => p.Id).Order().ToArray();

        var trunkBuilds = await db.TrunkBuilds.AsNoTracking().ToListAsync();
        var findings = await db.GooseFindings.AsNoTracking().ToListAsync();

        // A workspace bound to both A and B, with one room chosen to both -
        // what ScopeRouteMatrixTests probes the chat project-naming routes
        // with. The context here reads and writes unbounded, as the rest of
        // this seed does.
        var chatNow = DateTimeOffset.UtcNow;
        var chatWorkspace = new EfHatchChatWorkspace
        {
            Provider = "fake", ExternalId = "T-MATRIX", Name = "matrix", Token = SecretObfuscator.Obfuscate("xoxb-matrix-seed"),
            CreatedAt = chatNow, UpdatedAt = chatNow,
        };
        db.ChatWorkspaces.Add(chatWorkspace);
        await db.SaveChangesAsync();

        db.ChatWorkspaceProjects.AddRange(
            new EfHatchChatWorkspaceProject { WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectA, CreatedAt = chatNow },
            new EfHatchChatWorkspaceProject { WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectB, CreatedAt = chatNow });

        var chatRoom = new EfHatchChatRoom
        {
            WorkspaceId = chatWorkspace.Id, ExternalId = "C-MATRIX", Name = "matrix-room", AllProjects = false,
            CreatedAt = chatNow, UpdatedAt = chatNow,
        };
        db.ChatRooms.Add(chatRoom);
        await db.SaveChangesAsync();

        db.ChatRoomProjects.AddRange(
            new EfHatchChatRoomProject { RoomId = chatRoom.Id, WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectA },
            new EfHatchChatRoomProject { RoomId = chatRoom.Id, WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectB });
        await db.SaveChangesAsync();

        // Two more rooms, one carrying only A and one only B: what the report
        // schedule routes are probed with, so a hidden room can differ from a
        // visible one. Neither holds a schedule at the start.
        var roomOnlyA = new EfHatchChatRoom
        {
            WorkspaceId = chatWorkspace.Id, ExternalId = "C-MATRIX-A", Name = "matrix-room-a", AllProjects = false,
            CreatedAt = chatNow, UpdatedAt = chatNow,
        };
        var roomOnlyB = new EfHatchChatRoom
        {
            WorkspaceId = chatWorkspace.Id, ExternalId = "C-MATRIX-B", Name = "matrix-room-b", AllProjects = false,
            CreatedAt = chatNow, UpdatedAt = chatNow,
        };
        var roomOnlyList = new EfHatchChatRoom
        {
            WorkspaceId = chatWorkspace.Id, ExternalId = "C-MATRIX-L", Name = "matrix-room-l", AllProjects = false,
            CreatedAt = chatNow, UpdatedAt = chatNow,
        };
        db.ChatRooms.AddRange(roomOnlyA, roomOnlyB, roomOnlyList);
        await db.SaveChangesAsync();

        db.ChatRoomProjects.AddRange(
            new EfHatchChatRoomProject { RoomId = roomOnlyA.Id, WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectA },
            new EfHatchChatRoomProject { RoomId = roomOnlyB.Id, WorkspaceId = chatWorkspace.Id, ProjectId = seed.ProjectB });
        await db.SaveChangesAsync();

        // The list's workspace binding and its room are written through the
        // list's own context: a binding to a list reads as absent to every
        // other. The workspace binding comes first, which the room's rests on.
        inList.ChatWorkspaceProjects.Add(
            new EfHatchChatWorkspaceProject { WorkspaceId = chatWorkspace.Id, ProjectId = seed.List.Project, CreatedAt = chatNow });
        await inList.SaveChangesAsync();

        inList.ChatRoomProjects.Add(
            new EfHatchChatRoomProject { RoomId = roomOnlyList.Id, WorkspaceId = chatWorkspace.Id, ProjectId = seed.List.Project });
        await inList.SaveChangesAsync();

        var ids = new WalledIds(
            playbookA.Id, playbookB.Id, proposalsA, proposalsB,
            trunkBuilds.Single(t => t.Canonical == ScopeSeed.CanonicalA).Id,
            trunkBuilds.Single(t => t.Canonical == ScopeSeed.CanonicalB).Id,
            findings.Single(f => f.ProjectId == seed.ProjectA).Id,
            findings.Single(f => f.ProjectId == seed.ProjectB).Id,
            todo.Id, done.Id, chatWorkspace.Id, chatRoom.Id, roomOnlyA.Id, roomOnlyB.Id,
            seed.List.Playbook, seed.List.Proposals, seed.List.Finding, roomOnlyList.Id);

        // People straight in the database. A grant and a key are made later,
        // through the services, once the host is up.
        var now = DateTimeOffset.UtcNow;
        await using var app = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(hatch).Options);
        var none = new EfPerson { Name = "scope none", Role = PersonRole.User, CreatedAt = now, UpdatedAt = now };
        var some = new EfPerson { Name = "scope some", Role = PersonRole.Admin, CreatedAt = now, UpdatedAt = now };
        var all = new EfPerson { Name = "scope all", Role = PersonRole.User, CreatedAt = now, UpdatedAt = now };
        app.People.AddRange(none, some, all);
        await app.SaveChangesAsync();

        db.PersonScopes.AddRange(
            new EfHatchPersonScope { PersonId = none.Id, Mode = PersonScopeMode.None, UpdatedBy = "test", UpdatedAt = now },
            new EfHatchPersonScope { PersonId = some.Id, Mode = PersonScopeMode.Some, UpdatedBy = "test", UpdatedAt = now },
            new EfHatchPersonScope { PersonId = all.Id, Mode = PersonScopeMode.All, UpdatedBy = "test", UpdatedAt = now });
        db.PersonScopeProjects.Add(new EfHatchPersonScopeProject { PersonId = some.Id, ProjectId = seed.ProjectA });

        // An owner of A, so a write the scope allows is not refused for role.
        db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = seed.ProjectA, PersonId = some.Id, Role = ProjectMemberRole.Owner, CreatedAt = now,
        });
        await db.SaveChangesAsync();

        return (
            seed, ids,
            new WalledPerson(none.Id, none.Name, PersonScopeMode.None, none.Role),
            new WalledPerson(some.Id, some.Name, PersonScopeMode.Some, some.Role),
            new WalledPerson(all.Id, all.Name, PersonScopeMode.All, all.Role));
    }

    /// <summary>
    /// A client that sends the person's grant as the cookie the wall reads. It
    /// also says it is a browser (<c>Sec-Fetch-Mode</c>), which the playbook
    /// writes ask of a person: a person who did not would be refused for that
    /// and not for the project.
    /// </summary>
    public async Task<HttpClient> AsPersonAsync(WalledPerson person)
    {
        var client = await NewClientAsync();

        var token = await deadline.BoundAsync($"redeeming a grant for {person.Name}", async () =>
        {
            using var scope = factory.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

            var invite = await auth.CreateInviteAsync(person.Name, person.Id, isBootstrap: false, CancellationToken.None);
            var redeemed = await auth.RedeemAsync(invite.Code, person.Name, "walled-host-test", null, CancellationToken.None);
            Assert.True(redeemed.Succeeded, $"redeeming a grant for {person.Name}: {redeemed.Error}");

            return redeemed.Token!;
        });

        var cookie = factory.Services.GetRequiredService<IOptions<AuthOptions>>().Value.CookieName;
        client.DefaultRequestHeaders.Add("Cookie", $"{cookie}={token}");
        client.DefaultRequestHeaders.Add("Sec-Fetch-Mode", "cors");
        return client;
    }

    /// <summary>A client that presents nothing at all: a browser nobody has signed in.</summary>
    public Task<HttpClient> AsNobodyAsync() => NewClientAsync();

    /// <summary>Mints a key, owned by <paramref name="owner"/> or by nobody.</summary>
    public async Task<WalledKey> MintKeyAsync(string name, WalledPerson? owner)
    {
        await EnsureStartedAsync();

        return await deadline.BoundAsync($"minting key {name}", async () =>
        {
            using var scope = factory.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();

            var created = await auth.CreateApiKeyAsync(name, owner?.Id, CancellationToken.None);
            Assert.True(created is not null, $"key {name} was not minted: the name is taken");

            return new WalledKey(name, owner?.Id, created!.Secret);
        });
    }

    /// <summary>
    /// A person made straight in the database with no scope row, which reads as
    /// <c>all</c>. For a case about what happens to a person, and so to what
    /// they own, rather than about what they see.
    /// </summary>
    public async Task<WalledPerson> AddPersonAsync(string name, PersonRole role)
    {
        await EnsureStartedAsync();

        return await deadline.BoundAsync($"adding {name}", async () =>
        {
            var now = DateTimeOffset.UtcNow;
            await using var app = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(hatch).Options);
            var person = new EfPerson { Name = name, Role = role, CreatedAt = now, UpdatedAt = now };
            app.People.Add(person);
            await app.SaveChangesAsync();

            return new WalledPerson(person.Id, person.Name, PersonScopeMode.All, person.Role);
        });
    }

    /// <summary>
    /// Makes <paramref name="person"/> an owner of the list - the most privileged
    /// membership a list has, and so the one a later increment would first let
    /// through to it.
    /// </summary>
    public Task MakeOwnerOfListAsync(WalledPerson person) => AddToListAsync(person, ProjectMemberRole.Owner);

    /// <summary>Makes <paramref name="person"/> a plain member of the list: one who reads it and changes nothing.</summary>
    public Task MakeMemberOfListAsync(WalledPerson person) => AddToListAsync(person, ProjectMemberRole.Member);

    private async Task AddToListAsync(WalledPerson person, string role)
    {
        await EnsureStartedAsync();

        await deadline.BoundAsync($"making {person.Name} a {role} of the list", async () =>
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
            await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [Seed.List.Project]);

            db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = Seed.List.Project, PersonId = person.Id, Role = role, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Lets <paramref name="key"/> into the list as <paramref name="person"/>'s agent, by writing the row the route writes. The key
    /// then reaches the list in the sense <see cref="ListAgents"/> means, and still reads nothing.
    /// </summary>
    public async Task LetKeyIntoListAsync(WalledKey key, WalledPerson person)
    {
        await EnsureStartedAsync();
        var keyId = (await KeyRowAsync(key)).Id;

        await deadline.BoundAsync($"letting {key.Name} into the list", async () =>
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
            await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [Seed.List.Project]);

            db.ListAgents.Add(new EfHatchListAgent
            {
                ProjectId = Seed.List.Project, PersonId = person.Id, ApiKeyId = keyId, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>The text <see cref="GiveListTodoToKeyAsync"/> writes into the todo's title, so a body that holds it says it is that todo's.</summary>
    public const string HeldMarker = "held-marker";

    /// <summary>
    /// Gives the list's todo number <paramref name="number"/> to <paramref name="key"/> and marks its title with <see cref="HeldMarker"/>. Its
    /// description links the list's file, so the one attachment is the todo's to read. The key must already be let in for the todo to be its own.
    /// </summary>
    public async Task GiveListTodoToKeyAsync(WalledKey key, int number)
    {
        await EnsureStartedAsync();
        var keyId = (await KeyRowAsync(key)).Id;

        await deadline.BoundAsync($"giving the list's todo {number} to {key.Name}", async () =>
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
            await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [Seed.List.Project]);

            var todo = await db.Issues.SingleAsync(i => i.ProjectId == Seed.List.Project && i.Number == number);
            todo.Title = $"{todo.Title} {HeldMarker}";
            todo.Description = $"{HeldMarker} description ![f](/api/images/{Seed.List.Attachment})";
            todo.AssigneePersonId = null;
            todo.AssigneeApiKeyId = keyId;
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Takes the list's todo number <paramref name="number"/> back from whoever holds it, as an assign to nobody does.</summary>
    public async Task TakeListTodoBackAsync(int number)
    {
        await EnsureStartedAsync();

        await deadline.BoundAsync($"taking the list's todo {number} back", async () =>
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
            await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [Seed.List.Project]);

            var todo = await db.Issues.SingleAsync(i => i.ProjectId == Seed.List.Project && i.Number == number);
            todo.AssigneePersonId = null;
            todo.AssigneeApiKeyId = null;
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Takes <paramref name="person"/> off the list, or takes away the agent row they let a key in with.</summary>
    public async Task RemoveFromListAsync(WalledPerson person, bool agentOnly)
    {
        await EnsureStartedAsync();

        await deadline.BoundAsync($"removing {person.Name} from the list", async () =>
        {
            var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(hatch).Options;
            await using var db = ScopeSeed.Request(options, VisibleProjects.Everything, [Seed.List.Project]);

            if (agentOnly)
                db.ListAgents.RemoveRange(await db.ListAgents.Where(a => a.ProjectId == Seed.List.Project && a.PersonId == person.Id).ToListAsync());
            else
                db.ProjectMembers.RemoveRange(await db.ProjectMembers.Where(m => m.ProjectId == Seed.List.Project && m.PersonId == person.Id).ToListAsync());
            await db.SaveChangesAsync();
        });
    }

    /// <summary>A key minted for <paramref name="owner"/> and then let into the list as their agent: still a key, and answered as any other.</summary>
    public async Task<WalledKey> MintKeyLetIntoListAsync(string name, WalledPerson owner)
    {
        var key = await MintKeyAsync(name, owner);
        await LetKeyIntoListAsync(key, owner);
        return key;
    }

    /// <summary>A minted key's row as the database holds it now, read without tracking.</summary>
    public async Task<EfApiKey> KeyRowAsync(WalledKey key)
    {
        await EnsureStartedAsync();

        return await deadline.BoundAsync($"reading key {key.Name}", async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var hash = AuthTokens.Hash(key.Secret);
            return await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Hash == hash);
        });
    }

    /// <summary>A client that sends the key as a bearer secret, as a runner does.</summary>
    public async Task<HttpClient> AsKeyAsync(WalledKey key) => await AsBearerAsync(key.Secret);

    /// <summary>A client that sends an arbitrary bearer secret - a key no row answers to, for instance.</summary>
    public async Task<HttpClient> AsBearerAsync(string secret)
    {
        var client = await NewClientAsync();
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {secret}");
        return client;
    }

    /// <summary>Revokes a minted key, the way the API Keys page does, so a client still holding its secret is refused.</summary>
    public async Task RevokeAsync(WalledKey key)
    {
        await EnsureStartedAsync();

        await deadline.BoundAsync($"revoking key {key.Name}", async () =>
        {
            using var scope = factory.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var hash = AuthTokens.Hash(key.Secret);
            var row = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Hash == hash);
            Assert.True(await auth.RevokeApiKeyAsync(row.Id, CancellationToken.None));
        });
    }

    /// <summary>
    /// Builds and starts the host. Reading <c>Services</c> or creating a client
    /// blocks rather than awaiting, so Task.Run is what gives the deadline
    /// something to race - and nothing may touch <c>factory.Services</c> first.
    /// </summary>
    private async Task EnsureStartedAsync()
    {
        await deadline.BoundAsync("starting the host", () => Task.Run(() => factory.Server));
        started = true;
    }

    private async Task<HttpClient> NewClientAsync()
    {
        await EnsureStartedAsync();

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        clients.Add(client);
        return client;
    }

    /// <summary>How long the first firings may be waited out. <see cref="FirstFirings"/> lets go of its own accord at ten seconds; this is what is left for a store call that will not return.</summary>
    internal const int SettleSeconds = 15;

    /// <summary>How long the host may take to stop: Quartz's shutdown, the chat listener's five seconds, and the host's own thirty.</summary>
    internal const int StopSeconds = 45;

    /// <summary>How long the drop may take. A minute: each drop waits on a checkpoint and queues behind every other test's drops on one lock, and thirty seconds was not enough on a slow disk.</summary>
    internal const int DropSeconds = 60;

    /// <summary>The longest a teardown can take, for a case's own timeout to sit beyond.</summary>
    public const int TeardownSeconds = SettleSeconds + StopSeconds + DropSeconds;

    /// <summary>
    /// Three phases, each on a budget of its own (<see cref="SettleSeconds"/>,
    /// <see cref="StopSeconds"/>, <see cref="DropSeconds"/>) and none cut short
    /// by another: the case's own budget is likely spent by now, and one
    /// shared by the three let a stalled first phase leave the drop nothing,
    /// so the failure named the drop, and the pair of scratch databases stayed
    /// on the server. A host that started is not stopped until its jobs' first
    /// firings are over (<see cref="FirstFirings"/>): a case short enough to
    /// catch one left Quartz's shutdown stalled for the whole budget. The drop
    /// always runs, whatever the first two did - <c>DROP DATABASE ... WITH
    /// (FORCE)</c> ends a stalled host's connections - and the failure thrown
    /// is the first phase's, with the timings of all three and, for a stalled
    /// settle or stop, the host's, the scheduler's and both databases' state
    /// at the stall (<see cref="TeardownDiagnosis"/>).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients) client.Dispose();

        IScheduler? scheduler = null;
        IHostApplicationLifetime? lifetime = null;
        Task<string> Diagnosis() => TeardownDiagnosis.DescribeAsync(scheduler, lifetime, hatch, quartz);

        var phases = new List<TeardownPhase>();
        if (started)
            phases.Add(new TeardownPhase("letting the jobs' first firings finish", TimeSpan.FromSeconds(SettleSeconds), () =>
            {
                // Both taken while the host is up: a diagnosis asked once the stop has begun resolves nothing.
                scheduler = factory.Services.GetRequiredService<IScheduler>();
                lifetime = factory.Services.GetRequiredService<IHostApplicationLifetime>();
                return FirstFirings.SettleAsync(factory.Services);
            }, Diagnosis));
        phases.Add(new TeardownPhase("stopping the host", TimeSpan.FromSeconds(StopSeconds), () => factory.DisposeAsync().AsTask(), Diagnosis));
        phases.Add(new TeardownPhase("dropping the scratch databases", TimeSpan.FromSeconds(DropSeconds), () => MinimalDatabases.DropAsync(hatch, quartz)));

        await Teardown.RunAsync(phases, () => string.Join(Environment.NewLine, logs.Messages));
    }
}
