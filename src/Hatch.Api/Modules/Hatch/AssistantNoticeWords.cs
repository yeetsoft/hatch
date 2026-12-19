using System.Globalization;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Why a runner cannot answer, in the Assistant page's words, for somewhere the page is not: a chat
/// thread. The order is <c>pickNotice</c>'s in <c>lib/assistantState.ts</c> and each sentence is
/// <c>AssistantNotice.tsx</c>'s, without its buttons or its advice, which point at the page. A change to
/// either is a change here. The page's "none of your runners is running" is left out: a runner that is
/// not running reads as off.
/// </summary>
public static class AssistantNoticeWords
{
    /// <summary>The sentence, or null where nothing is wrong.</summary>
    /// <param name="cutOff">The open turn's runner has gone quiet, or the turn ended cut.</param>
    /// <param name="zone">The zone a time of day is told in: a thread is read by several people.</param>
    public static string? For(ConversationRunnerView view, bool cutOff, DateTimeOffset now, TimeZoneInfo zone)
    {
        var name = view.Name;

        if (view.Revoked) return $"{name}’s key is revoked. It cannot answer, and this conversation stays as it is.";
        if (view.State == "off" && view.Live) return Off(view);
        if (view.ExhaustedUntil is { } until && until > now)
            return $"{name} is out of usage until {ResetClockWords(until, now, zone)}. Its account has none left, so it cannot answer.";
        if (view.AgentDownKind is { } kind)
        {
            var failure = kind == RunnerAgentDownKinds.SignedOut
                ? "Its agent is signed out"
                : "Its agent will not start";
            return $"{name} cannot answer. {failure}.";
        }
        if (cutOff)
        {
            var ago = view.LastSeenAt is { } seen ? $" {AgoPhrase(seen, now)}" : "";
            return $"The answer was cut off. {name} stopped answering{ago}. It carries on when {name} is back.";
        }
        if (view.State == "off") return Off(view);

        return view.Paused ? $"{name} is paused, and still answers here." : null;
    }

    /// <summary>
    /// What a thread says where the person has runners and none can answer: the page's "None of your
    /// runners is running" (<c>AssistantNotice.tsx</c>), each runner by name with when it was last seen,
    /// then how to start one and how to file without one. A runner that is up but offers no conversations
    /// says so and why, as <see cref="For"/> does. <paramref name="runnerLink"/> is where a runner's own
    /// page is, or null where Hatch has no address.
    /// </summary>
    public static ChatMessageContent NoneRunning(
        IReadOnlyList<ConversationRunnerView> runners, DateTimeOffset now, Func<string, string?> runnerLink)
    {
        var title = runners.Any(r => r.Live) ? "None of your runners can answer" : "None of your runners is running";

        IReadOnlyList<IReadOnlyList<ChatSpan>> lines =
        [
            .. runners.Select(r => (IReadOnlyList<ChatSpan>)
            [
                new ChatSpan(r.Name, Bold: true, Url: runnerLink(r.Name)),
                new ChatSpan($" {Standing(r, now)}"),
            ]),
            [new ChatSpan("Start one on its own machine with ", Italic: true), new ChatSpan("hatch go-to-work", Italic: true, Bold: true),
                new ChatSpan(". A paused runner answers too.", Italic: true)],
            [new ChatSpan("To file a ticket without a runner, mention me in a channel or use /hatch.", Italic: true)],
        ];

        return new ChatMessageContent(title, null, [], [], Rich: lines);
    }

    private static string Standing(ConversationRunnerView runner, DateTimeOffset now)
    {
        if (runner.Live)
            return string.IsNullOrEmpty(runner.Why) ? "offers no conversations" : $"offers no conversations. {char.ToUpperInvariant(runner.Why[0])}{runner.Why[1..]}";

        return runner.LastSeenAt is { } seen ? $"last seen {AgoPhrase(seen, now)}" : "never seen";
    }

    private static string Off(ConversationRunnerView view) =>
        $"{view.Name} offers no conversations." + (string.IsNullOrEmpty(view.Why) ? "" : $" {view.Why}");

    /// <summary><c>7:40pm</c> today, <c>Tuesday at 7:40pm</c> within the week, <c>Oct 5 at 7:40pm</c> otherwise, as <c>resetClockWords</c> in <c>lib/attention.ts</c>.</summary>
    internal static string ResetClockWords(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var then = TimeZoneInfo.ConvertTime(at, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var clock = then.ToString("h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant();

        var days = (then.Date - today).Days;
        if (days == 0) return clock;

        var day = then.ToString(days is > 0 and < 7 ? "dddd" : "MMM d", CultureInfo.InvariantCulture);
        return $"{day} at {clock}";
    }

    /// <summary><c>just now</c>, <c>4 minutes ago</c>, <c>3 days ago</c>, as <c>agoPhrase</c> in <c>lib/claim.ts</c>.</summary>
    internal static string AgoPhrase(DateTimeOffset at, DateTimeOffset now)
    {
        var seconds = (long)Math.Max(0, (now - at).TotalSeconds);
        if (seconds < 10) return "just now";
        if (seconds < 60) return $"{seconds} seconds ago";

        var minutes = seconds / 60;
        if (minutes < 60) return minutes == 1 ? "1 minute ago" : $"{minutes} minutes ago";

        var hours = minutes / 60;
        if (hours < 24) return hours == 1 ? "1 hour ago" : $"{hours} hours ago";

        var days = hours / 24;
        return days == 1 ? "1 day ago" : $"{days} days ago";
    }
}
