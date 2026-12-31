namespace Hatch.Cli;

/// <summary>
/// One run's <c>Nightly run failed</c> annotations, turned into the project's one bug a name - keeping it
/// open as later runs keep failing the same way, never reopening one the operator closed. Driven by
/// <see cref="SecondTrySweep"/>, which reads a run's marks once for both halves.
/// </summary>
public static class NightlyRunBugs
{
    /// <summary>The characters that end a message's first line - the same ones <see cref="SecondTrySweep.Cases"/> ends a name on.</summary>
    private static readonly char[] LineBreaks = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

    /// <summary>The most characters a run's name keeps, cut rather than dropped - it only ever names a title and a search.</summary>
    public const int MaxName = 200;

    /// <summary>The most characters the rest of a message keeps, on a filed bug's Specification and on a comment alike.</summary>
    public const int MaxBody = 4000;

    /// <summary>One name a message gives, and the rest of what it said.</summary>
    public sealed record Case(string Name, string Rest);

    /// <summary>
    /// The cases the messages name: the first line, trimmed and cut to <see cref="MaxName"/>, is the run's
    /// name, and the rest is what failed. An empty name is skipped, and a name counts once in a run.
    /// </summary>
    public static IReadOnlyList<Case> Cases(IEnumerable<string> messages)
    {
        var cases = new List<Case>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in messages)
        {
            // The board strips NULs before it trims, so a name of nothing else is empty to it.
            var message = raw.Replace("\0", "");

            var end = message.IndexOfAny(LineBreaks);
            var name = (end < 0 ? message : message[..end]).Trim();
            if (name.Length == 0) continue;
            if (name.Length > MaxName) name = name[..MaxName];
            if (!seen.Add(name)) continue;

            var rest = "";
            if (end >= 0)
            {
                var skip = message[end] == '\r' && end + 1 < message.Length && message[end + 1] == '\n' ? 2 : 1;
                rest = message[(end + skip)..];
            }

            cases.Add(new Case(name, rest));
        }

        return cases;
    }

    /// <summary>The title the board's bug for <paramref name="name"/> carries.</summary>
    public static string TitleFor(string name) => $"Nightly run failing: {name}";

    /// <summary>
    /// One finished run's own look: finds or files the bug for each name its <c>Nightly run failed</c>
    /// messages carry. Left to the caller: reading the run's marks, and marking the run done once this
    /// returns without throwing.
    /// </summary>
    public static async Task LookAsync(
        Runtime runtime, int projectId, FinishedRun run, IReadOnlyList<string> messages, CancellationToken ct)
    {
        foreach (var @case in Cases(messages))
        {
            ct.ThrowIfCancellationRequested();
            await OneAsync(runtime, projectId, run, @case, ct);
        }
    }

    private static async Task OneAsync(Runtime runtime, int projectId, FinishedRun run, Case @case, CancellationToken ct)
    {
        var title = TitleFor(@case.Name);
        var bugs = await runtime.QuietBoard.BugsTitledAsync(projectId, title, ct);
        var named = bugs.Where(b => b.Title == title).ToList();

        // An open one wins over a closed one; among several closed, the one closed last.
        var chosen = named.FirstOrDefault(b => b.ClosedAt is null)
            ?? named.Where(b => b.ClosedAt is not null).OrderByDescending(b => b.ClosedAt!.Value).FirstOrDefault();

        var body = $"Run: {run.Url}\n\n{Cut(@case.Rest, MaxBody)}";

        if (chosen is null)
        {
            await FileAsync(runtime, projectId, @case, body, ct);
            return;
        }

        if (chosen.ClosedAt is { } closedAt)
        {
            // A run from before the bug closed files nothing; a later one is a new failure.
            if (run.RanAt <= closedAt) return;

            await FileAsync(runtime, projectId, @case, body, ct);
            return;
        }

        if (await HoldsLinkAsync(runtime, chosen.Key, run.Url, ct)) return;

        await runtime.QuietBoard.CommentAsync(chosen.Key, body, ct);
        runtime.Say.Line($"hatch: {chosen.Key} has another failed run - {@case.Name}");
    }

    private static async Task FileAsync(Runtime runtime, int projectId, Case @case, string body, CancellationToken ct)
    {
        // The board refuses any level a key names, priority included, so none is sent: no priority reads as normal.
        var created = await runtime.QuietBoard.CreateIssueAsync(
            new IssueCreateRequest(
                projectId, "bug", TitleFor(@case.Name), null, null, null, null,
                Specification: body),
            ct);
        if (created is null) return;

        runtime.Say.Line($"hatch: {created.Key} filed - nightly run {@case.Name} failed");
    }

    /// <summary>
    /// Whether <paramref name="key"/>'s Specification or a comment already names <paramref name="url"/> - the
    /// next character after it, where it appears, is never a letter or a digit, so <c>/runs/12</c> is not
    /// held by a mention of <c>/runs/123</c>.
    /// </summary>
    private static async Task<bool> HoldsLinkAsync(Runtime runtime, string key, string url, CancellationToken ct)
    {
        var issue = await runtime.QuietBoard.IssueAsync(key, ct);
        if (issue is not null && Holds(issue.Specification, url)) return true;

        var comments = await runtime.QuietBoard.CommentsAsync(key, ct);
        return comments.Any(c => Holds(c.Body, url));
    }

    private static bool Holds(string text, string url)
    {
        for (var at = text.IndexOf(url, StringComparison.Ordinal); at >= 0; at = text.IndexOf(url, at + 1, StringComparison.Ordinal))
        {
            var after = at + url.Length;
            if (after >= text.Length || !char.IsLetterOrDigit(text[after])) return true;
        }

        return false;
    }

    /// <summary>The text cut to <paramref name="max"/> characters, never between the halves of a surrogate pair.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        return char.IsHighSurrogate(text[max - 1]) ? text[..(max - 1)] : text[..max];
    }
}
