using Hatch.Api.Common;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Who asked for a todo and where the ask came from, read off a request into the
/// values to store or into the sentence that refuses them. Both routes that set
/// them go through here - the add and the patch - so they cannot disagree.
///
/// Either object with nothing in it reads as null, which a patch takes as the
/// clear.
/// </summary>
internal static class TodoOrigin
{
    /// <summary>What a patch naming either field is told on an issue that is not a todo.</summary>
    internal const string OnlyATodo = "only a todo says who asked for it and where from - leave askedBy and source out";

    /// <summary>What a patch naming <c>needsTicket</c> is told on an issue that is not a todo.</summary>
    internal const string OnlyATodoNeedsATicket = "only a todo can need a ticket - leave needsTicket out";

    /// <summary>What a patch naming <c>leftOutOfReport</c> is told on an issue that is not a todo.</summary>
    internal const string OnlyATodoLeftOut = "only a todo can be left out of a report - leave leftOutOfReport out";

    /// <summary>
    /// The name is trimmed and otherwise kept as written. A person id has to name
    /// a live person, member of the list or not, and gives its name where the
    /// request has none.
    /// </summary>
    internal static async Task<(AskedByDto? AskedBy, string? Error)> ReadAskedByAsync(
        AskedByRequest request, IActorDirectory actors, CancellationToken ct)
    {
        var name = Trimmed(request.Name);
        if (name is { Length: > PersonName.MaxChars })
            return (null, $"askedBy.name is at most {PersonName.MaxChars} characters");

        if (request.PersonId is not { } personId)
            return (name is null ? null : new AskedByDto(name, null), null);

        var person = await actors.ResolveAsync(ActorKind.Person, personId, ct);
        if (person is null) return (null, "askedBy.personId names nobody - there is no such person");

        return (new AskedByDto(name ?? person.Name, person.Id), null);
    }

    /// <summary>The quote, the link and the name are trimmed; the quote and the name are otherwise stored as typed.</summary>
    internal static bool ReadSource(SourceRequest request, out SourceDto? source, out string? error)
    {
        source = null;
        error = null;

        var kind = Trimmed(request.Kind);
        var quote = Trimmed(request.Quote);
        var link = Trimmed(request.Link);
        var name = Trimmed(request.Name);
        if (kind is null && quote is null && link is null && name is null) return true;

        var kinds = string.Join(", ", EfHatchIssue.SourceKinds);
        if (kind is null)
            error = $"a source needs a kind - one of {kinds}";
        else if (!EfHatchIssue.SourceKinds.Contains(kind))
            error = $"a source's kind is one of {kinds} - not \"{kind}\"";
        else if (quote is { Length: > EfHatchIssue.MaxSourceQuoteLength })
            error = $"source.quote is at most {EfHatchIssue.MaxSourceQuoteLength} characters";
        else if (link is { Length: > EfHatchIssue.MaxSourceLinkLength })
            error = $"source.link is at most {EfHatchIssue.MaxSourceLinkLength} characters";
        else if (link is not null && !IssuesController.IsWebAddress(link))
            error = $"\"{link}\" is not a source link - give an absolute http or https address, like https://example.com/thread/12";
        else if (name is { Length: > EfHatchIssue.MaxSourceNameLength })
            error = $"source.name is at most {EfHatchIssue.MaxSourceNameLength} characters";

        if (error is not null) return false;

        source = new SourceDto(kind!, quote, link, name);
        return true;
    }

    /// <summary>One side of an <c>asked_by_changed</c> payload, in the names the wire uses.</summary>
    internal static object? AskedByPayload(AskedByDto? askedBy) =>
        askedBy is null ? null : new { name = askedBy.Name, personId = askedBy.PersonId };

    /// <summary>One side of a <c>source_changed</c> payload.</summary>
    internal static object? SourcePayload(SourceDto? source) =>
        source is null ? null : new { kind = source.Kind, quote = source.Quote, link = source.Link, name = source.Name };

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
