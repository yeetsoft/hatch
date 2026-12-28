using System.Text.Json;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>The question a ticket's message offers buttons for.</summary>
public sealed record TicketQuestion(long Id, string Body, IReadOnlyList<QuestionOptionDto> Options);

/// <summary>
/// What waits on a person as one sweep read it: each ticket's item from the waiting list, by key, and each
/// ticket's oldest open question that has options, by issue id.
/// </summary>
public sealed record TicketWaits(
    IReadOnlyDictionary<string, WaitingItemDto> Items, IReadOnlyDictionary<long, TicketQuestion> Questions)
{
    public static TicketWaits None { get; } = new(
        new Dictionary<string, WaitingItemDto>(), new Dictionary<long, TicketQuestion>());
}

/// <summary>
/// What a ticket's one direct message says: what to do, every reason it waits, since when and what it holds,
/// with the buttons of an open question; and, once nothing waits, how it ended and when. It reads and builds;
/// <see cref="StuckOwnerMessages"/> queues.
/// </summary>
/// <remarks>
/// Every reason is the waiting list's (<see cref="Waiting"/>), so a ticket waits for a person exactly while the
/// list holds it. Nothing built here names the time of the read: the same ticket in the same state gives the
/// same text, which is what lets <see cref="ChatOutbox"/> leave an unchanged message alone.
/// </remarks>
public sealed class TicketMessages(HatchContext db, Waiting waiting, ChatLinks links)
{
    /// <summary>The start of the line that says a wait ended. It is always the content's last line.</summary>
    internal const string EndedPrefix = "Ended: ";

    /// <summary>The waiting list and the open questions, read once for a sweep.</summary>
    public async Task<TicketWaits> ReadAsync(CancellationToken ct)
    {
        var items = (await waiting.ReadAsync(false, [], ct)).Items
            .Where(i => i.Key is not null)
            .ToDictionary(i => i.Key!, StringComparer.Ordinal);

        // Unanswered only: a key's answer leaves a look back waiting, and it has nothing left to press.
        var open = await (await Questions.WaitingAsync(db, ct))
            .Where(c => c.Options != null && !c.Issue!.Status!.IsTerminal && !db.Comments.Any(a => a.AnswersId == c.Id))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.IssueId, c.Body, c.Options })
            .ToListAsync(ct);

        var questions = new Dictionary<long, TicketQuestion>();
        foreach (var row in open)
            if (Questions.ReadOptions(row.Options) is { } options)
                questions.TryAdd(row.IssueId, new TicketQuestion(row.Id, row.Body, options));

        return new TicketWaits(items, questions);
    }

    /// <summary>The message for a ticket with an item in the waiting list.</summary>
    public ChatMessageContent Waits(string key, string title, WaitingItemDto item, TicketQuestion? question)
    {
        var reasons = new[] { item.Why }.Concat(item.Also.Select(a => a.Why)).Select(OneLine).Distinct().ToList();
        var lines = new List<string> { item.Do };
        lines.AddRange(reasons);
        lines.Add($"Since {ChatText.When(item.Since)}");
        lines.Add($"Holds {item.Holds} {(item.Holds == 1 ? "ticket" : "tickets")}, frees {item.Frees}");

        if (question is null) return Content(key, title, lines);

        var (actions, inPlaceOfActions) = QuestionChatContent.Buttons(question.Id, question.Options);

        // The question in full, where the line above has not already said all of it.
        var body = reasons.Contains(question.Body.Trim()) ? null : question.Body;

        return Content(key, title, lines) with
        {
            Body = body,
            Actions = actions,
            InPlaceOfActions = inPlaceOfActions,
            Rich = [[new ChatSpan("Answer in Hatch", Url: links.Ballot())]],
        };
    }

    /// <summary>
    /// The message for a ticket the waiting list does not hold, told for the first time: the stuck check's own
    /// reason and clock.
    /// </summary>
    public ChatMessageContent Stuck(string key, string title, string reason, DateTimeOffset since) =>
        Content(key, title, [OneLine(reason), $"Since {ChatText.When(since)}"]);

    /// <summary>The direct message once nothing waits: the ticket, and the one line saying how it ended.</summary>
    public ChatMessageContent Ended(string key, string title, string ended) => Content(key, title, [ended]);

    /// <summary>
    /// The line saying how a wait ended and when: the latest answer or move since <paramref name="since"/>,
    /// which is when the message was last said. With neither, the time is <paramref name="now"/>.
    /// </summary>
    public async Task<string> EndedLineAsync(long issueId, DateTimeOffset since, DateTimeOffset now, CancellationToken ct)
    {
        var last = await db.IssueEvents.IgnoreQueryFilters().BoardsOnly().AsNoTracking()
            .Where(e => e.IssueId == issueId && e.At >= since
                && (e.Kind == EfHatchIssueEvent.Answered || e.Kind == EfHatchIssueEvent.StatusChanged))
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
            .Select(e => new { e.Kind, e.Actor, e.Payload, e.At })
            .FirstOrDefaultAsync(ct);

        var how = last switch
        {
            { Kind: EfHatchIssueEvent.Answered } => $"answered by {OneLine(last.Actor)}",
            { Kind: EfHatchIssueEvent.StatusChanged } when ColumnOf(last.Payload) is { } column =>
                $"moved to {OneLine(column)} by {OneLine(last.Actor)}",
            _ => null,
        };

        return how is null
            ? $"{EndedPrefix}nothing waits on a person now, at {ChatText.When(now)}."
            : $"{EndedPrefix}{how} at {ChatText.When(last!.At)}.";
    }

    /// <summary>Whether this content says its wait ended.</summary>
    internal static bool IsEnded(ChatMessageContent content) =>
        content.Lines is [.., var last] && last.StartsWith(EndedPrefix, StringComparison.Ordinal);

    internal static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private ChatMessageContent Content(string key, string title, IReadOnlyList<string> lines) =>
        new($"{key} {OneLine(title)}", null, lines, [],
            TitleLink: links.Issue(key) is { } url ? new ChatLink(key, url) : null);

    private static string? ColumnOf(string? payload)
    {
        if (payload is null) return null;

        try
        {
            using var parsed = JsonDocument.Parse(payload);
            return parsed.RootElement.ValueKind == JsonValueKind.Object
                && parsed.RootElement.TryGetProperty("to", out var to) && to.ValueKind == JsonValueKind.String
                    ? to.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
