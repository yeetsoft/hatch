using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.TodoChangeKinds;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Auth;
using Hatch.Api.Tests.Chat;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The instant the todo tests run at. <see cref="TodoWorld"/> and <see cref="TodoSession"/> below are shared by
/// <see cref="TodosControllerTests"/> and <see cref="TodoChangesControllerTests"/>: moved out of the first unchanged, so the
/// queue of changes is tested on the same ground as the single routes.
/// </summary>
internal static class TodoTestClock
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
}

/// <summary>A house with one board, one list its owner Mary made, four columns, and the people around them.</summary>
internal sealed class TodoWorld
{
    private TodoWorld(string? connectionString)
    {
        var builder = new DbContextOptionsBuilder<HatchContext>();
        Options = (connectionString is null ? builder.UseInMemoryDatabase(Guid.NewGuid().ToString()) : builder.UseNpgsql(connectionString)).Options;
    }

    public DbContextOptions<HatchContext> Options { get; }

    public Actor Mary { get; } = new(ActorKind.Person, Guid.NewGuid(), "Mary");
    public Actor Joe { get; } = new(ActorKind.Person, Guid.NewGuid(), "Joe");
    public Actor Admin { get; } = new(ActorKind.Person, Guid.NewGuid(), "Admin");
    public Actor AKey { get; } = new(ActorKind.Key, Guid.NewGuid(), "a-key");

    /// <summary>The keys that exist, as the auth service lists them: a test adds the keys it lets in, owned or not, revoked or not.</summary>
    public StubAuthService Keys { get; } = new();

    public EfHatchStatus Parked { get; private set; } = null!;
    public EfHatchStatus Inbox { get; private set; } = null!;
    public EfHatchStatus Doing { get; private set; } = null!;
    public EfHatchStatus Done { get; private set; } = null!;
    public EfHatchProject Board { get; private set; } = null!;
    public string BoardIssueKey => "AER-1";

    /// <summary>People who have since been deleted: no later session's directory knows them.</summary>
    public HashSet<Guid> Deleted { get; } = [];

    /// <summary>The world, in memory, or in the Postgres the connection string names, where a test needs transactions and a unique index.</summary>
    public static async Task<TodoWorld> NewAsync(string? connectionString = null)
    {
        var w = new TodoWorld(connectionString);
        await using var db = new HatchContext(w.Options);

        w.Parked = new EfHatchStatus { Name = "Parked", SortOrder = 5, IsDeferred = true };
        w.Inbox = new EfHatchStatus { Name = "Inbox", SortOrder = 10 };
        w.Doing = new EfHatchStatus { Name = "Doing", SortOrder = 20 };
        w.Done = new EfHatchStatus { Name = "Done", SortOrder = 30, IsTerminal = true };
        db.Statuses.AddRange(w.Parked, w.Inbox, w.Doing, w.Done);

        w.Board = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = TodoTestClock.Now, NextIssueNumber = 2 };
        db.Projects.Add(w.Board);
        await db.SaveChangesAsync();

        db.Issues.Add(new EfHatchIssue
        {
            ProjectId = w.Board.Id, Number = 1, Type = "story", Title = "a board story", StatusId = w.Inbox.Id, Rank = 1000,
            CreatedBy = "test", CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now,
        });
        await db.SaveChangesAsync();

