using System.Text.Json;
using System.Text.RegularExpressions;
using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one place a ticket's human note is cleaned, judged and written: <see cref="IssueHumanNoteController"/>
/// writes it for a request, and <see cref="IssuesController"/> reads it at filing, so the two cannot come to
/// hold different rules. See <see cref="HumanNoteDto"/>.
/// </summary>
internal static partial class HumanNoteWrites
{
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Trimmed, with each newline and run of space made one space; null for nothing left.</summary>
    private static string? Clean(string? text)
    {
        if (text is null) return null;
        var one = Spaces().Replace(text, " ").Trim();
        return one.Length == 0 ? null : one;
    }

    /// <summary>
    /// The note as it is stored - each part cleaned, and null where all three are blank - or the sentence of
    /// the 400 where a part is too long or out of range.
    /// </summary>
    public static bool TryNormalise(HumanNoteDto? note, out HumanNoteDto? clean, out string? refusal)
    {
        clean = null;
        refusal = null;
        if (note is null) return true;

        var doing = Clean(note.Do);
        var with = Clean(note.With);
        if (doing is { Length: > HumanNoteDto.MaxDo })
        {
            refusal = $"what to do is at most {HumanNoteDto.MaxDo} characters";
            return false;
        }

        if (with is { Length: > HumanNoteDto.MaxWith })
        {
            refusal = $"what it is done with is at most {HumanNoteDto.MaxWith} characters";
            return false;
        }

        if (note.Minutes is { } minutes && (minutes < HumanNoteDto.MinMinutes || minutes > HumanNoteDto.MaxMinutes))
        {
            refusal = $"minutes is a whole number from {HumanNoteDto.MinMinutes} to {HumanNoteDto.MaxMinutes}";
            return false;
        }

        clean = doing is null && with is null && note.Minutes is null ? null : new HumanNoteDto(doing, note.Minutes, with);
        return true;
    }

    /// <summary>The note the issue holds, or null where it holds none.</summary>
    public static HumanNoteDto? Of(EfHatchIssue issue) =>
        issue.HumanNoteDo is null && issue.HumanNoteMinutes is null && issue.HumanNoteWith is null
            ? null
            : new HumanNoteDto(issue.HumanNoteDo, issue.HumanNoteMinutes, issue.HumanNoteWith);

    /// <summary>Sets the three columns from a note already through <see cref="TryNormalise"/>. No event.</summary>
    public static void Set(EfHatchIssue issue, HumanNoteDto? clean)
    {
        issue.HumanNoteDo = clean?.Do;
        issue.HumanNoteMinutes = clean?.Minutes;
        issue.HumanNoteWith = clean?.With;
    }

    /// <summary>
    /// Stages the change on <paramref name="issue"/> - the event and the three columns - and returns whether
    /// anything changed. Setting what the issue already holds stages nothing and does not move
    /// <c>UpdatedAt</c>. The caller saves. <paramref name="clean"/> has been through <see cref="TryNormalise"/>.
    /// </summary>
    public static bool Stage(EfHatchIssue issue, HumanNoteDto? clean, string actor, DateTimeOffset now)
    {
        var from = Of(issue);
        if (from == clean) return false;

        issue.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.HumanNoteChanged,
            Payload = JsonSerializer.Serialize(new { from, to = clean }, Options),
            At = now,
        });

        Set(issue, clean);
        issue.UpdatedAt = now;
        return true;
    }

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
