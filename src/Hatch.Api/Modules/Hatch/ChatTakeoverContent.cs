using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>Where a takeover message stands. Each state is drawn from the takeover, never stored.</summary>
public enum ChatTakeoverState
{
    /// <summary>Offered and not answered.</summary>
    Offer,

    /// <summary>Asked for; the loop has not yet stood down.</summary>
    Asked,

    /// <summary>The conversation holds the machine.</summary>
    Held,

    /// <summary>Being given back; the loop has not yet taken it.</summary>
    Returning,

    /// <summary>The takeover is over: the words are in <see cref="ChatTakeoverEnding"/>.</summary>
    Ended,

    /// <summary>"Not now" was pressed.</summary>
    Dismissed,
}

/// <summary>How a takeover ended, in words: a bold <paramref name="Lead"/>, then lines.</summary>
public sealed record ChatTakeoverEnding(string? Lead, IReadOnlyList<string> Lines);

/// <summary>
/// What the takeover message in a chat thread says (HA-3608), built from a state and the facts of the
/// takeover. Pure: the words follow the page's takeover card and band
/// (<c>components/AssistantTakeover.tsx</c>), and a button's id comes from <see cref="ChatTakeoverAction"/>.
/// </summary>
public static class ChatTakeoverContent
{
    /// <summary>The most lines of a report the message carries, and the most a line holds.</summary>
    internal const int MaxEndingLines = 8;
    internal const int MaxEndingLineLength = 300;

    /// <summary>The message for <paramref name="state"/>.</summary>
    /// <param name="rowId">The message's row, which its buttons carry.</param>
    /// <param name="runner">The runner's name.</param>
    /// <param name="ticket">The ticket in flight, or the one the takeover was asked after; null where none.</param>
    /// <param name="minutes">How long that ticket has been held.</param>
    /// <param name="when"><see cref="EfHatchRunnerTakeover.After"/> or <see cref="EfHatchRunnerTakeover.Now"/>; ignored while only offered.</param>
    /// <param name="ending">How it ended, for <see cref="ChatTakeoverState.Ended"/>.</param>
    /// <param name="hatchUrl">The conversation on the Hatch page, shown where the buttons cannot be.</param>
    public static ChatMessageContent For(
        long rowId, ChatTakeoverState state, string runner, string? ticket, int minutes, string? when,
        ChatTakeoverEnding? ending = null, string? hatchUrl = null)
    {
        List<IReadOnlyList<ChatSpan>> lines = [];
        List<ChatAction>? actions = null;
        List<IReadOnlyList<ChatSpan>>? instead = null;

        switch (state)
        {
            case ChatTakeoverState.Offer:
                lines.Add(Plain($"I can make this change if you hand me {runner}. It stops taking tickets while this conversation holds it."));
                if (ticket is not null) lines.Add(Plain($"{runner} is working {ticket}, {Minutes(minutes)} so far."));

                actions = ticket is null
                    ? [Button(rowId, ChatTakeoverAction.After, "Take over", true), Button(rowId, ChatTakeoverAction.Dismiss, "Not now")]
                    :
                    [
                        Button(rowId, ChatTakeoverAction.After, $"Take over after {ticket}", true),
                        Button(rowId, ChatTakeoverAction.Now, "Take over now"),
                        Button(rowId, ChatTakeoverAction.Dismiss, "Not now"),
                    ];
                if (hatchUrl is not null) instead = [[new ChatSpan("Take over in Hatch", Url: hatchUrl)]];
                break;

            case ChatTakeoverState.Asked:
                var after = ticket is not null && when == EfHatchRunnerTakeover.After;
                lines.Add(Plain(ticket is null
                    ? $"Waiting for {runner} to stand down"
                    : after
                        ? $"Waiting for {ticket} to finish on {runner}, {Minutes(minutes)} so far"
                        : $"Setting {ticket} aside on {runner}"));
                actions = after
                    ? [Button(rowId, ChatTakeoverAction.Now, "Take over now"), Button(rowId, ChatTakeoverAction.Cancel, "Cancel")]
                    : [Button(rowId, ChatTakeoverAction.Cancel, "Cancel")];
                break;

            case ChatTakeoverState.Held:
                var how = ticket is null
                    ? ""
                    : when == EfHatchRunnerTakeover.Now ? $" {ticket} was set aside." : $" Taken over after {ticket} finished.";
                lines.Add([new ChatSpan($"{runner} is yours.", Bold: true), new ChatSpan($" Its loop is stopped.{how}")]);
                actions = [Button(rowId, ChatTakeoverAction.GiveBack, "Give back")];
                break;

            case ChatTakeoverState.Returning:
                lines.Add([new ChatSpan($"Giving {runner} back", Italic: true)]);
                break;

            case ChatTakeoverState.Dismissed:
                lines.AddRange(Said(new("Not now.", ["This conversation carries on, reading only."])));
                break;

            default:
                lines.AddRange(Said(ending ?? Ending(runner, EfHatchRunnerTakeover.Given, null)));
                break;
        }

        return new ChatMessageContent("", null, [], [], actions, Rich: lines, InPlaceOfActions: instead);
    }