        await w.AddListAsync("TODO", w.Mary);
        return w;
    }

    public async Task AddListAsync(string key, Actor owner)
    {
        await using var db = new HatchContext(Options);
        var list = new EfHatchProject { Key = key, Name = key, Kind = ProjectKinds.List, CreatedAt = TodoTestClock.Now };
        db.Projects.Add(list);
        db.ProjectMembers.Add(new EfHatchProjectMember { Project = list, PersonId = owner.Id, Role = ProjectMemberRole.Owner, CreatedAt = TodoTestClock.Now });
        await db.SaveChangesAsync();
    }

    public async Task AddMemberAsync(Actor person)
    {
        await using var db = new HatchContext(Options);
        db.ProjectMembers.Add(new EfHatchProjectMember
        {
            ProjectId = (await ProjectAsync("TODO")).Id, PersonId = person.Id, Role = ProjectMemberRole.Member, CreatedAt = TodoTestClock.Now,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A request as <paramref name="me"/>, before the filter has let it through to any list.</summary>
    public TodoSession Open(Actor me) => Build(me, key: false);

    /// <summary>The same, after <see cref="ScopeResolutionFilter"/> has let the request through to the caller's own lists.</summary>
    public async Task<TodoSession> OpenAsync(Actor me)
    {
        var session = Open(me);
        await session.LetThroughAsync();
        return session;
    }

    /// <summary>A key whose owner is a member of the list: still a key, and no member.</summary>
    public async Task<TodoSession> OpenKeyAsync()
    {
        var session = Build(AKey, key: true);
        await session.LetThroughAsync();
        return session;
    }

    /// <summary>
    /// A request as <paramref name="key"/>, after <see cref="ScopeResolutionFilter"/> has read what it holds: the todos assigned to it in the
    /// lists it still reaches, on a route marked <see cref="TakesHeldTodosAttribute"/>. A key reads no list, so its lists stay empty.
    /// </summary>
    public async Task<TodoSession> OpenHeldKeyAsync(EfApiKey key)
    {
        var session = Build(new Actor(ActorKind.Key, key.Id, key.Name, key.OwnerPersonId), key: true);
        await session.LetThroughAsync();
        await session.TakeHeldAsync();
        return session;
    }

    /// <summary>A key that has not been let through to any list: it moves a ticket, and cannot see the list a todo is in.</summary>
    public TodoSession OpenKeyBlind() => Build(AKey, key: true);

    private TodoSession Build(Actor me, bool key)
    {
        var actors = new StubActorDirectory { Me = me, Principal = key ? Mary : me };
        foreach (var person in new[] { Mary, Joe, Admin }.Where(p => !Deleted.Contains(p.Id))) actors.Live.Add(person);
        actors.Live.Add(AKey);

        // The keys the auth service lists, as the directory would hand them out: live ones only, with their owner.
        actors.Dynamic = () => Keys.Keys.Where(k => k.IsLive(TodoTestClock.Now)).Select(k => new Actor(ActorKind.Key, k.Id, k.Name, k.OwnerPersonId));

        var caller = key
            ? new StubCallerIdentity { ApiKey = new EfApiKey { Name = me.Name, Hash = [1], Prefix = "hatch_ak_x", CreatedAt = TodoTestClock.Now } }
            : new StubCallerIdentity { Person = new EfPerson { Id = me.Id, Name = me.Name, CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now } };

        var time = new FakeTimeProvider(TodoTestClock.Now);
        var scope = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext())) { Current = VisibleProjects.Everything };
        var db = new HatchContext(Options, scope);
        var access = new ProjectAccess(db, actors);
        var claims = TestClaims.With();
        var ranks = new RankService(db);
        var outbox = new ChatOutbox(db, time);
        var links = new ChatLinks(Options2());

        var controllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        // What a kind builds the single routes' controllers from: the same objects the controllers below are given.
        var services = new ServiceCollection();
        services.AddSingleton(db).AddSingleton<TimeProvider>(time).AddSingleton<ICallerIdentity>(caller).AddSingleton<IActorDirectory>(actors);
        services.AddSingleton<IProjectAccess>(access).AddSingleton(ranks).AddSingleton(claims).AddSingleton(outbox).AddSingleton(links);
        services.AddSingleton<IAuthService>(Keys).AddSingleton(new ListAgents(db, Keys, time));
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        // What MeClockController is built from where a clock change makes its write.
        services.AddSingleton<global::Hatch.Api.Services.Settings.ISiteSettingsService>(new StubSiteSettings())
            .AddSingleton<ICallerScope>(new MeScopeTests.FixedScope(VisibleProjects.Everything));
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = false }));
        var provider = services.BuildServiceProvider();

        TodoChangesController QueueOf(IEnumerable<ITodoChangeKind> extra) => new(new TodoChangeQueue(
            [
                new MakeTodoChange(), new EditTodoChange(), new StateTodoChange(), new PlaceTodoChange(), new CommentTodoChange(), new AssignTodoChange(),
                new HandoffTodoChange(), new TodayTodoChange(), new FileTodoChange(), new PickTodoChange(), new TimeTodoChange(), new ClockTodoChange(), new WaitTodoChange(), new UnwaitTodoChange(), new SentTodoChange(), .. extra,
            ],
            db, provider, actors, time, NullLogger<TodoChangeQueue>.Instance)) { ControllerContext = controllerContext };
        return new TodoSession(db, scope, actors, time)
        {
            Lists = new ListsController(db, time, caller, actors, access, ranks, claims, new ListAgents(db, Keys, time), Keys, NullLogger<ListsController>.Instance) { ControllerContext = controllerContext },
            Issues = new IssuesController(db, ranks, actors, claims, caller, time, access) { ControllerContext = controllerContext },
            Thread = new IssueThreadController(db, caller, time, outbox, links, actors),
            TimeKept = new IssueTimeController(db, actors),
            Assignee = new AssigneeController(db, actors, claims, caller, time),
            Todos = new TodosController(db, ranks, actors, claims, new ListAgents(db, Keys, time), caller, time),
            Waits = new TodoWaitsController(db, actors, claims, caller, time),
            Dependencies = new IssueDependenciesController(db, actors, claims, caller, time),
            Attachments = new AttachmentsController(db, time, caller),
            Images = new ImagesController(db),
            Changes = QueueOf([]),
            ChangesPlus = extra => QueueOf([extra]),
        };

        static IOptions<HatchOptions> Options2() => Microsoft.Extensions.Options.Options.Create(new HatchOptions());
    }

    /// <summary>Every member's today line, as (person, the todo it sits under).</summary>
    public async Task<List<(Guid Person, long After)>> TodayLinesAsync()
    {
        await using var db = new HatchContext(Options);
        return (await db.ListTodayLines.IgnoreQueryFilters().AsNoTracking().OrderBy(l => l.Id).ToListAsync())
            .Select(l => (l.PersonId, l.AfterTodoId)).ToList();
    }

    public async Task<EfHatchProject> ProjectAsync(string key)
    {
        await using var db = new HatchContext(Options);
        return await db.Projects.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.Key == key);
    }

    public async Task<EfHatchIssue> RowAsync(string key)
    {
        IssueKey.TryParse(key, out var projectKey, out var number);
        await using var db = new HatchContext(Options);
        return await db.Issues.IgnoreQueryFilters().AsNoTracking().WithKey(projectKey, number).SingleAsync();
    }

    public async Task<int> CountIssuesAsync(string projectKey)
    {
        await using var db = new HatchContext(Options);
        return await db.Issues.IgnoreQueryFilters().CountAsync(i => i.Project!.Key == projectKey);
    }

    public async Task<List<EfHatchComment>> CommentsAsync(string key)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        return await db.Comments.IgnoreQueryFilters().Where(c => c.IssueId == row.Id).ToListAsync();
    }

    public async Task<List<EfHatchIssueEvent>> EventsAsync(string key)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        return await db.IssueEvents.IgnoreQueryFilters().Where(e => e.IssueId == row.Id).OrderBy(e => e.Id).ToListAsync();
    }

    /// <summary>Every record of a change that was written, oldest first.</summary>
    /// <summary>Every stretch of time kept, whoever it is for, oldest first.</summary>
    public async Task<List<EfHatchTodoTime>> TimesAsync()
    {
        await using var db = new HatchContext(Options);
        return await db.TodoTimes.IgnoreQueryFilters().AsNoTracking().OrderBy(t => t.Id).ToListAsync();
    }

    /// <summary>Keeps a stretch as the queue would have, at any start: the queue itself takes none ahead of the clock.</summary>
    public async Task KeepTimeAsync(string todoKey, Actor person, DateTimeOffset start, long ran, long counted)
    {
        var row = await RowAsync(todoKey);
        await using var db = new HatchContext(Options);
        db.TodoTimes.Add(new EfHatchTodoTime
        {
            IssueId = row.Id, PersonId = person.Id, StartedAt = start, RanSeconds = ran, CountedSeconds = counted,
            ChangeId = Guid.NewGuid(), ReceivedAt = TodoTestClock.Now,
        });
        await db.SaveChangesAsync();
    }

    public async Task<List<EfHatchTodoChange>> RecordsAsync()
    {
        await using var db = new HatchContext(Options);
        return await db.TodoChanges.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
    }

    public async Task<int> ChatMessagesAsync()
    {
        await using var db = new HatchContext(Options);
        return await db.ChatMessages.IgnoreQueryFilters().CountAsync();
    }

    public async Task RerankAsync(string key, long rank)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        (await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == row.Id)).Rank = rank;
        await db.SaveChangesAsync();
    }

    /// <summary>Board issues in the Inbox column, each as (number, rank).</summary>
    public async Task AddBoardIssuesAsync(params (int Number, long Rank)[] issues)
    {
        await using var db = new HatchContext(Options);
        foreach (var (number, rank) in issues)
            db.Issues.Add(new EfHatchIssue
            {
                ProjectId = Board.Id, Number = number, Type = "story", Title = $"board story {number}", StatusId = Inbox.Id, Rank = rank,
                CreatedBy = "test", CreatedAt = TodoTestClock.Now, UpdatedAt = TodoTestClock.Now,
            });
        await db.SaveChangesAsync();
    }

    /// <summary>The board's own issues in the Inbox column, in the order the column draws them.</summary>
    public async Task<List<string>> BoardOrderAsync()
    {
        await using var db = new HatchContext(Options);
        return await db.Issues.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.StatusId == Inbox.Id && i.Type != EfHatchIssue.Todo)
            .OrderBy(i => i.Rank).ThenBy(i => i.Id)
            .Select(i => i.Project!.Key + "-" + i.Number).ToListAsync();
    }

    /// <summary>Takes todos out of the inbox without going through the rank, for a test about something else.</summary>
    public async Task PlaceAllAsync(params string[] keys)
    {
        foreach (var key in keys) await EditRowAsync(key, i => i.InboxAt = null);
    }

    public async Task TouchAsync(string key, DateTimeOffset at)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        (await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == row.Id)).UpdatedAt = at;
        await db.SaveChangesAsync();
    }

    public async Task CloseAsync(string key)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        var issue = await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == row.Id);
        issue.StatusId = Done.Id;
        issue.ClosedAt = TodoTestClock.Now;
        await db.SaveChangesAsync();
    }

    /// <summary>Changes a column's flags or name, as an operator does on the Statuses page.</summary>
    public async Task EditStatusAsync(int id, Action<EfHatchStatus> edit)
    {
        await using var db = new HatchContext(Options);
        edit(await db.Statuses.SingleAsync(s => s.Id == id));
        await db.SaveChangesAsync();
    }

    /// <summary>Adds a column at <paramref name="sortOrder"/>, as an operator does on the Statuses page.</summary>
    public async Task<EfHatchStatus> AddStatusAsync(string name, int sortOrder, bool deferred = false)
    {
        await using var db = new HatchContext(Options);
        var status = new EfHatchStatus { Name = name, SortOrder = sortOrder, IsDeferred = deferred };
        db.Statuses.Add(status);
        await db.SaveChangesAsync();
        return status;
    }

    public async Task RemoveStatusAsync(int id)
    {
        await using var db = new HatchContext(Options);
        db.Statuses.Remove(await db.Statuses.SingleAsync(s => s.Id == id));
        await db.SaveChangesAsync();
    }

    public async Task EditRowAsync(string key, Action<EfHatchIssue> edit)
    {
        var row = await RowAsync(key);
        await using var db = new HatchContext(Options);
        edit(await db.Issues.IgnoreQueryFilters().SingleAsync(i => i.Id == row.Id));
        await db.SaveChangesAsync();
    }

    public async Task LimitStoriesAsync(int limit)
    {
        await using var db = new HatchContext(Options);
        db.WipLimits.Add(new EfHatchWipLimit { Types = EfHatchWipLimit.StoriesAndBugs, Limit = limit });
        await db.SaveChangesAsync();
    }

    /// <summary>An image the list holds, as an upload onto one of its todos leaves it.</summary>
    public async Task<Guid> AttachAsync(string listKey)
    {
        await using var db = new HatchContext(Options);
        var attachment = new EfHatchAttachment
        {
            Id = Guid.NewGuid(), Bytes = [1], ContentType = "image/png", FileName = "f.png", Size = 1,
            CreatedAt = TodoTestClock.Now, ProjectId = (await ProjectAsync(listKey)).Id,
        };
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync();
        return attachment.Id;
    }

    /// <summary>A Slack room that takes every kind of message, so a message that was queued would have somewhere to go.</summary>
    public async Task AddRoomAsync()
    {
        await using var db = new HatchContext(Options);
        var seed = new ChatOutboxSeed(db, TodoTestClock.Now);
        var workspace = await seed.WorkspaceAsync("TACME", (await ProjectAsync("AER")).Id);
        await seed.RoomAsync(workspace, "C1", questions: true);
    }
}

