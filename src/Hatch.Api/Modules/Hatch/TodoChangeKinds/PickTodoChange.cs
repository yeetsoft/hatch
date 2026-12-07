using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>pick</c>: answers a held-back change. It carries <c>change</c> (the id of the change that was held back),
/// <c>field</c> and <c>keep</c> (<c>"mine"</c> or <c>"theirs"</c>). No <c>todo</c> is sent - the held change's own
/// record names it.
/// </summary>
/// <remarks>
/// Keeping <c>"mine"</c> writes the sender's own value, as long as the field still holds what the clash named as
/// there; where it has changed again, nothing is written and the answer is a fresh clash. Keeping <c>"theirs"</c>
/// leaves the field alone. Either way, once a side is kept, a comment goes on the todo naming the value not kept,
/// whose it was and when it was made - the picker is its author. A second pick of the same clash, under the same
/// id or a new one, writes nothing and is answered <c>already_written</c>.
/// </remarks>
public sealed class PickTodoChange : ITodoChangeKind
{
    public const string Name = "pick";
    private const string Mine = "mine";
    private const string Theirs = "theirs";

    private static readonly IReadOnlyList<TodoField> Rows = [.. TodoFields.Editable, TodoFields.State, TodoFields.Assignee];
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly JsonElement JsonNull = JsonSerializer.SerializeToElement<object?>(null);