    /// <summary>
    /// How a takeover that ended says so. <paramref name="reported"/> is the body of the newest
    /// <c>returned</c> line after it was asked: what was stashed and where, <c>Given back.</c>, or the
    /// quiet-minutes line; null where the loop wrote none.
    /// </summary>
    public static ChatTakeoverEnding Ending(string runner, string? endWhy, string? reported)
    {
        if (endWhy == EfHatchRunnerTakeover.Cancelled)
            return new("Takeover cancelled.", [$"{runner} carries on with its loop."]);
        if (endWhy == EfHatchRunnerTakeover.Gone)
            return new(null, ["The runner stopped answering, so the takeover ended."]);

        var body = reported?.Trim() ?? "";
        List<string> details = [];
        if (body.Length > 0 && body != "Given back.")
            details = [.. body.Split('\n').Select(l => Shorten(l.Trim().TrimStart('-').Trim())).Where(l => l.Length > 0).Take(MaxEndingLines)];
        if (details.Count == 0) details = ["Nothing was left uncommitted."];

        return new($"{runner} is back with the board.", details);
    }

    /// <summary>The state of an open takeover, in the message's words.</summary>
    public static ChatTakeoverState StateOf(string word) => word switch
    {
        RunnerTakeovers.Held => ChatTakeoverState.Held,
        RunnerTakeovers.Returning => ChatTakeoverState.Returning,
        _ => ChatTakeoverState.Asked,
    };

    internal static string Minutes(int minutes) => $"{minutes} {(minutes == 1 ? "minute" : "minutes")}";

    private static ChatAction Button(long rowId, string verb, string label, bool primary = false) =>
        new(ChatTakeoverAction.Write(rowId, verb), label, primary);

    private static IReadOnlyList<ChatSpan> Plain(string words) => [new ChatSpan(words)];

    /// <summary>The ending as lines: the lead in bold on the first, with the first line after it.</summary>
    private static List<IReadOnlyList<ChatSpan>> Said(ChatTakeoverEnding ending)
    {
        List<IReadOnlyList<ChatSpan>> lines = [];
        var rest = ending.Lines.ToList();

        if (ending.Lead is { } lead)
        {
            var first = rest.FirstOrDefault();
            lines.Add(first is null ? [new ChatSpan(lead, Bold: true)] : [new ChatSpan(lead, Bold: true), new ChatSpan(" " + first)]);
            if (first is not null) rest.RemoveAt(0);
        }

        lines.AddRange(rest.Select(Plain));
        return lines;
    }

    private static string Shorten(string line) =>
        line.Length <= MaxEndingLineLength ? line : line[..(MaxEndingLineLength - 1)].TrimEnd() + "…";
}