internal sealed record TodoSession(HatchContext Db, RequestScope Scope, StubActorDirectory Actors, FakeTimeProvider Time)
{
    public required ListsController Lists { get; init; }
    public required IssuesController Issues { get; init; }
    public required IssueThreadController Thread { get; init; }

    /// <summary>The read of the time kept against a todo.</summary>
    public required IssueTimeController TimeKept { get; init; }
    public required AssigneeController Assignee { get; init; }
    public required TodosController Todos { get; init; }
    public required TodoWaitsController Waits { get; init; }
    public required IssueDependenciesController Dependencies { get; init; }
    public required AttachmentsController Attachments { get; init; }
    public required ImagesController Images { get; init; }

    /// <summary>The route that takes a queue of changes, with the kinds the module registers.</summary>
    public required TodoChangesController Changes { get; init; }

    /// <summary>The same route with one more kind registered, for a test of what the queue does with a kind that misbehaves.</summary>
    public required Func<ITodoChangeKind, TodoChangesController> ChangesPlus { get; init; }

    public async Task LetThroughAsync() => Scope.AllowedLists = await new ListMemberships(Db, Actors).IdsAsync(default);

    /// <summary>What the filter fills for a key on a route that takes held todos; nothing for anybody else.</summary>
    public async Task TakeHeldAsync()
    {
        if (await Actors.MeAsync(default) is not { Kind: ActorKind.Key } key) return;

        var held = await ListAgents.HeldByAsync(Db, Actors, key.Id, default);
        Scope.HeldTodos = held.Todos;
        Scope.HeldLists = held.Lists;
        Scope.HeldFiles = held.Files;
    }
}
