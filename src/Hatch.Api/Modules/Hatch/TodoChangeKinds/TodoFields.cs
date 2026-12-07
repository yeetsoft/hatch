using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// A value as a field holds it. <see cref="Canon"/> is the text two values are compared by - the way the write stores them - and is
/// null where the field holds nothing; <see cref="Shown"/> is what an answer shows of it, in the form a todo reads it.
/// </summary>
internal readonly record struct FieldValue(string? Canon, JsonNode? Shown);

/// <summary>What a sent value came to: the value, or the sentence the whole change is refused with. No value and no refusal means it is not judged.</summary>
internal readonly record struct Reading(FieldValue? Value, string? Refusal = null)
{
    public static Reading Of(FieldValue value) => new(value);

    public static Reading Refuse(string sentence) => new(null, sentence);

    public static Reading NotJudged => new(null, null);
}

/// <summary>What a todo holds of each field that can clash, read in one go.</summary>
internal sealed record TodoSnapshot(
    long Id, string Title, string Description, string Specification, DateTimeOffset? DueAt, bool DueAtHasTime,
    string? AskedByName, Guid? AskedByPersonId, string? SourceKind, string? SourceQuote, string? SourceLink, string? SourceName, string State,
    string? AssigneeKind, Guid? AssigneeId, string? AssigneeName, bool LeftOutOfReport);

/// <summary>
/// One field of a todo that a change can check: its wire name, the kinds of event that write it, what the todo holds of it and how
/// what the sender says it was, and what it should become, are read so they compare the way the write stores them.
/// </summary>
internal sealed record TodoField(
    string Name,
    string[] Kinds,
    Func<TodoSnapshot, FieldValue> Held,
    Func<JsonElement, Reading> Was,
    Func<JsonElement, IActorDirectory, CancellationToken, Task<Reading>> To);

/// <summary>One field of a change that is to be judged: what was seen, what is wanted and the value as it was sent.</summary>
internal sealed record Candidate(TodoField Field, FieldValue Was, FieldValue Wanted, JsonElement? Sent);

/// <summary>What judging the fields of one change came to: the fields to leave out of the write, and the ones held back.</summary>
internal sealed record Judgement(bool NoSuchTodo, IReadOnlySet<string> NotWritten, IReadOnlyList<HeldField> Held);

