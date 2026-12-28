using System.Globalization;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>One stuck ticket as the flow message lists it.</summary>
/// <param name="Key">The ticket's display key.</param>
/// <param name="Title">Its title, or null where the board could not read one.</param>
/// <param name="Reason">The goose's sentence for why it cannot move.</param>
/// <param name="Stuck">How long it has been stuck.</param>
public sealed record FlowStuck(string Key, string? Title, string Reason, TimeSpan Stuck);

/// <summary>
/// What a room's flow report says: how fast work shipped in the last period and over the last seven days,
/// and which tickets cannot move without a person. Pure, like <see cref="ReportMessage"/>: everything is
/// handed in, so there is no database call and no clock.
/// </summary>
/// <remarks>
/// The content holds no Slack syntax: <see cref="SlackChatProvider"/> escapes when it sends, so a title is
/// put in as text and never read as a mention or a link.
/// </remarks>
public static class FlowMessage
{
    /// <summary>The id of the button that opens the cumulative flow. A press of it is acknowledged and ignored.</summary>
    public const string OpenId = "hatch.flow.open";

    /// <summary>The words on the button, and on the link that stands in for it where there are no buttons.</summary>
    public const string OpenLabel = "Open the cumulative flow";

    /// <summary>The most stuck tickets listed before the message says how many more.</summary>
    public const int MostListed = 10;

    /// <summary>The line said where the goose's stuck bound is zero.</summary>
    public const string GooseOff = "The goose is not counting stuck tickets.";

    /// <summary>The line said where nothing is stuck.</summary>
    public const string NothingStuck = "Nothing is stuck.";

    /// <summary>
    /// The message. <paramref name="stuck"/> is null where the goose is not counting, and otherwise the
    /// tickets past its bound, longest stuck first.
    /// </summary>
    /// <param name="projects">The projects the room carries; at least one.</param>
    /// <param name="everyHours">The period the last count is of, and the bucket the mean is per.</param>
    /// <param name="end">Where the period ends.</param>
    /// <param name="zone">The zone the title's times are read in.</param>
    /// <param name="velocity">The velocity read for the room's projects, over the last seven days, in buckets of <paramref name="everyHours"/>.</param>
    /// <param name="flowUrl">Where the cumulative flow opens, or null where Hatch has no address to give.</param>
    public static ChatMessageContent Compose(
        IReadOnlyList<ReportMessage.Project> projects, int everyHours, DateTimeOffset end, TimeZoneInfo zone,
        VelocityDto velocity, IReadOnlyList<FlowStuck>? stuck, string? flowUrl)
    {
        var title = $"Flow · {ReportMessage.NamesOf(projects)} · {Period(end - TimeSpan.FromHours(everyHours), end, zone)}";

        IReadOnlyList<ChatLink> links = flowUrl is null ? [] : [new ChatLink(OpenLabel, flowUrl)];
        IReadOnlyList<ChatAction>? actions = flowUrl is null ? null : [new ChatAction(OpenId, OpenLabel, Primary: true, Url: flowUrl)];

        var span = Span(everyHours);
        var last = velocity.Buckets.Count == 0 ? (Increments: 0, Epics: 0) : (velocity.Buckets[^1].Increments, velocity.Buckets[^1].Epics);
        var head = new List<string>
        {
            VelocityLine("Increments", last.Increments, velocity.MeanPerBucket.Increments, span),
            VelocityLine("Epics", last.Epics, velocity.MeanPerBucket.Epics, span),
        };

        ChatMessageContent Build(int shown)
        {
            var lines = new List<string>(head);
            if (stuck is null)
            {
                lines.Add(GooseOff);
            }
            else if (stuck.Count == 0)
            {
                lines.Add(NothingStuck);
            }
            else
            {
                lines.Add($"Cannot move without a person: {stuck.Count}");
                lines.AddRange(stuck.Take(shown).Select(Line));
                if (stuck.Count > shown) lines.Add($"and {stuck.Count - shown} more");
            }

            return new ChatMessageContent(title, null, lines, links, actions);
        }

        // Ten at most. Past the bound the stuck lines give way from the last: the title, the two
        // velocity lines and the count are what the message is for, and stay.
        var shown = Math.Min(MostListed, stuck?.Count ?? 0);
        var content = Build(shown);
        while (!Fits(content) && shown > 0) content = Build(--shown);

        return content;
    }

    /// <summary>
    /// The period in the zone's clock: <c>09:00 – 13:00</c>, or with the day at each end where the two
    /// differ, <c>Sun 20 Dec 22:00 – Mon 21 Dec 02:00</c>.
    /// </summary>
    internal static string Period(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone)
    {
        var (a, b) = (TimeZoneInfo.ConvertTime(from, zone), TimeZoneInfo.ConvertTime(to, zone));
        var format = a.Date == b.Date ? "HH:mm" : "ddd d MMM HH:mm";

        return $"{a.ToString(format, CultureInfo.InvariantCulture)} – {b.ToString(format, CultureInfo.InvariantCulture)}";
    }

    /// <summary>The period in words: "hour", "4 hours", "a day".</summary>
    private static string Span(int everyHours) => everyHours switch
    {
        1 => "hour",
        24 => "a day",
        _ => $"{everyHours} hours",
    };

    private static string VelocityLine(string what, int last, double mean, string span)
    {
        // A "per" reads before "hour" and "4 hours", and "per a day" does not read: "a day" stands alone.
        var per = span == "a day" ? span : $"per {span}";
        var inLast = span == "a day" ? "in the last day" : $"in the last {span}";

        return $"{what} shipped: {Count(last)} {inLast} · {Mean(mean)} {per} over the last 7 days";
    }

    private static string Count(int n) => n == 0 ? "none" : n.ToString(CultureInfo.InvariantCulture);

    /// <summary>One decimal, and "none" only where nothing shipped: a mean of a twentieth still reads 0.0.</summary>
    private static string Mean(double mean) => mean == 0 ? "none" : mean.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Line(FlowStuck row) =>
        $"• {row.Key} {(string.IsNullOrWhiteSpace(row.Title) ? "" : row.Title.Trim() + " ")}· {row.Reason} · {Elapsed(row.Stuck)}";

    /// <summary>"3h 10m", or "5m" under an hour: the goose's own wording of a span.</summary>
    internal static string Elapsed(TimeSpan span)
    {
        var hours = (int)span.TotalHours;

        return hours > 0 ? $"{hours}h {span.Minutes}m" : $"{span.Minutes}m";
    }

    /// <summary>Whether the text the provider would write for the whole message is within what a block holds.</summary>
    private static bool Fits(ChatMessageContent content) =>
        SlackChatProvider.Format(content, int.MaxValue).Length <= SlackChatProvider.MaxBlockTextLength;
}
