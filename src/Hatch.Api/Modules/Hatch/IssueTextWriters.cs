using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Who last wrote an issue's description and its Specification. The pair on the
/// issue - a name and a kind - says who wrote the text last, and nothing of who
/// wrote it first. Null in both means nobody is named: text written before the
/// pair existed, text the board composed itself, or no text.
/// </summary>
internal static class IssueTextWriters
{
    /// <summary>The caller as a writer: the actor's name, and whether it is a key or a person.</summary>
    internal static async Task<Writer> CallerAsync(ICallerIdentity caller, CancellationToken ct) =>
        new(await caller.ActorNameAsync(ct), await caller.IsProgramAsync(ct) ? ActorKind.Key : ActorKind.Person);

    /// <summary>
    /// Names <paramref name="writer"/> over the description, or nobody where
    /// <paramref name="description"/> is empty - an empty text has nobody's
    /// words in it.
    /// </summary>
    internal static void SetDescription(EfHatchIssue issue, Writer writer, string description)
    {
        var empty = string.IsNullOrWhiteSpace(description);
        issue.DescriptionWrittenBy = empty ? null : writer.Name;
        issue.DescriptionWrittenByKind = empty ? null : writer.Kind;
    }

    /// <summary>The same for the Specification.</summary>
    internal static void SetSpecification(EfHatchIssue issue, Writer writer, string specification)
    {
        var empty = string.IsNullOrWhiteSpace(specification);
        issue.SpecificationWrittenBy = empty ? null : writer.Name;
        issue.SpecificationWrittenByKind = empty ? null : writer.Kind;
    }

    internal readonly record struct Writer(string Name, string Kind);
}