/// <summary>
/// The fields of a todo that a change may say what they held, one row each. A field is as wide as an event: whatever one event
/// writes is one field, so a clash can say who made the other change. A place in the rank and a today line are never checked, and
/// the assignee is not either: one kind of change carries it (<c>assign</c>), and it is still not checked.
/// </summary>
internal static class TodoFields
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static readonly TodoField Title = new(
        "title", [EfHatchIssueEvent.Retitled],
        todo => Text(todo.Title.Trim()),
        was => was.ValueKind == JsonValueKind.Null ? Reading.Of(default) : WasText(was, "title", trim: true),
        (to, _, _) => Task.FromResult(
            to.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(to.GetString())
                ? Reading.NotJudged // the route ignores a blank title
                : WasText(to, "title", trim: true)));

    public static readonly TodoField Notes = new(
        "description", [EfHatchIssueEvent.Redescribed],
        todo => Text(todo.Description ?? ""),
        was => was.ValueKind == JsonValueKind.Null ? Reading.Of(Text("")) : WasText(was, "description", trim: false),
        (to, _, _) => Task.FromResult(WasText(to, "description", trim: false)));

    public static readonly TodoField Specification = new(
        "specification", [EfHatchIssueEvent.Respecified],
        todo => Text((todo.Specification ?? "").Trim()),
        was => was.ValueKind == JsonValueKind.Null ? Reading.Of(Text("")) : WasText(was, "specification", trim: true),
        (to, _, _) => Task.FromResult(WasText(to, "specification", trim: true)));

    public static readonly TodoField DueAt = new(
        "dueAt", [EfHatchIssueEvent.DueChanged],
        todo => Moment(IssueMoment.Format(todo.DueAt, todo.DueAtHasTime)),
        was => ReadDue(was),
        (to, _, _) => Task.FromResult(ReadDue(to)));

    public static readonly TodoField AskedBy = new(
        "askedBy", [EfHatchIssueEvent.AskedByChanged],
        todo => todo.AskedByName is { } name ? Person(name, todo.AskedByPersonId) : default,
        was => ReadAskedByWas(was),
        ReadAskedByToAsync);

    public static readonly TodoField Source = new(
        "source", [EfHatchIssueEvent.SourceChanged],
        todo => todo.SourceKind is { } kind ? Origin(kind, todo.SourceQuote, todo.SourceLink, todo.SourceName) : default,
        was => ReadSourceWas(was),
        (to, _, _) => Task.FromResult(ReadSourceTo(to)));

    /// <summary>Whether a todo is left out of the client's report. A boolean, sent as true or false, and never null.</summary>
    public static readonly TodoField LeftOutOfReport = new(
        "leftOutOfReport", [EfHatchIssueEvent.LeftOutOfReportChanged],
        todo => Flag(todo.LeftOutOfReport),
        was => ReadFlag(was),
        (to, _, _) => Task.FromResult(ReadFlag(to)));

    /// <summary>A todo's open, done or dropped. Its kind of event is the status change, and the column it was last put in says who and when.</summary>
    public static readonly TodoField State = new(
        "state", [EfHatchIssueEvent.StatusChanged],
        todo => Text(todo.State),
        was => was.ValueKind == JsonValueKind.String && TodoStates.IsKnown(was.GetString()?.Trim())
            ? Reading.Of(Text(was.GetString()!.Trim()))
            : Reading.Refuse($"was is the state the todo held when the sender last saw it - \"{TodoStates.Open}\", \"{TodoStates.Done}\" or \"{TodoStates.Dropped}\", and never null"),
        (to, _, _) => Task.FromResult(to.ValueKind == JsonValueKind.String ? Reading.Of(Text(to.GetString()!.Trim())) : Reading.Of(default)));

    /// <summary>
    /// Who has the todo. Its kind of event is <c>assignee_changed</c>; never checked by an <c>edit</c>, only by a
    /// <c>handoff</c> and a <c>pick</c> of one it held - see <see cref="TodoChangeKinds.HandoffTodoChange"/>.
    /// </summary>
    public static readonly TodoField Assignee = new(
        "assignee", [EfHatchIssueEvent.AssigneeChanged],
        todo => todo.AssigneeId is { } id ? Actor(todo.AssigneeKind!, id, todo.AssigneeName) : default,
        was => ReadAssigneeWas(was),
        ReadAssigneeToAsync);

    /// <summary>The fields an <c>edit</c> change can check.</summary>
    public static readonly IReadOnlyList<TodoField> Editable = [Title, Notes, Specification, DueAt, AskedBy, Source, LeftOutOfReport];

    // ---- Reading what was sent ----

    private static FieldValue Text(string text) => new(text, JsonValue.Create(text));

    private static Reading WasText(JsonElement value, string name, bool trim)
    {
        if (value.ValueKind != JsonValueKind.String) return Reading.Refuse($"{name} is sent as text, or null where it held nothing");

        var text = value.GetString() ?? "";
        return Reading.Of(Text(trim ? text.Trim() : text));
    }

    private static FieldValue Flag(bool value) => new(value ? "true" : "false", JsonValue.Create(value));

    private static Reading ReadFlag(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => Reading.Of(Flag(true)),
        JsonValueKind.False => Reading.Of(Flag(false)),
        _ => Reading.Refuse("leftOutOfReport is sent as true or false"),
    };

    private static FieldValue Moment(string? formatted) => formatted is null ? default : new(formatted, JsonValue.Create(formatted));

    /// <summary>A due date written either way is one date: the instant or the day, as the route stores it.</summary>
    private static Reading ReadDue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return Reading.Of(default);
        if (value.ValueKind != JsonValueKind.String) return Reading.Refuse($"dueAt is sent as {IssueMoment.Expected}, or null where it held nothing");

        if (!IssuesController.ReadMoment(value.GetString(), "dueAt", out var moment, out var problem)) return Reading.Refuse(problem!);
        return Reading.Of(Moment(moment?.Format()));
    }

    private static FieldValue Person(string? name, Guid? personId)
    {
        var shown = new JsonObject { ["name"] = name, ["personId"] = personId };
        return new(shown.ToJsonString(), shown);
    }

    private static FieldValue Origin(string? kind, string? quote, string? link, string? name)
    {
        var shown = new JsonObject { ["kind"] = kind, ["quote"] = quote, ["link"] = link, ["name"] = name };
        return new(shown.ToJsonString(), shown);
    }

    /// <summary>Who has a todo, as <see cref="Assignee"/> compares it: the kind and id are the canon, the name rides along to show.</summary>
    private static FieldValue Actor(string kind, Guid id, string? name)
    {
        var shown = new JsonObject { ["kind"] = kind, ["id"] = id.ToString(), ["name"] = name };
        return new($"{kind}:{id}", shown);
    }

    /// <summary><c>{ "kind", "id" }</c>, as a sender's own <c>was</c> names who they last saw holding a todo - or null for nobody.</summary>
    private static Reading ReadAssigneeWas(JsonElement was)
    {
        if (was.ValueKind == JsonValueKind.Null) return Reading.Of(default);

        AssigneeRequest? request;
        try
        {
            request = was.ValueKind == JsonValueKind.Object ? was.Deserialize<AssigneeRequest>(Web) : null;
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null) return Reading.Refuse("was is sent as { \"kind\", \"id\" }, or null for nobody");

        var kind = request.Kind?.Trim();
        if (string.IsNullOrEmpty(kind) && request.Id is null) return Reading.Of(default);
        if (string.IsNullOrEmpty(kind) || request.Id is null) return Reading.Refuse("was needs a kind and an id, or neither");

        return Reading.Of(new FieldValue($"{kind}:{request.Id}", null));
    }

    /// <summary>
    /// The person a hand-off's <c>to</c> names, resolved the way the route resolves it. One that does not resolve
    /// has no value to compare: nothing equals it, and it is the route that refuses it if it is ever written.
    /// </summary>
    private static async Task<Reading> ReadAssigneeToAsync(JsonElement to, IActorDirectory actors, CancellationToken ct)
    {
        AssigneeRequest? request;
        try
        {
            request = to.ValueKind == JsonValueKind.Object ? to.Deserialize<AssigneeRequest>(Web) : null;
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null) return Reading.Refuse("to is sent as { \"kind\", \"id\" }");

        var actor = await actors.ResolveAsync(request.Kind, request.Id, ct);
        return Reading.Of(actor is null ? default : Actor(actor.Kind, actor.Id, actor.Name));
    }

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>An object, as it was sent: each name trimmed, and an empty one is nothing.</summary>
    private static Reading ReadAskedByWas(JsonElement was)
    {
        if (was.ValueKind == JsonValueKind.Null) return Reading.Of(default);

        AskedByRequest? request;
        try
        {
            request = was.ValueKind == JsonValueKind.Object ? was.Deserialize<AskedByRequest>(Web) : null;
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null) return Reading.Refuse("askedBy is sent as { \"name\", \"personId\" }, or null where it held nothing");

        var name = Trimmed(request.Name);
        return name is null && request.PersonId is null ? Reading.Of(default) : Reading.Of(Person(name, request.PersonId));
    }

    /// <summary>
    /// The way the route reads it, so a person's name fills in as it does there. One the route would refuse has no value to
    /// compare: nothing equals it, and it is the route that refuses it if it is ever written.
    /// </summary>
    private static async Task<Reading> ReadAskedByToAsync(JsonElement to, IActorDirectory actors, CancellationToken ct)
    {
        var request = to.Deserialize<AskedByRequest>(Web) ?? new AskedByRequest();
        var (askedBy, problem) = await TodoOrigin.ReadAskedByAsync(request, actors, ct);
        if (problem is not null) return Reading.Of(new FieldValue("unreadable:" + to.GetRawText(), null));

        return Reading.Of(askedBy is null ? default : Person(askedBy.Name, askedBy.PersonId));
    }

    private static Reading ReadSourceWas(JsonElement was)
    {
        if (was.ValueKind == JsonValueKind.Null) return Reading.Of(default);

        SourceRequest? request;
        try
        {
            request = was.ValueKind == JsonValueKind.Object ? was.Deserialize<SourceRequest>(Web) : null;
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null) return Reading.Refuse("source is sent as { \"kind\", \"quote\", \"link\", \"name\" }, or null where it held nothing");

        var (kind, quote, link, name) = (Trimmed(request.Kind), Trimmed(request.Quote), Trimmed(request.Link), Trimmed(request.Name));
        return kind is null && quote is null && link is null && name is null ? Reading.Of(default) : Reading.Of(Origin(kind, quote, link, name));
    }

    private static Reading ReadSourceTo(JsonElement to)
    {
        var request = to.Deserialize<SourceRequest>(Web) ?? new SourceRequest();
        if (!TodoOrigin.ReadSource(request, out var source, out var problem)) return Reading.Refuse(problem!);

        return Reading.Of(source is null ? default : Origin(source.Kind, source.Quote, source.Link, source.Name));
    }

    // ---- Reading what is there ----

    /// <summary>
    /// What a todo holds now, read past the tracker so it is what the database holds. Null where there is no such todo for the caller
    /// to see - a hidden one, a board issue and one that is gone are the same.
    /// </summary>
    public static async Task<TodoSnapshot?> ReadAsync(HatchContext db, IActorDirectory actors, string key, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        var row = await db.Issues.AsNoTracking().WithKey(projectKey, number).Where(i => i.Type == EfHatchIssue.Todo)
            .Select(i => new
            {
                i.Id, i.Title, i.Description, i.Specification, i.DueAt, i.DueAtHasTime,
                i.AskedByName, i.AskedByPersonId, i.SourceKind, i.SourceQuote, i.SourceLink, i.SourceName, i.StatusId,
                i.AssigneePersonId, i.AssigneeApiKeyId, i.ProjectId, i.LeftOutOfReport,
            })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        var column = await db.Statuses.AsNoTracking().FirstOrDefaultAsync(s => s.Id == row.StatusId, ct);

        // A person since deleted is no part of what the todo reads as holding - the route compares it the same way.
        var person = (await actors.ResolveAsync(ActorKind.Person, row.AskedByPersonId, ct))?.Id;

        // A key that no longer reaches the list holds nothing, so a change that checks for it reads nobody.
        var assignee = (await IssueProjection.AssigneesOfAsync(db, actors,
            [new IssueProjection.AssigneeRow(row.Id, row.ProjectId, true, row.AssigneePersonId, row.AssigneeApiKeyId)], ct))[row.Id];

        return new TodoSnapshot(
            row.Id, row.Title, row.Description, row.Specification, row.DueAt, row.DueAtHasTime,
            row.AskedByName, person, row.SourceKind, row.SourceQuote, row.SourceLink, row.SourceName,
            column is null ? TodoStates.Open : TodoStates.Of(column),
            assignee?.Kind, assignee?.Id, assignee?.Name, row.LeftOutOfReport);
    }

    /// <summary>
    /// Who made the change that put a field where it is, and when it happened: the newest event of the field's own kinds, ordered
    /// by event id and not by time - a late change may carry an old time. A todo's <c>created</c> event is the fallback, so a field
    /// nobody has changed was put there by whoever made the todo.
    /// </summary>
    public static async Task<(string? By, DateTimeOffset? At)> LastChangeAsync(HatchContext db, long todoId, string[] kinds, CancellationToken ct)
    {
        var events = db.IssueEvents.AsNoTracking().Where(e => e.IssueId == todoId);

        var last = await events.Where(e => kinds.Contains(e.Kind)).OrderByDescending(e => e.Id)
            .Select(e => new { e.Actor, e.At }).FirstOrDefaultAsync(ct);
        last ??= await events.Where(e => e.Kind == EfHatchIssueEvent.Created).OrderByDescending(e => e.Id)
            .Select(e => new { e.Actor, e.At }).FirstOrDefaultAsync(ct);

        return last is null ? (null, null) : (last.Actor, last.At);
    }

    // ---- Judging ----

    /// <summary>
    /// Judges each candidate field against what the todo holds now. The todo is locked first, and read after the lock is held, so two
    /// changes that name one field are judged one after the other, and the second sees what the first wrote.
    /// </summary>
    public static async Task<Judgement> JudgeAsync(TodoChangeRun run, string key, IReadOnlyList<Candidate> candidates, CancellationToken ct)
    {
        var db = run.Service<HatchContext>();

        await run.LockTodoAsync(key, ct);
        if (await ReadAsync(db, run.Service<IActorDirectory>(), key, ct) is not { } todo)
            return new Judgement(true, new HashSet<string>(), []);

        var notWritten = new HashSet<string>(StringComparer.Ordinal);
        var held = new List<HeldField>();

        foreach (var candidate in candidates)
        {
            var there = candidate.Field.Held(todo);

            switch (FieldCheck.Judge(candidate.Was.Canon, there.Canon, candidate.Wanted.Canon, StringComparer.Ordinal))
            {
                case FieldVerdict.Write:
                    break;
                case FieldVerdict.Same:
                    notWritten.Add(candidate.Field.Name);
                    break;
                default:
                    notWritten.Add(candidate.Field.Name);
                    var (by, at) = await LastChangeAsync(db, todo.Id, candidate.Field.Kinds, ct);
                    held.Add(new HeldField(candidate.Field.Name, candidate.Sent, Element(there.Shown), by, at));
                    break;
            }
        }

        return new Judgement(false, notWritten, held);
    }

    /// <summary>Internal so a <c>pick</c> may build a fresh <see cref="HeldField"/> from what a field holds now.</summary>
    internal static JsonElement? Element(JsonNode? node) =>
        node is null ? null : JsonSerializer.SerializeToElement(node);
}
