using System.Linq.Expressions;
using Hatch.Api.Services.Auth;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.Hql;

/// <summary>What a value read as: the things it names, or one sentence saying there are none.</summary>
internal sealed record HqlRead(IReadOnlyList<object>? Things, string? Refusal)
{
    public static HqlRead Of(params object[] things) => new(things, null);

    public static HqlRead Of(IEnumerable<object> things) => new([.. things], null);

    public static HqlRead No(string sentence) => new(null, sentence);
}

/// <summary>
/// One actor a query names, with the lists a key of that name still reaches - what the todo rule needs
/// (<see cref="IssueProjection.AssigneesOfAsync"/>): empty for a person, and for a key that reaches nothing.
/// </summary>
internal sealed record HqlWho(Actor Actor, IReadOnlyList<int> ReachedLists);

/// <summary>
/// What reading a query's values may look at: the database as the reader sees it, the board's columns, and who
/// is live and who is calling - each read once, however many clauses ask. The route's clock is here too, for dates.
/// </summary>
internal sealed class HqlReading(HatchContext db, TimeProvider time, IActorDirectory actors, CancellationToken ct, Func<Task<PriorityTree>> priorities)
{
    private List<EfHatchStatus>? _statuses;
    private PriorityTree? _priorities;
    private IReadOnlyList<Actor>? _live;
    private Actor? _me;
    private bool _meRead;
    private Dictionary<Guid, List<int>>? _reached;

    public HatchContext Db { get; } = db;

    /// <summary>The route's own clock, so <c>today</c> and <c>-7d</c> read against the time the request is judged at.</summary>
    public TimeProvider Time { get; } = time;

    public CancellationToken Ct { get; } = ct;

    /// <summary>Everybody who is live, as the directory says: the one rule for who counts.</summary>
    public async Task<IReadOnlyList<Actor>> LiveAsync() => _live ??= await actors.LiveAsync(Ct);

    /// <summary>The caller as the directory answers it, which may be null.</summary>
    public async Task<Actor?> MeAsync()
    {
        if (!_meRead)
        {
            _me = await actors.MeAsync(Ct);
            _meRead = true;
        }

        return _me;
    }

    /// <summary>The lists each key still reaches, by the key's id: every list, read the first time a key is named.</summary>
    public async Task<IReadOnlyDictionary<Guid, List<int>>> ReachedAsync()
    {
        if (_reached is not null) return _reached;

        var lists = await Db.Projects.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.Kind == ProjectKinds.List)
            .Select(p => p.Id)
            .ToListAsync(Ct);

        _reached = (await ListAgents.ReachingAsync(Db, actors, lists, Ct))
            .GroupBy(r => r.KeyId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.ListId).Distinct().ToList());

        return _reached;
    }

    /// <summary>The words of each <c>~</c> clause that ranks the hits, as the query is read.</summary>
    public List<string> Words { get; } = [];

    /// <summary>The board's columns, left to right, read the first time they are asked for.</summary>
    public async Task<List<EfHatchStatus>> StatusesAsync() =>
        _statuses ??= await Db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(Ct);

    /// <summary>The tree the cards read their priority from, handed over by the route that draws them, and kept once it has answered.</summary>
    public async Task<PriorityTree> PrioritiesAsync() => _priorities ??= await priorities();
}

/// <summary>
/// One field of the language: what it is called, which operators it takes, how
/// its values are read, and the condition it puts on an issue.
/// </summary>
/// <remarks>
/// <see cref="InSet"/> is the condition for "the issue is one of these", and is
/// written to be true or false for every issue, never null: <c>!=</c> and
/// <c>not in</c> are its negation, and a negation of null would drop the issues
/// with nothing in the field. <see cref="Empty"/> is likewise true or false.
/// </remarks>
internal sealed class HqlField
{
    public required string[] Names { get; init; }

    public required HqlOp[] Operators { get; init; }

    /// <summary>Reads one typed value into what it names, or refuses it.</summary>
    public required Func<HqlReading, HqlValue, Task<HqlRead>> Read { get; init; }

