using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What the Hatch Query Language search tests share: the board they read, a
/// harness over it, and the stubs and answer readers its cases use. The cases
/// are in <see cref="SearchHqlTests"/> and the classes beside it, split from
/// one class so they run side by side (HA-3595).
/// </summary>
public abstract class SearchHqlTestBase
{
    internal static readonly DateTimeOffset Now = new(2026, 9, 7, 3, 0, 0, TimeSpan.Zero);

    internal static readonly DateTimeOffset Day = new(2026, 9, 12, 0, 0, 0, TimeSpan.Zero);

    internal static readonly string[] Everything = ["AER-1", "AER-2", "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3"];

    // ---- Harness ----

    internal sealed class Harness
    {
        public required SearchController Search { get; init; }

        public required IssuesController Issues { get; init; }

        public required HatchContext Db { get; init; }

        public required DbContextOptions<HatchContext> Options { get; init; }

        /// <summary>Who the directory knows - Ada and Bram, people, and Cron, a key - and who is calling.</summary>
        public required CountingActorDirectory Actors { get; init; }

        public Actor Ada => Actors.Live.Single(a => a.Name == "Ada");

        public Actor Bram => Actors.Live.Single(a => a.Name == "Bram");

        public Actor Cron => Actors.Live.Single(a => a.Name == "Cron");

        public required int AerId { get; init; }

        public required int OpsId { get; init; }

        public required int ToDoId { get; init; }

        /// <summary>The same board, read as a caller who can see only <paramref name="projectId"/>.</summary>
        public Harness ScopedTo(int projectId)
        {
            var db = ScopeSeed.Request(Options, ScopeSeed.Only(projectId));
            var actors = new CountingActorDirectory();
            return new Harness
            {
                Search = new SearchController(db, actors, TestClaims.With(), new FakeTimeProvider(Now)),
                Issues = Issues,
                Actors = actors,
                Db = db,
                Options = Options,
                AerId = AerId,
                OpsId = OpsId,
                ToDoId = ToDoId,
            };
        }

        /// <summary>The same board, read by somebody let through to these lists - the only way a todo is found.</summary>
        public Harness HoldingLists(params string[] lists)
        {
            var ids = Db.Projects.IgnoreQueryFilters().Where(p => lists.Contains(p.Key)).Select(p => p.Id).ToList();
            var db = ScopeSeed.Request(Options, VisibleProjects.Everything, ids);
            return new Harness
            {
                Search = new SearchController(db, Actors, TestClaims.With(), new FakeTimeProvider(Now)),
                Issues = Issues,
                Actors = Actors,
                Db = db,
                Options = Options,
                AerId = AerId,
                OpsId = OpsId,
                ToDoId = ToDoId,
            };
        }

        public Task<SearchDto> SearchAsync(
            string? q, string? mode = "hql", List<int>? projectId = null, string? type = null, int? statusId = null,
            string? createdFrom = null, string? createdTo = null, string? closedFrom = null, string? closedTo = null,
            int limit = 50, int offset = 0) =>
            SearchCoreAsync(q, mode, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, limit, offset);

        private async Task<SearchDto> SearchCoreAsync(
            string? q, string? mode, List<int>? projectId, string? type, int? statusId,
            string? createdFrom, string? createdTo, string? closedFrom, string? closedTo, int limit, int offset) =>
            Value(await Search.GetSearch(q, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, limit, offset, default, mode));

        /// <summary>The keys a query lists, in the order the route gives them.</summary>
        public async Task<string[]> KeysAsync(
            string? q, string? mode = "hql", List<int>? projectId = null, string? type = null, int? statusId = null,
            string? createdFrom = null, string? createdTo = null, string? closedFrom = null, string? closedTo = null) =>
            (await SearchAsync(q, mode, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo))
                .Hits.Select(x => x.Card.Key).ToArray();

