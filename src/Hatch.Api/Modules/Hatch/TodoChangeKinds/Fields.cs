using System.Text.Json;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>What the kinds share: reading a change's fields as the request of the route they write through, and naming a todo.</summary>
internal static class Fields
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The names a request type takes, as a client sends them.</summary>
    public static HashSet<string> NamesOf<T>() =>
        typeof(T).GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Reads an object as the request a route takes. What cannot be read is a sentence naming where.</summary>
    public static bool TryRead<T>(JsonElement fields, out T? request, out string? problem)
    {
        request = default;
        problem = null;
        try
        {
            request = fields.Deserialize<T>(Web);
            return true;
        }
        catch (JsonException e)
        {
            problem = $"the fields of this change could not be read ({e.Path})";
            return false;
        }
    }

    /// <summary>
    /// The key a written change answers under: a todo's key as the route reads it, so <c>todo-3</c> and <c>TODO-3</c> are
    /// answered alike.
    /// </summary>
    public static string Canonical(string key) =>
        IssueKey.TryParse(key, out var projectKey, out var number) ? IssueKey.Format(projectKey, number) : key.Trim();

    /// <summary>A change's <c>todo</c>: the key it names, or the sentence it is refused with.</summary>
    public static TodoName Todo(TodoChange change, TodoChangeRun run, string field = "todo")
    {
        if (!change.TryText(field, out var name, out var problem)) return new(null, problem);
        return run.Resolve(name);
    }
}
