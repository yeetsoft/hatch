using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rule that lets a call say it is a turn of a conversation: the <c>Hatch-Conversation</c> header names one, and the
/// board keeps the stamp only where that conversation's runner key is the calling key. A header anyone can send is a hint,
/// never a fact, so anything else is dropped and the call goes through unstamped - never refused.
/// </summary>
public static class ConversationStamps
{
    /// <summary>The request header. No <c>X-</c> prefix, like the revision header.</summary>
    public const string Header = "Hatch-Conversation";

    /// <summary>
    /// Sets <see cref="RequestScope.ConversationId"/> and <see cref="RequestScope.ForPersonId"/> when the request names a
    /// conversation that belongs to its own key. No header, a bad GUID, a browser (no key), an unknown id and another key's
    /// id all set nothing and say nothing.
    /// </summary>
    public static async Task ResolveAsync(
        HttpContext http, ICallerIdentity caller, HatchContext db, RequestScope scope, CancellationToken ct)
    {
        if (!http.Request.Headers.TryGetValue(Header, out var values)
            || !Guid.TryParse(values.ToString().Trim(), out var id))
            return;

        if (await caller.ApiKeyAsync(ct) is not { } key) return;

        // Read once through the scope's own context, which has no filter on conversations.
        var conversation = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.ApiKeyId, c.PersonId })
            .FirstOrDefaultAsync(ct);
        if (conversation is null || conversation.ApiKeyId != key.Id) return;

        scope.ConversationId = id;
        scope.ForPersonId = conversation.PersonId;
    }

    /// <summary>
    /// The name of each distinct person the events were written for, resolved once per person and not once per event, so a
    /// rename shows at once. Empty where no event names one. A person who no longer resolves has no entry.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(
        IActorDirectory? actors, IEnumerable<EfHatchIssueEvent> events, CancellationToken ct)
    {
        var names = new Dictionary<Guid, string>();
        if (actors is null) return names;

        foreach (var person in events.Where(e => e.ForPersonId is not null).Select(e => e.ForPersonId!.Value).Distinct())
            if ((await actors.ResolveAsync(ActorKind.Person, person, ct))?.Name is { } name)
                names[person] = name;
        return names;
    }

    /// <summary>The event as a client reads it: who it was for by name, and never the conversation.</summary>
    public static IssueEventDto Dto(EfHatchIssueEvent e, IReadOnlyDictionary<Guid, string> names) => new(
        e.Id, e.Actor, e.Kind, IssueEventPayload.Parse(e.Payload), e.At,
        e.ArrivedAt != e.At ? e.ArrivedAt : null,
        e.ForPersonId is { } person ? names.GetValueOrDefault(person) : null);
}