    /// <summary>
    /// Reads one value as the bound of <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c> or
    /// <c>&gt;=</c> and returns the things at or beyond it; null where the field
    /// takes none of those four.
    /// </summary>
    public Func<HqlReading, HqlOp, HqlValue, Task<HqlRead>>? Order { get; init; }

    /// <summary>True of an issue that is one of the things read.</summary>
    public required Func<HqlReading, IReadOnlyList<object>, Expression<Func<EfHatchIssue, bool>>> InSet { get; init; }

    /// <summary>
    /// True of an issue whose field sits on one side of the things read, for
    /// <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c> and <c>&gt;=</c>; null where the field takes none
    /// of them. <see cref="Operators"/> guarantees it is only called with one of the four.
    /// Like <see cref="InSet"/> it is true or false for every issue, never null.
    /// </summary>
    public Func<HqlOp, IReadOnlyList<object>, Expression<Func<EfHatchIssue, bool>>>? Compare { get; init; }

    /// <summary>
    /// True of an issue with nothing in the field; null where the field takes no <c>is empty</c>. A factory that
    /// reads, since what counts as nothing can depend on who is live.
    /// </summary>
    public Func<HqlReading, Task<Expression<Func<EfHatchIssue, bool>>>>? Empty { get; init; }

    /// <summary>True where the one thing read is a <c>tsquery</c> string: a clause of it ranks the hits unless it is under a <c>not</c>.</summary>
    public bool Words { get; init; }
}

/// <summary>
/// The fields of HQL: the one list. A field added here is a field the language
/// has, and nothing on the way from the text to the rows needs to know.
/// </summary>
/// <remarks>
/// Only what is listed here reaches the database - there is no reading the
/// row's columns by name, so a column nobody listed cannot be asked about.
/// </remarks>
internal static class HqlFields
{
    private static readonly HqlOp[] Sets = [HqlOp.Eq, HqlOp.Ne, HqlOp.In, HqlOp.NotIn];

    private static readonly HqlOp[] Like = [HqlOp.Like, HqlOp.NotLike];

    private static readonly HqlOp[] SetsAndEmpty = [.. Sets, HqlOp.IsEmpty, HqlOp.IsNotEmpty];

    private static readonly HqlOp[] EmptyOnly = [HqlOp.IsEmpty, HqlOp.IsNotEmpty];

    private static readonly HqlOp[] Dates =
        [HqlOp.Eq, HqlOp.Ne, HqlOp.Lt, HqlOp.Le, HqlOp.Gt, HqlOp.Ge, HqlOp.IsEmpty, HqlOp.IsNotEmpty];