        /// <summary>The sentence of a 400.</summary>
        public async Task<string> RefusalAsync(string? q, string? mode = "hql")
        {
            var result = await Search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, mode);
            return Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString() ?? "";
        }

        /// <summary>Null where the query is refused, else the keys.</summary>
        public async Task<string[]?> TryAsync(string q)
        {
            var result = await Search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql");
            return result.Value?.Hits.Select(x => x.Card.Key).ToArray();
        }

        public async Task<IssueDto> FileAsync(int projectId, string type, string title, string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(projectId, type, title, null, parentKey, null, null), default));

        public async Task<int> AddColumnAsync(string name, int sortOrder)
        {
            var status = new EfHatchStatus { Name = name, SortOrder = sortOrder };
            Db.Add(status);
            await Db.SaveChangesAsync();
            return status.Id;
        }

        public async Task PutInAsync(string key, int statusId)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.StatusId = statusId;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Gives an issue to somebody - or to nobody the directory knows, which is how a deleted one is written.</summary>
        public async Task GiveAsync(string key, Actor to, Actor? alsoKey = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.AssigneePersonId = to.Kind == ActorKind.Person ? to.Id : null;
            row.AssigneeApiKeyId = to.Kind == ActorKind.Key ? to.Id : alsoKey?.Id;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Sets the name an issue was filed under.</summary>
        public async Task FiledAsync(string key, string by)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.CreatedBy = by;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>
        /// A todo in a list of its own (<paramref name="list"/>), held by <paramref name="holder"/>. A key holder
        /// reaches the list where <paramref name="reaches"/>: its owner is a member and has let it in.
        /// </summary>
        public async Task<string> TodoAsync(string list, Actor holder, bool reaches)
        {
            var project = new EfHatchProject { Key = list, Name = list, Kind = ProjectKinds.List, CreatedAt = Now, NextIssueNumber = 2 };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();

            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = EfHatchIssue.Todo, Title = "a todo", StatusId = ToDoId, Rank = 1000,
                CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
                AssigneePersonId = holder.Kind == ActorKind.Person ? holder.Id : null,
                AssigneeApiKeyId = holder.Kind == ActorKind.Key ? holder.Id : null,
            });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();

            if (reaches) await ReachAsync(list, holder);
            return $"{list}-1";
        }

        /// <summary>Lets a key into a list: its owner joins the list and lets the key in.</summary>
        public async Task ReachAsync(string list, Actor key)
        {
            var project = await Db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Key == list);
            var owner = key.OwnerId ?? Ada.Id;
            if (!await Db.ProjectMembers.IgnoreQueryFilters().AnyAsync(m => m.ProjectId == project.Id && m.PersonId == owner))
                Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = owner, Role = "owner", CreatedAt = Now });
            Db.ListAgents.Add(new EfHatchListAgent { ProjectId = project.Id, PersonId = owner, ApiKeyId = key.Id, CreatedAt = Now });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>
        /// AER-1 emergency, AER-4 expedited, AER-3 paused, OPS-1 low; the rest inherit. So AER-2 runs at
        /// emergency (from AER-1), OPS-2 at low (from OPS-1), and AER-5, AER-6 and OPS-3 at normal.
        /// </summary>
        public async Task SetPrioritiesAsync()
        {
            await SetPriorityAsync("AER-1", PriorityLevels.Emergency);
            await SetPriorityAsync("AER-4", PriorityLevels.Expedited);
            await SetPriorityAsync("AER-3", PriorityLevels.Paused);
            await SetPriorityAsync("OPS-1", PriorityLevels.Low);
        }

        public async Task SetPriorityAsync(string key, int? level)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.Priority = level;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Sets what an issue was made and closed at; the other dates change only when one is given.</summary>
        public async Task StampAsync(
            string key, DateTimeOffset createdAt, DateTimeOffset? closedAt = null, int? statusId = null,
            DateTimeOffset? updatedAt = null, DateTimeOffset? readyAt = null, DateTimeOffset? dueAt = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.CreatedAt = createdAt;
            row.ClosedAt = closedAt;
            if (statusId is { } status) row.StatusId = status;
            if (updatedAt is { } updated) row.UpdatedAt = updated;
            if (readyAt is { } ready) row.ReadyAt = ready;
            if (dueAt is { } due) row.DueAt = due;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task SetDatesAsync(string key, DateTimeOffset? readyAt = null, DateTimeOffset? dueAt = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.ReadyAt = readyAt;
            row.DueAt = dueAt;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }
    }

    internal static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var aer = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var ops = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "In Progress", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true };
        db.AddRange(aer, ops, inbox, todo, doing, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity
        {
            Key = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now },
        };
        var actors = new CountingActorDirectory();
        var ada = actors.AddPerson("Ada");
        actors.AddPerson("Bram");
        actors.AddKey("Cron", owner: ada.Id);

        var h = new Harness
        {
            Search = new SearchController(db, actors, TestClaims.With(), time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Actors = actors,
            Db = db,
            Options = options,
            AerId = aer.Id,
            OpsId = ops.Id,
            ToDoId = todo.Id,
        };

        await h.FileAsync(aer.Id, "epic", "the plan");
        await h.FileAsync(aer.Id, "story", "phase 0", "AER-1");
        await h.FileAsync(aer.Id, "task", "a checkbox", "AER-2");
        await h.FileAsync(aer.Id, "task", "another checkbox", "AER-2");
        await h.FileAsync(aer.Id, "bug", "it leaks");
        await h.FileAsync(aer.Id, "epic", "the other plan");
        await h.FileAsync(ops.Id, "story", "a chore");
        await h.FileAsync(ops.Id, "task", "a part of it", "OPS-1");
        await h.FileAsync(ops.Id, "bug", "it drips");

        // Issue n was made n days after the first, in the order above, and the
        // fourth was closed on October 12th - after the last was made, so it lists first.
        var order = new[] { "AER-1", "AER-2", "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };
        for (var n = 0; n < order.Length; n++)
        {
            var status = order[n] switch
            {
                "AER-2" or "AER-3" => todo.Id,
                "AER-4" => done.Id,
                "OPS-3" => doing.Id,
                _ => (int?)null,
            };
            await h.StampAsync(order[n], Day.AddDays(n), order[n] == "AER-4" ? Day.AddDays(30) : null, status);
        }

        return h;
    }

    /// <summary>The stub directory, counting how often it is asked who is live and who is calling.</summary>
    internal sealed class CountingActorDirectory : IActorDirectory
    {
        private readonly StubActorDirectory _inner = new();

        public int Reads { get; set; }

        public int MeReads { get; set; }

        public List<Actor> Live => _inner.Live;

        public Actor? Me { get => _inner.Me; set => _inner.Me = value; }

        public Actor AddPerson(string name) => _inner.AddPerson(name);

        public Actor AddKey(string name, Guid? owner = null)
        {
            var key = new Actor(ActorKind.Key, Guid.NewGuid(), name, owner);
            _inner.Live.Add(key);
            return key;
        }

        public Task<IReadOnlyList<Actor>> LiveAsync(CancellationToken ct)
        {
            Reads++;
            return _inner.LiveAsync(ct);
        }

        public Task<Actor?> ResolveAsync(string? kind, Guid? id, CancellationToken ct) => _inner.ResolveAsync(kind, id, ct);

        public Task<Actor?> MeAsync(CancellationToken ct)
        {
            MeReads++;
            return _inner.MeAsync(ct);
        }

        public Task<Actor?> PrincipalAsync(CancellationToken ct) => _inner.PrincipalAsync(ct);

        public Task<Guid?> LocalSetterAsync(CancellationToken ct) => Task.FromResult<Guid?>(null);
    }

    internal sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    internal static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    internal static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    internal static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