    public string Kind => Name;

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.Edit);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        if (!change.TryText("change", out var changeText, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("field", out var field, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("keep", out var keep, out problem)) return TodoChangeOutcome.Refuse(problem!);

        if (changeText is null || !Guid.TryParse(changeText, out var heldId))
            return TodoChangeOutcome.Refuse("change is the id of the change that was held back");
        if (keep != Mine && keep != Theirs) return TodoChangeOutcome.Refuse($"keep is \"{Mine}\" or \"{Theirs}\"");

        var db = run.Service<HatchContext>();
        var actors = run.Service<IActorDirectory>();
        var sender = (await actors.MeAsync(ct))!;

        var record = await db.TodoChanges.AsNoTracking()
            .FirstOrDefaultAsync(c => c.SenderKind == sender.Kind && c.SenderId == sender.Id && c.ChangeId == heldId, ct);
        var held = HeldOf(record, field);
        if (record is null || held is null)
        {
            return TodoChangeOutcome.Refuse(
                "change names no held change of yours - change is the id of a change of yours that clashed, and field is one it held back");
        }

        // Taken after the lock on the change's own id, and never before it, the same order JudgeAsync holds a todo in.
        await run.LockTodoAsync(record.Key, ct);

        if (await AlreadyPickedAsync(db, sender, record.Key, heldId, field!, ct)) return TodoChangeOutcome.AlreadyWritten(record.Key);

        if (await TodoFields.ReadAsync(db, actors, record.Key, ct) is not { } todo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

        var row = Rows.First(f => f.Name == field);

        if (keep == Theirs)
            return await KeptAsync(run, record, field!, held.Sent, by: sender.Name, at: record.HappenedAt ?? record.ReceivedAt, ct);

        var seen = row.Was(held.Now ?? JsonNull);
        if (seen.Refusal is not null) return TodoChangeOutcome.Refuse(seen.Refusal);

        // A hand-off's Sent is the whole { "to", "note" }, not the bare value the other fields send - so only the
        // "to" half of it is what the field's own To() reads as what is wanted.
        var toInput = field == TodoFields.Assignee.Name && held.Sent is { ValueKind: JsonValueKind.Object } sentObject
            && sentObject.TryGetProperty("to", out var toElement)
                ? toElement
                : held.Sent ?? JsonNull;
        var wanted = await row.To(toInput, actors, ct);
        if (wanted.Refusal is not null) return TodoChangeOutcome.Refuse(wanted.Refusal);

        var there = row.Held(todo);
        switch (FieldCheck.Judge(seen.Value?.Canon, there.Canon, wanted.Value?.Canon, StringComparer.Ordinal))
        {
            case FieldVerdict.Clash:
                var (by, at) = await TodoFields.LastChangeAsync(db, todo.Id, row.Kinds, ct);
                return TodoChangeOutcome.Wrote(record.Key, [new HeldField(field!, held.Sent, TodoFields.Element(there.Shown), by, at)]);
            case FieldVerdict.Write:
            // A hand-off already theirs is Same, not Write - and still has to run, so the note still arrives.
            case FieldVerdict.Same when field == TodoFields.Assignee.Name:
                var wrote = await WriteAsync(run, record.Key, field!, held.Sent, ct);
                if (!wrote.IsWritten) return wrote;
                break;
        }

        return await KeptAsync(run, record, field!, held.Now, by: held.By ?? "Someone", at: held.At, ct);
    }

    /// <summary>The held entry for <paramref name="field"/>, or null where the record holds no clash at all, or none for that field.</summary>
    private static HeldField? HeldOf(EfHatchTodoChange? record, string? field)
    {
        if (field is null || record?.Answer is not { Length: > 0 } answer || answer[0] != '[') return null;
        return JsonSerializer.Deserialize<List<HeldField>>(answer, TodoChangeQueue.Answers)?.FirstOrDefault(h => h.Field == field);
    }

    /// <summary>Whether this sender has already picked <paramref name="field"/> of the change <paramref name="heldId"/>, under any id.</summary>
    private static async Task<bool> AlreadyPickedAsync(HatchContext db, Actor sender, string key, Guid heldId, string field, CancellationToken ct)
    {
        var answers = await db.TodoChanges.AsNoTracking()
            .Where(c => c.SenderKind == sender.Kind && c.SenderId == sender.Id && c.Kind == Name && c.Key == key)
            .Select(c => c.Answer)
            .ToListAsync(ct);

        foreach (var answer in answers)
        {
            if (answer is not { Length: > 0 } note || note[0] != '{') continue;
            var picked = JsonSerializer.Deserialize<PickNote>(note, Web);
            if (picked is not null && picked.Picked == heldId && picked.Field == field) return true;
        }

        return false;
    }

    /// <summary>Writes the sender's value to the field: a <c>PATCH</c> for the seven edit fields, or the state route for <c>state</c>.</summary>
    private static async Task<TodoChangeOutcome> WriteAsync(TodoChangeRun run, string key, string field, JsonElement? sent, CancellationToken ct)
    {
        if (field == TodoFields.State.Name)
        {
            var state = sent is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
            var answer = await run.Controller<TodosController>().PutTodoState(key, new TodoStateRequest(state), ct);
            return ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);
        }

        if (field == TodoFields.Assignee.Name)
        {
            AssigneeRequest? to = null;
            string? note = null;
            if (sent is { ValueKind: JsonValueKind.Object } handoff)
            {
                if (handoff.TryGetProperty("to", out var toValue) && toValue.ValueKind == JsonValueKind.Object)
                    to = toValue.Deserialize<AssigneeRequest>(Web);
                if (handoff.TryGetProperty("note", out var noteValue) && noteValue.ValueKind == JsonValueKind.String)
                    note = noteValue.GetString();
            }

            var answer = await run.Controller<TodosController>().PostTodoHandoff(key, new TodoHandoffRequest(to, note), ct);
            return ActionOutcome.From(answer, key, ActionOutcome.NoSuchTodo);
        }

        var patch = new JsonObject { [field] = sent is { } value ? JsonNode.Parse(value.GetRawText()) : null };
        if (!Fields.TryRead(JsonSerializer.SerializeToElement(patch), out IssuePatchRequest? request, out var problem))
            return TodoChangeOutcome.Refuse(problem!);

        var patched = await run.Controller<IssuesController>().PatchIssue(key, request!, ct);
        return ActionOutcome.From(patched, key, ActionOutcome.NoSuchTodo);
    }

    /// <summary>
    /// Once a side is kept: a comment naming <paramref name="notKept"/>, whose it was and when, then the note that marks this
    /// field of this held change as picked.
    /// </summary>
    private static async Task<TodoChangeOutcome> KeptAsync(
        TodoChangeRun run, EfHatchTodoChange record, string field, JsonElement? notKept, string by, DateTimeOffset? at, CancellationToken ct)
    {
        var header = $"{by}'s {Label(field)}, set {Formatted(at)}, was not kept:";

        foreach (var chunk in Chunks(header, Describe(field, notKept)))
        {
            var answer = await run.Controller<IssueThreadController>().AddComment(record.Key, new CommentCreateRequest(chunk), ct);
            var outcome = ActionOutcome.From(answer, record.Key, ActionOutcome.NoSuchTodo);
            if (!outcome.IsWritten) return outcome;
        }

        var note = JsonSerializer.SerializeToNode(new PickNote(record.ChangeId, field), Web)!;
        return TodoChangeOutcome.Picked(record.Key, note);
    }

    private static string Label(string field) => field switch
    {
        "title" => "title",
        "description" => "notes",
        "specification" => "specification",
        "dueAt" => "due date",
        "askedBy" => "asked by",
        "source" => "source",
        "state" => "state",
        "assignee" => "assignee",
        _ => field,
    };

    private static string Formatted(DateTimeOffset? at) =>
        at is { } instant ? instant.ToString("d MMM yyyy 'at' HH:mm 'UTC'", CultureInfo.InvariantCulture) : "an unknown time";

    /// <summary>A value as a comment reads it: an object by its name, or its kind, quote and link; null or empty as <c>nothing</c>.</summary>
    private static string Describe(string field, JsonElement? value)
    {
        if (value is not { } v || v.ValueKind == JsonValueKind.Null) return "nothing";

        switch (field)
        {
            case "askedBy":
                var name = Text(v, "name");
                return name ?? "nothing";
            case "assignee":
                return Text(v, "name") ?? "nobody";
            case "source":
                var parts = new[] { Text(v, "kind"), Text(v, "name"), Quoted(v), Text(v, "link") }.OfType<string>().ToList();
                return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
            default:
                if (v.ValueKind != JsonValueKind.String) return v.GetRawText();
                var text = v.GetString();
                return string.IsNullOrEmpty(text) ? "nothing" : text;
        }
    }

    private static string? Text(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(p.GetString())
            ? p.GetString()
            : null;

    private static string? Quoted(JsonElement obj) => Text(obj, "quote") is { } quote ? $"\"{quote}\"" : null;

    /// <summary>
    /// <paramref name="value"/> split so that no comment passes <see cref="EfHatchComment.MaxBodyLength"/>: the first carries
    /// <paramref name="header"/>, and the rest open <c>(continued)</c>. Never cuts inside a surrogate pair.
    /// </summary>
    private static IEnumerable<string> Chunks(string header, string value)
    {
        const string continued = "(continued)\n\n";
        var opener = header + "\n\n";

        var pos = 0;
        var len = Clamp(value, pos, Math.Max(0, Math.Min(EfHatchComment.MaxBodyLength - opener.Length, value.Length - pos)));
        yield return opener + value[pos..(pos + len)];
        pos += len;

        while (pos < value.Length)
        {
            len = Clamp(value, pos, Math.Max(0, Math.Min(EfHatchComment.MaxBodyLength - continued.Length, value.Length - pos)));
            yield return continued + value[pos..(pos + len)];
            pos += len;
        }
    }

    /// <summary>One shorter where the cut would land between the two halves of a surrogate pair.</summary>
    private static int Clamp(string value, int start, int len) =>
        len > 0 && start + len < value.Length && char.IsHighSurrogate(value[start + len - 1]) ? len - 1 : len;

    /// <summary>What a written pick's record carries, so a later pick of the same field of the same held change reads as already written.</summary>
    private sealed record PickNote(Guid Picked, string Field);
}