    private static readonly Regex Ago = new(@"^-(\d+)(h|d|w)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A day's first and last tick, or one instant held twice.</summary>
    private readonly record struct HqlDateBound(DateTimeOffset Start, DateTimeOffset End);

    private static readonly HqlOp[] SetsAndOrder =
        [HqlOp.Eq, HqlOp.Ne, HqlOp.Lt, HqlOp.Le, HqlOp.Gt, HqlOp.Ge, HqlOp.In, HqlOp.NotIn];

    /// <summary>The six levels an issue runs at, lowest to highest - they follow the constants.</summary>
    private static readonly int[] Levels = [.. Enumerable.Range(PriorityLevels.Paused, 6)];

    public static readonly IReadOnlyList<HqlField> All =
    [
        new()
        {
            Names = ["key"],
            Operators = Sets,
            Read = KeyAsync,
            InSet = (_, things) =>
            {
                var ids = Ids(things);
                return i => ids.Contains(i.Id);
            },
        },
        new()
        {
            Names = ["project"],
            Operators = Sets,
            Read = ProjectAsync,
            InSet = (_, things) =>
            {
                var ids = things.Cast<int>().ToList();
                return i => ids.Contains(i.ProjectId);
            },
        },
        new()
        {
            Names = ["type"],
            Operators = Sets,
            Read = TypeAsync,
            InSet = (_, things) =>
            {
                var types = things.Cast<string>().ToList();
                return i => types.Contains(i.Type);
            },
        },
        new()
        {
            // The issue's own: a bug-type ticket at none is not found by category = bug.
            Names = ["category"],
            Operators = Sets,
            Read = CategoryAsync,
            InSet = (_, things) =>
            {
                var categories = things.Cast<int>().ToList();
                return i => categories.Contains(i.Category);
            },
        },
        new()
        {
            Names = ["status", "column"],
            Operators = Sets,
            Read = StatusAsync,
            InSet = (_, things) =>
            {
                var ids = things.Cast<int>().ToList();
                return i => ids.Contains(i.StatusId);
            },
        },
        new()
        {
            Names = ["parent"],
            Operators = SetsAndEmpty,
            Read = KeyAsync,
            InSet = (_, things) =>
            {
                var ids = Ids(things);
                return i => i.ParentId != null && ids.Contains(i.ParentId.Value);
            },
            Empty = _ => Task.FromResult<Expression<Func<EfHatchIssue, bool>>>(i => i.ParentId == null),
        },
        new()
        {
            Names = ["under"],
            Operators = Sets,
            Read = UnderAsync,
            InSet = (_, things) =>
            {
                var ids = Ids(things);
                return i => ids.Contains(i.Id);
            },
        },
        new()
        {
            Names = ["assignee"],
            Operators = SetsAndEmpty,
            Read = AssigneeAsync,
            InSet = (_, things) => HeldBy(things),
            // Nobody on the card: never assigned, or assigned to someone the directory no longer knows.
            Empty = async r =>
            {
                var live = await r.LiveAsync();
                var whos = new List<object>(live.Count);
                foreach (var actor in live) whos.Add(await WhoAsync(r, actor));

                var held = HeldBy(whos);
                return Expression.Lambda<Func<EfHatchIssue, bool>>(Expression.Not(held.Body), held.Parameters);
            },
        },
        new()
        {
            Names = ["question"],
            Operators = EmptyOnly,
            // Nothing is read: only is empty and is not empty reach the field, and the check refuses the rest first.
            Read = (_, _) => Task.FromResult(HqlRead.No("question takes only is empty and is not empty")),
            InSet = (_, _) => throw new InvalidOperationException("question takes only is empty and is not empty"),
            // No question waiting on an answer: the board's Needs a person reads the same call, so there is one rule for waiting.
            Empty = async r =>
            {
                var waiting = (await Questions.WaitingAsync(r.Db, r.Ct)).Select(c => c.IssueId);
                return i => !waiting.Contains(i.Id);
            },
        },
        new()
        {
            Names = ["contribution"],
            Operators = EmptyOnly,
            // Nothing is read: only is empty and is not empty reach the field, and the check refuses the rest first.
            Read = (_, _) => Task.FromResult(HqlRead.No("contribution takes only is empty and is not empty")),
            InSet = (_, _) => throw new InvalidOperationException("contribution takes only is empty and is not empty"),
            // No record of coming from outside: the one table the card's contribution is read from.
            Empty = Plain(i => i.Contribution == null),
        },
        new()
        {
            Names = ["created"],
            Operators = Dates,
            Read = DateAsync,
            InSet = (_, things) =>
            {
                var b = Bound(things);
                return i => i.CreatedAt >= b.Start && i.CreatedAt <= b.End;
            },
            Compare = (op, things) =>
            {
                var b = Bound(things);
                return op switch
                {
                    HqlOp.Lt => i => i.CreatedAt < b.Start,
                    HqlOp.Le => i => i.CreatedAt <= b.End,
                    HqlOp.Gt => i => i.CreatedAt > b.End,
                    _ => i => i.CreatedAt >= b.Start,
                };
            },
            // No issue lacks a CreatedAt: is empty matches nothing, is not empty everything.
            Empty = Plain(_ => false),
        },
        new()
        {
            Names = ["updated"],
            Operators = Dates,
            Read = DateAsync,
            InSet = (_, things) =>
            {
                var b = Bound(things);
                return i => i.UpdatedAt >= b.Start && i.UpdatedAt <= b.End;
            },
            Compare = (op, things) =>
            {
                var b = Bound(things);
                return op switch
                {
                    HqlOp.Lt => i => i.UpdatedAt < b.Start,
                    HqlOp.Le => i => i.UpdatedAt <= b.End,
                    HqlOp.Gt => i => i.UpdatedAt > b.End,
                    _ => i => i.UpdatedAt >= b.Start,
                };
            },
            Empty = Plain(_ => false),
        },
        // The next three can be null. Each clause guards it, so it is a definite
        // false for an issue with no date and its negation is true, not an unmatched NULL.
        new()
        {
            Names = ["closed"],
            Operators = Dates,
            Read = DateAsync,
            InSet = (_, things) =>
            {
                var b = Bound(things);
                return i => i.ClosedAt != null && i.ClosedAt >= b.Start && i.ClosedAt <= b.End;
            },
            Compare = (op, things) =>
            {
                var b = Bound(things);
                return op switch
                {
                    HqlOp.Lt => i => i.ClosedAt != null && i.ClosedAt < b.Start,
                    HqlOp.Le => i => i.ClosedAt != null && i.ClosedAt <= b.End,
                    HqlOp.Gt => i => i.ClosedAt != null && i.ClosedAt > b.End,
                    _ => i => i.ClosedAt != null && i.ClosedAt >= b.Start,
                };
            },
            Empty = Plain(i => i.ClosedAt == null),
        },
        new()
        {
            Names = ["ready"],
            Operators = Dates,
            Read = DateAsync,
            InSet = (_, things) =>
            {
                var b = Bound(things);
                return i => i.ReadyAt != null && i.ReadyAt >= b.Start && i.ReadyAt <= b.End;
            },
            Compare = (op, things) =>
            {
                var b = Bound(things);
                return op switch
                {
                    HqlOp.Lt => i => i.ReadyAt != null && i.ReadyAt < b.Start,
                    HqlOp.Le => i => i.ReadyAt != null && i.ReadyAt <= b.End,
                    HqlOp.Gt => i => i.ReadyAt != null && i.ReadyAt > b.End,
                    _ => i => i.ReadyAt != null && i.ReadyAt >= b.Start,
                };
            },
            Empty = Plain(i => i.ReadyAt == null),
        },
        new()
        {
            Names = ["due"],
            Operators = Dates,
            Read = DateAsync,
            InSet = (_, things) =>
            {
                var b = Bound(things);
                return i => i.DueAt != null && i.DueAt >= b.Start && i.DueAt <= b.End;
            },
            Compare = (op, things) =>
            {
                var b = Bound(things);
                return op switch
                {
                    HqlOp.Lt => i => i.DueAt != null && i.DueAt < b.Start,
                    HqlOp.Le => i => i.DueAt != null && i.DueAt <= b.End,
                    HqlOp.Gt => i => i.DueAt != null && i.DueAt > b.End,
                    _ => i => i.DueAt != null && i.DueAt >= b.Start,
                };
            },
            Empty = Plain(i => i.DueAt == null),
        },
        new()
        {
            Names = ["text"],
            Operators = Like,
            Words = true,
            Read = WordsAsync,
            InSet = (r, things) =>
            {
                // The ids are held in a local the lambda captures, as plain search does:
                // a constant of the query is not the shape EF lifts into a parameter.
                var ts = (string)things[0];
                var ids = SearchMatches.Ids(r.Db, ts);
                return i => ids.Contains(i.Id);
            },
        },
        new()
        {
            Names = ["title"],
            Operators = Like,
            Words = true,
            Read = WordsAsync,
            InSet = (r, things) =>
            {
                // As the text clause does: a set of ids, so the match is one index read
                // inside an "or" too, not a join of the table to itself (HA-3880).
                var ts = (string)things[0];
                var ids = SearchMatches.TitleIds(r.Db, ts);
                return i => ids.Contains(i.Id);
            },
        },
        new()
        {
            Names = ["creator"],
            Operators = Sets,
            Read = CreatorAsync,
            InSet = (_, things) =>
            {
                var names = things.Cast<string>().ToList();
                return i => names.Contains(i.CreatedBy.ToLower());
            },
        },
        new()
        {
            Names = ["priority"],
            Operators = SetsAndOrder,
            Read = (r, value) => PriorityAsync(r, value, level => [level]),
            Order = (r, op, value) => PriorityAsync(r, value, level => Levels.Where(l => op switch
            {
                HqlOp.Lt => l < level,
                HqlOp.Le => l <= level,
                HqlOp.Gt => l > level,
                _ => l >= level,
            })),
            InSet = (_, things) =>
            {
                var ids = Ids(things);
                return i => ids.Contains(i.Id);
            },
        },
    ];

    /// <summary>The field called this, in any case, or null.</summary>
    public static HqlField? Find(string name) =>
        All.FirstOrDefault(f => f.Names.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Every name a field answers to, for the sentence that lists them.</summary>
    public static string Names => string.Join(", ", All.SelectMany(f => f.Names));

    /// <summary>An <c>is empty</c> condition that needs nothing read.</summary>
    private static Func<HqlReading, Task<Expression<Func<EfHatchIssue, bool>>>> Plain(Expression<Func<EfHatchIssue, bool>> empty) =>
        _ => Task.FromResult(empty);

    private static HqlDateBound Bound(IReadOnlyList<object> things) => (HqlDateBound)things[0];

    private static List<long> Ids(IReadOnlyList<object> things) => things.Cast<long>().ToList();

    // ---- Reading values ----

    /// <summary>The id of the issue a key names, or a refusal. The same sentence for a key that is malformed, unknown or beyond the reader.</summary>
    private static async Task<long?> IssueIdAsync(HqlReading r, string key)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        return await r.Db.Issues.WithKey(projectKey, number).Select(i => (long?)i.Id).FirstOrDefaultAsync(r.Ct);
    }

    private static async Task<HqlRead> KeyAsync(HqlReading r, HqlValue value) =>
        await IssueIdAsync(r, value.Text) is { } id ? HqlRead.Of(id) : HqlRead.No($"there is no {value.Text}");

    private static async Task<HqlRead> UnderAsync(HqlReading r, HqlValue value)
    {
        if (await IssueIdAsync(r, value.Text) is not { } id) return HqlRead.No($"there is no {value.Text}");

        // The walk ancestorKey makes, so what is under an issue is one answer.
        return HqlRead.Of((await Rollup.DescendantIdsAsync(r.Db, id, r.Ct)).Select(d => (object)d));
    }

    /// <summary>The words as the search box reads them, or a refusal for a value with no letter or digit.</summary>
    private static Task<HqlRead> WordsAsync(HqlReading r, HqlValue value) =>
        Task.FromResult(SearchQuery.ToTsQuery(value.Text) is { } ts
            ? HqlRead.Of(ts)
            : HqlRead.No($"words need a letter or a digit - \"{value.Text}\" has none"));

    private static async Task<HqlRead> ProjectAsync(HqlReading r, HqlValue value)
    {
        var key = value.Text.ToUpperInvariant();
        var id = await r.Db.Projects.Where(p => p.Key == key).Select(p => (int?)p.Id).FirstOrDefaultAsync(r.Ct);

        return id is { } found ? HqlRead.Of(found) : HqlRead.No($"there is no project {value.Text}");
    }

    private static Task<HqlRead> TypeAsync(HqlReading r, HqlValue value)
    {
        var type = value.Text.ToLowerInvariant();

        // The route's own sentence, so a todo is refused here as it is by type=todo.
        return Task.FromResult(EfHatchIssue.IsBoardType(type)
            ? HqlRead.Of(type)
            : HqlRead.No($"an issue is one of {string.Join(", ", EfHatchIssue.BoardTypes)} - not \"{value.Text}\""));
    }

    private static Task<HqlRead> CategoryAsync(HqlReading r, HqlValue value) =>
        // Any case, as a type is read; refused in the edit's own sentence.
        Task.FromResult(Categories.TryParse(value.Text.ToLowerInvariant(), out var category)
            ? HqlRead.Of(category)
            : HqlRead.No(Categories.Unknown(value.Text)));

    private static async Task<HqlRead> StatusAsync(HqlReading r, HqlValue value)
    {
        var statuses = await r.StatusesAsync();
        var want = Squash(value.Text);

        // Every column that answers to the name, as hatch move reads one:
        // the letters and digits alone, in any case.
        var matches = want.Length == 0 ? [] : statuses.Where(s => Squash(s.Name) == want).ToList();

        return matches.Count > 0
            ? HqlRead.Of(matches.Select(s => (object)s.Id))
            : HqlRead.No($"there is no column \"{value.Text}\" - the columns are {string.Join(", ", statuses.Select(s => s.Name))}");
    }

    private static readonly string NobodyToBeMe = "there is nobody to be me";

    /// <summary>Whether a word is <c>me</c>. A quoted one is too: a value keeps no record of its quotes.</summary>
    private static bool IsMe(HqlValue value) => value.Text.Equals("me", StringComparison.OrdinalIgnoreCase);

    private static async Task<HqlWho> WhoAsync(HqlReading r, Actor actor)
    {
        if (actor.Kind != ActorKind.Key) return new HqlWho(actor, []);

        return new HqlWho(actor, (await r.ReachedAsync()).TryGetValue(actor.Id, out var lists) ? lists : []);
    }

    /// <summary>Every live person and key a name belongs to, in any case; <c>me</c> is the caller, if the caller is live.</summary>
    private static async Task<HqlRead> AssigneeAsync(HqlReading r, HqlValue value)
    {
        var live = await r.LiveAsync();
        List<Actor> found;

        if (IsMe(value))
        {
            // The rule GetAssignees uses: the caller as the directory answers, and only while live.
            var me = await r.MeAsync();
            var mine = me is null ? null : live.FirstOrDefault(a => a.Kind == me.Kind && a.Id == me.Id);
            if (mine is null) return HqlRead.No(NobodyToBeMe);

            found = [mine];
        }
        else
        {
            found = live.Where(a => string.Equals(a.Name, value.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0) return HqlRead.No($"nobody is called \"{value.Text}\"");
        }

        var whos = new List<object>(found.Count);
        foreach (var actor in found) whos.Add(await WhoAsync(r, actor));

        return HqlRead.Of(whos);
    }

    /// <summary>
    /// True of an issue whose card names one of these as its assignee, false of every other. The card reads the
    /// person first, so a key counts only where there is no person - and a todo held by a key counts only
    /// where the key still reaches the todo's list.
    /// </summary>
    private static Expression<Func<EfHatchIssue, bool>> HeldBy(IReadOnlyList<object> things)
    {
        var whos = things.Cast<HqlWho>().ToList();
        var personIds = whos.Where(w => w.Actor.Kind == ActorKind.Person).Select(w => w.Actor.Id).ToList();
        var keyIds = whos.Where(w => w.Actor.Kind == ActorKind.Key).Select(w => w.Actor.Id).ToList();

        var parts = new List<Expression<Func<EfHatchIssue, bool>>>();

        if (personIds.Count > 0)
            parts.Add(i => i.AssigneePersonId != null && personIds.Contains(i.AssigneePersonId.Value));

        if (keyIds.Count > 0)
        {
            parts.Add(i => i.AssigneePersonId == null && i.AssigneeApiKeyId != null && i.Type != EfHatchIssue.Todo
                && keyIds.Contains(i.AssigneeApiKeyId.Value));

            // Each key against the lists it reaches: a todo of a list another named key reaches is not this one's.
            foreach (var who in whos.Where(w => w.Actor.Kind == ActorKind.Key && w.ReachedLists.Count > 0))
            {
                var keyId = who.Actor.Id;
                var lists = who.ReachedLists.ToList();
                parts.Add(i => i.AssigneePersonId == null && i.AssigneeApiKeyId == keyId && i.Type == EfHatchIssue.Todo
                    && lists.Contains(i.ProjectId));
            }
        }

        if (parts.Count == 0) return i => false;

        var parameter = parts[0].Parameters[0];
        var body = parts.Skip(1).Aggregate(
            parts[0].Body, (all, part) => Expression.OrElse(all, new HqlCheck.Rebind(part.Parameters[0], parameter).Visit(part.Body)!));

        return Expression.Lambda<Func<EfHatchIssue, bool>>(body, parameter);
    }

    /// <summary>The lowercase name an issue was filed under; <c>me</c> is the caller's. A name that filed nothing is not refused.</summary>
    private static async Task<HqlRead> CreatorAsync(HqlReading r, HqlValue value)
    {
        if (!IsMe(value)) return HqlRead.Of(value.Text.ToLower());

        return await r.MeAsync() is { } me ? HqlRead.Of(me.Name.ToLower()) : HqlRead.No(NobodyToBeMe);
    }

    /// <summary>
    /// A date, an instant, <c>today</c> or a time before now, read as the span of
    /// time it names. A bare date is that whole day in UTC, as the route's own date
    /// bounds read one; an instant and a time before now are one exact moment.
    /// </summary>
    private static Task<HqlRead> DateAsync(HqlReading r, HqlValue value)
    {
        var text = value.Text.Trim();

        if (IssueMoment.TryParse(text, out var moment))
            return Task.FromResult(HqlRead.Of(moment.HasTime ? Instant(moment.At) : Day(moment.At)));

        var now = r.Time.GetUtcNow();

        if (text.Equals("today", StringComparison.OrdinalIgnoreCase))
        {
            var midnight = new DateTimeOffset(DateOnly.FromDateTime(now.UtcDateTime), TimeOnly.MinValue, TimeSpan.Zero);
            return Task.FromResult(HqlRead.Of(Day(midnight)));
        }

        if (Ago.Match(text) is { Success: true } ago && long.TryParse(ago.Groups[1].Value, out var count))
        {
            try
            {
                var span = char.ToLowerInvariant(ago.Groups[2].Value[0]) switch
                {
                    'h' => TimeSpan.FromHours(count),
                    'd' => TimeSpan.FromDays(count),
                    _ => TimeSpan.FromDays(checked(count * 7)),
                };

                return Task.FromResult(HqlRead.Of(Instant(now - span)));
            }
            catch (Exception e) when (e is OverflowException or ArgumentException)
            {
                // A count too large to be a time before now falls through to the refusal.
            }
        }

        return Task.FromResult(HqlRead.No(
            $"\"{value.Text}\" is not a date - give {IssueMoment.Expected}, today, or a time before now (-12h, -7d, -2w)"));
    }

    private static object Day(DateTimeOffset midnight) => new HqlDateBound(midnight, midnight.AddDays(1).AddTicks(-1));

    private static object Instant(DateTimeOffset at) => new HqlDateBound(at, at);

    /// <summary>
    /// The issues running at the levels <paramref name="levels"/> makes of the
    /// value, by <see cref="PriorityTree.Effective"/> - the level a card shows.
    /// A bound with no levels beyond it reads as no issues, not a refusal.
    /// </summary>
    private static async Task<HqlRead> PriorityAsync(HqlReading r, HqlValue value, Func<int, IEnumerable<int>> levels)
    {
        var names = string.Join(", ", Levels.Select(PriorityLevels.Name));

        if (value.Text.Equals(PriorityLevels.InheritName, StringComparison.OrdinalIgnoreCase))
            return HqlRead.No($"inherit is a setting, not a level - an issue runs at one of {names}");

        if (!PriorityLevels.TryParse(value.Text.ToLowerInvariant(), out var level))
            return HqlRead.No($"a priority is one of {names} - not \"{value.Text}\"");

        var asked = levels(level).ToHashSet();
        var tree = await r.PrioritiesAsync();

        return HqlRead.Of(tree.OrderedIds.Where(id => asked.Contains(tree.Effective(id).Level)).Select(id => (object)id));
    }

    /// <summary>A column's name by its letters and digits alone, lowercased - what <c>hatch move</c> matches on.</summary>
    private static string Squash(string name) =>
        new([.. name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
}
