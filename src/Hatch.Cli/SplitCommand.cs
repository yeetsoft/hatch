using System.Globalization;
using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// Splits an epic at its blocker: the blocked work moves to a new parked epic that waits on a question.
/// </summary>
/// <remarks>
/// The same read and write the board's Split dialog makes, and the same fields. What moves is the
/// board's rule; nothing here works it out. A key may split only where it holds a claim, and never
/// pauses an epic whole - the board refuses both and says so.
/// </remarks>
public sealed class SplitCommand(Cli cli)
{
    public static readonly string[] SplitUsage =
    [
        "usage: hatch split AER-12 (--waits-for \"question\" | --question <id>) [--title \"...\"]",
        "                         [--also <key>]... [--stays <key>]... [--plan]",
        "",
        "  hatch split AER-12 --plan                  what would move, and nothing is written",
        "  hatch split AER-12 --waits-for \"which?\"    split, and park the new epic on that question",
        "  hatch split AER-12 --question 412          ...or on a question already open",
        "",
        "  --title \"...\"    what the new epic is called",
        "  --also <key>     another blocked ticket under the epic; repeats",
        "  --stays <key>    a ticket to keep where it is; repeats",
        "",
        "  A key may split only where it holds a claim, and never parks an epic whole:",
        "  where nothing would stay, ask the question with `hatch ask`.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, SplitUsage);

        string? key = null, waitsFor = null, title = null;
        long? question = null;
        var also = new List<string>();
        var stays = new List<string>();
        var planOnly = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--plan")
            {
                planOnly = true;
                continue;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (key is not null) return Refuse($"split takes one issue key, not also {arg}");
                key = arg;
                continue;
            }

            if (arg is not ("--waits-for" or "--question" or "--title" or "--also" or "--stays"))
                return Refuse($"split has no {arg}");

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                return Refuse($"{arg} takes a value");

            var value = args[++i];
            if (string.IsNullOrWhiteSpace(value)) return Refuse($"{arg} cannot be blank");

            switch (arg)
            {
                case "--waits-for":
                    waitsFor = value;
                    break;
                case "--question":
                    if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                        return Refuse($"--question takes a question's number, not {value}");
                    question = id;
                    break;
                case "--title":
                    title = value;
                    break;
                case "--also":
                    also.Add(value);
                    break;
                default:
                    stays.Add(value);
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(key)) return Refuse("split takes an issue key");
        if (waitsFor is not null && question is not null) return Refuse("--waits-for or --question, not both");
        if (waitsFor is null && question is null && !planOnly)
            return Refuse("say what the new epic waits for: --waits-for or --question, or --plan to look first");

        var plan = await cli.Board.SplitPlanAsync(key, also, stays, ct);
        if (plan is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        if (plan.Refusal is { } refusal)
        {
            cli.Say.Complain($"hatch: {refusal}");
            return 1;
        }

        if (!plan.Whole && plan.Moves.Count == 0)
        {
            cli.Say.Complain("hatch: nothing would move - name a blocked ticket with --also");
            foreach (var stuck in plan.Stuck) cli.Say.Complain($"  {stuck.Key}  {stuck.Why}");
            return 1;
        }

        if (planOnly)
        {
            foreach (var line in Draw(plan, title, done: null)) cli.Say.Line(line);
            return 0;
        }

        // A whole plan is sent too: the board's own refusal says to ask instead.
        var result = await cli.Board.SplitAsync(
            key,
            new SplitRequest(
                [.. also], [.. stays], question, waitsFor, title, plan.Stamp, NotWaiting: null, Whole: false),
            ct);
        if (result is null)
        {
            cli.Say.Complain($"hatch: {key} - the board said nothing about the split");
            return 1;
        }

        foreach (var line in Draw(plan, title, result)) cli.Say.Line(line);
        return 0;
    }

    private int Refuse(string what) => Usage.Refuse(cli.Say, what, SplitUsage);

    /// <summary>
    /// The plan, or with <paramref name="done"/> the split it became - one drawing, so that looking first
    /// and doing it read the same. A key for the new epic exists only once it is made.
    /// </summary>
    public static IReadOnlyList<string> Draw(SplitPlanDto plan, string? title, SplitResultDto? done)
    {
        var lines = new List<string>();

        if (plan.Whole)
        {
            lines.Add($"nothing would stay on {plan.Key}, so there is nothing to split off - ask with `hatch ask {plan.Key}`");
        }
        else
        {
            var name = done?.Title ?? title?.Trim() ?? plan.Title;
            lines.Add(done is null ? $"new epic: \"{name}\"" : $"new epic: {done.NewKey}  \"{name}\"");
        }

        if (plan.Moves.Count > 0)
        {
            lines.Add($"{(done is null ? "would move" : "moved")} ({plan.Moves.Count}):");
            lines.AddRange(plan.Moves.Select(t =>
                $"  {t.Key}  {t.Type}  {t.Title}  [{t.Status}]{(t.WaitsOn is { } on ? $"  waits on {on}" : "")}"));
        }

        if (plan.Cuts.Count > 0)
        {
            lines.Add("cut in two:");
            foreach (var cut in plan.Cuts)
            {
                var second = done?.Second.FirstOrDefault(s => s.Key == cut.Key)?.NewKey;
                lines.Add(
                    $"  {cut.Key}  {cut.Title}  goes: {string.Join(", ", cut.Goes)}; stays: {string.Join(", ", cut.Stays)}"
                    + (second is null ? "" : $"  (second half {second})"));
            }
        }

        lines.Add($"{(done is null ? "would stay" : "stayed")} ({plan.Stays.Count} open, {plan.Done} done){(plan.Stays.Count > 0 ? ":" : "")}");
        lines.AddRange(plan.Stays.Select(t => $"  {t.Key}  {t.Type}  {t.Title}  [{t.Status}]"));

        if (plan.Closes is { Length: > 0 } closes) lines.Add(closes);

        lines.AddRange(plan.Elsewhere.Select(w =>
            $"{w.Key}, elsewhere, waits on {w.WaitsOn}. It will wait until this is back."));
        lines.AddRange(plan.WaitOnEpic.Select(w => $"{w.Key}  {w.Title}, waits for both halves"));

        if (plan.Hidden > 0)
        {
            lines.Add(plan.Hidden == 1
                ? "1 more ticket is under it, or waits on it, that you cannot see."
                : $"{plan.Hidden} more tickets are under it, or wait on it, that you cannot see.");
        }

        return lines;
    }
}
