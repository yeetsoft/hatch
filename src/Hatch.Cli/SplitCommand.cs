using System.Globalization;
using System.Net;
using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// Splits an epic at its blocker: the blocked work moves to a new parked epic that waits on a question. With
/// <c>--keep</c> and <c>--park</c> it cuts one ticket with nothing under it in two instead.
/// </summary>
/// <remarks>
/// The same read and write the board's Split dialog makes, and the same fields. What moves is the
/// board's rule; nothing here works it out. A key may split only where it holds a claim, and never
/// pauses an epic whole - the board refuses both and says so. A cut reads the plan first and sends its stamp, and
/// it is never sent twice: texts written against a ticket that has since changed are not tried again.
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
        "",
        "Or say the ticket was sent here to be split and should not be:",
        "",
        "  hatch split AER-12 --not-alone \"why\"       it is one change; the mark is cleared and the reason written",
        "",
        "Cut one ticket with nothing under it in two:",
        "",
        "  hatch split AER-12 --plan                  its criteria, numbered, and what would move",
        "  hatch split AER-12 (--waits-for \"question\" | --question <id>)",
        "                     --keep 1,2,3 --keep-file keep.md",
        "                     --park 4,5 --park-file park.md --park-title \"...\"",
        "                     --alone \"why what stays is worth landing\"",
        "                     [--keep-title \"...\"] [--left-on-branch \"...\"] [--needs-kept <key>]...",
        "",
        "  --keep, --park       criteria by number, such as 1-3,5",
        "  --keep-file, --park-file",
        "                       that side's whole Specification, its criteria under",
        "                       `## Acceptance criteria`; one of the two may be - for standard input",
        "  --park-title \"...\"   what the parked half is called",
        "  --keep-title \"...\"   a new title for this ticket",
        "  --alone \"...\"        one sentence on why what stays is worth landing on its own",
        "  --left-on-branch \"...\"  code on this branch that belongs to the parked half",
        "  --needs-kept <key>   a ticket that needs only the half that stays; repeats",
    ];

    /// <summary>The highest criterion number a range may name.</summary>
    private const int MaxCriterion = 999;

    /// <summary>The flags that make a split a cut.</summary>
    private static readonly string[] CutFlags =
    [
        "--keep", "--keep-file", "--keep-title", "--park", "--park-file", "--park-title", "--alone",
        "--left-on-branch", "--needs-kept",
    ];

    /// <summary>A cut as the command line gave it: the numbers, and where each side's Specification is read from.</summary>
    private sealed class CutLine
    {
        public int[]? Keep, Park;
        public string? KeepFile, KeepTitle, ParkFile, ParkTitle, Alone, LeftOnBranch;
        public readonly List<string> NeedsKept = [];
        public bool Asked;
    }

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, SplitUsage);

        string? key = null, waitsFor = null, title = null, notAlone = null;
        long? question = null;
        var also = new List<string>();
        var stays = new List<string>();
        var planOnly = false;
        var cut = new CutLine();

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

            var cutFlag = CutFlags.Contains(arg);
            if (!cutFlag && arg is not ("--waits-for" or "--question" or "--title" or "--also" or "--stays" or "--not-alone"))
                return Refuse($"split has no {arg}");

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                return Refuse($"{arg} takes a value");

            var value = args[++i];
            if (string.IsNullOrWhiteSpace(value)) return Refuse($"{arg} cannot be blank");
            cut.Asked |= cutFlag;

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
                case "--not-alone":
                    notAlone = value;
                    break;
                case "--title":
                    title = value;
                    break;
                case "--also":
                    also.Add(value);
                    break;
                case "--keep":
                    if (!TryNumbers(value, out cut.Keep)) return Refuse(BadRange(arg, value));
                    break;
                case "--park":
                    if (!TryNumbers(value, out cut.Park)) return Refuse(BadRange(arg, value));
                    break;
                case "--keep-file":
                    cut.KeepFile = value;
                    break;
                case "--park-file":
                    cut.ParkFile = value;
                    break;
                case "--keep-title":
                    cut.KeepTitle = value;
                    break;
                case "--park-title":
                    cut.ParkTitle = value;
                    break;
                case "--alone":
                    cut.Alone = value;
                    break;
                case "--left-on-branch":
                    cut.LeftOnBranch = value;
                    break;
                case "--needs-kept":
                    cut.NeedsKept.Add(value);
                    break;
                default:
                    stays.Add(value);
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(key)) return Refuse("split takes an issue key");

        if (notAlone is not null)
        {
            var with = new[]
            {
                ("--plan", planOnly), ("--waits-for", waitsFor is not null), ("--question", question is not null),
                ("--title", title is not null), ("--also", also.Count > 0), ("--stays", stays.Count > 0),
                ("a cut", cut.Asked),
            }.Where(f => f.Item2).Select(f => f.Item1).ToList();
            if (with.Count > 0)
                return Refuse($"--not-alone says the ticket will not be split, so it takes no {string.Join(", ", with)}");

            return await DeclineAsync(key, notAlone, ct);
        }

        if (waitsFor is not null && question is not null) return Refuse("--waits-for or --question, not both");
        if ((cut.Keep is null) != (cut.Park is null)) return Refuse("a cut takes --keep and --park together");
        if (cut.KeepFile == "-" && cut.ParkFile == "-")
            return Refuse("only one of --keep-file and --park-file can be - for standard input");

        if (cut.Asked && !planOnly)
        {
            var missing = new (string Flag, bool Given)[]
            {
                ("--keep", cut.Keep is not null), ("--park", cut.Park is not null),
                ("--keep-file", cut.KeepFile is not null), ("--park-file", cut.ParkFile is not null),
                ("--park-title", cut.ParkTitle is not null), ("--alone", cut.Alone is not null),
                ("--waits-for or --question", waitsFor is not null || question is not null),
            }.Where(f => !f.Given).Select(f => f.Flag).ToList();
            if (missing.Count > 0) return Refuse($"a cut also needs {string.Join(", ", missing)}");
        }

        if (waitsFor is null && question is null && !planOnly)
            return Refuse("say what the new epic waits for: --waits-for or --question, or --plan to look first");

        // Both texts are read before the board is asked anything, so a wrong path costs no call.
        string keepText = "", parkText = "";
        if (cut.Asked && !planOnly)
        {
            if (await ReadTextAsync(cut.KeepFile!, ct) is not { } kept) return 1;
            if (await ReadTextAsync(cut.ParkFile!, ct) is not { } parked) return 1;
            (keepText, parkText) = (kept, parked);
        }

        var plan = await cli.Board.SplitPlanAsync(key, also, stays, ct, cut.Asked, cut.NeedsKept);
        if (plan is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        // A ticket with nothing under it is looked at as the cut it would take, not as one that moves whole.
        var cutting = cut.Asked;
        if (!cutting && planOnly && plan.Criteria is not null)
        {
            plan = await cli.Board.SplitPlanAsync(key, also, stays, ct, cut: true) ?? plan;
            cutting = true;
        }

        if (plan.Refusal is { } refusal)
        {
            cli.Say.Complain($"hatch: {refusal}");
            return 1;
        }

        if (cutting)
        {
            // A board from before the cut ignores `cut`, and would move the whole ticket instead.
            if (plan.NewHalf is null)
            {
                cli.Say.Complain("hatch: this Hatch cannot cut a ticket in two - nothing was written");
                return 1;
            }

            if (planOnly)
            {
                foreach (var line in DrawCut(plan, key)) cli.Say.Line(line);
                return 0;
            }

            var request = new SplitRequest(
                [.. also], [.. stays], question, waitsFor, title, plan.Stamp, NotWaiting: null, Whole: false,
                Cut: new SplitCutRequest(
                    new SplitHalfRequest(cut.KeepTitle, keepText, cut.Keep),
                    new SplitHalfRequest(cut.ParkTitle, parkText, cut.Park),
                    cut.Alone, cut.LeftOnBranch, [.. cut.NeedsKept]));
            return await CutAsync(key, request, ct);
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

    /// <summary>
    /// A session sent to split a marked ticket says it will not, and why. The board clears the mark, writes the
    /// reason on the ticket and answers in its own sentence where the key holds no claim on it.
    /// </summary>
    private async Task<int> DeclineAsync(string key, string reason, CancellationToken ct)
    {
        try
        {
            await cli.Board.DeclineSplitAsync(key, reason, ct);
        }
        catch (HatchException e)
        {
            cli.Say.Complain(e.Message);
            return 1;
        }

        cli.Say.Line($"{key}: declined to split it");
        cli.Say.Line($"  {reason.Trim()}");
        return 0;
    }

    private int Refuse(string what) => Usage.Refuse(cli.Say, what, SplitUsage);

    private static string BadRange(string flag, string value) =>
        $"{flag} takes criteria by number, such as 1-3,5 (1 to {MaxCriterion}), not {value}";

    /// <summary><c>1-3,5</c> as the numbers it names, each once.</summary>
    private static bool TryNumbers(string value, out int[]? numbers)
    {
        numbers = null;
        var named = new List<int>();
        foreach (var part in value.Split(','))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !TryNumber(ends[0], out var from) || !TryNumber(ends[^1], out var to) || from > to)
                return false;

            for (var n = from; n <= to; n++) named.Add(n);
        }

        numbers = [.. named.Distinct()];
        return true;

        static bool TryNumber(string text, out int number) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number)
            && number is >= 1 and <= MaxCriterion;
    }

    /// <summary>A file, or standard input for <c>-</c>; null where it could not be read, which is said.</summary>
    private async Task<string?> ReadTextAsync(string path, CancellationToken ct)
    {
        try
        {
            return path == "-" ? cli.In.ReadAll() : await File.ReadAllTextAsync(path, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            cli.Say.Complain($"hatch: {path} could not be read - {e.Message}");
            return null;
        }
    }

    private async Task<int> CutAsync(string key, SplitRequest request, CancellationToken ct)
    {
        SplitResultDto? result;
        try
        {
            result = await cli.Board.SplitAsync(key, request, ct);
        }
        catch (HatchException e) when (e.Status == HttpStatusCode.Conflict)
        {
            cli.Say.Complain(e.Message);
            cli.Say.Complain($"hatch: nothing was written - read it again with `hatch split {key} --plan`");
            return 1;
        }

        if (result is null)
        {
            cli.Say.Complain($"hatch: {key} - the board said nothing about the cut");
            return 1;
        }

        // The asked key, not the result's: that one is the split ticket, which may be the epic above.
        try
        {
            var comment = (await cli.Board.CommentsAsync(key, ct))
                .Where(c => c.Body.StartsWith("Split at: ", StringComparison.Ordinal))
                .MaxBy(c => c.Id);
            var issue = await cli.Board.IssueAsync(key, ct);
            if (comment is not null && issue is not null)
            {
                cli.Say.Lines(comment.Body.ReplaceLineEndings("\n").Split('\n'));
                cli.Say.Line("");
                cli.Say.Line($"{key}'s Specification now reads as follows. Work from it.");
                cli.Say.Line("");
                cli.Say.Lines(issue.Specification.ReplaceLineEndings("\n").Split('\n'));
                return 0;
            }
        }
        catch (HatchException e)
        {
            cli.Say.Complain(e.Message);
        }

        cli.Say.Line($"{key} was cut - read what it keeps with `hatch show {key}`");
        return 0;
    }

    /// <summary>The plan of a cut: the criteria with their numbers, where the new half goes and what goes with it.</summary>
    public static IReadOnlyList<string> DrawCut(SplitPlanDto plan, string key)
    {
        var lines = new List<string> { $"criteria of {key}:" };
        foreach (var criterion in plan.Criteria ?? [])
        {
            var number = criterion.Number.ToString(CultureInfo.InvariantCulture);
            var indent = new string(' ', number.Length + 4);
            var text = criterion.Text.ReplaceLineEndings("\n").Split('\n');
            lines.Add($"  {number}  {text[0]}");
            lines.AddRange(text.Skip(1).Select(line => line.Length == 0 ? "" : indent + line));
        }

        if (plan.AlsoSaid is { Count: > 0 } also)
        {
            lines.Add("also said beside the list:");
            foreach (var paragraph in also)
                lines.AddRange(paragraph.ReplaceLineEndings("\n").Split('\n').Select(line => line.Length == 0 ? "" : "  " + line));
        }

        if (plan.NewHalf is { } half)
        {
            var where = half.Kind switch
            {
                "ticket" => "a ticket of its own, parked",
                "epic" => "under a new parked epic",
                _ => "under a new parked parent",
            };
            lines.Add($"new half: {where}, in \"{half.Status}\"");
        }

        if (plan.Moves.Count > 0)
        {
            lines.Add($"would move with it ({plan.Moves.Count}):");
            lines.AddRange(plan.Moves.Select(MovedLine));
        }

        if (plan.Cuts.Count > 0)
        {
            lines.Add("cut in two:");
            lines.AddRange(plan.Cuts.Select(c => CutLineOf(c, null)));
        }

        lines.AddRange(plan.Elsewhere.Select(w => string.Equals(w.WaitsOn, key, StringComparison.OrdinalIgnoreCase)
            ? $"{w.Key}, elsewhere, waits on {w.WaitsOn}. It will wait for both halves."
            : $"{w.Key}, elsewhere, waits on {w.WaitsOn}. It will wait until this is back."));
        lines.AddRange(plan.WaitOnEpic.Select(WaitOnEpicLine));
        if (plan.Hidden > 0) lines.Add(HiddenLine(plan.Hidden));

        if (plan.Moves.Count > 0 || plan.Elsewhere.Count > 0 || plan.WaitOnEpic.Count > 0)
            lines.Add("a ticket that needs only the half that stays: --needs-kept <key>");

        return lines;
    }

    private static string MovedLine(SplitTicketDto t) =>
        $"  {t.Key}  {t.Type}  {t.Title}  [{t.Status}]{(t.WaitsOn is { } on ? $"  waits on {on}" : "")}";

    private static string CutLineOf(SplitCutDto cut, string? second) =>
        $"  {cut.Key}  {cut.Title}  goes: {string.Join(", ", cut.Goes)}; stays: {string.Join(", ", cut.Stays)}"
        + (second is null ? "" : $"  (second half {second})");

    private static string WaitOnEpicLine(SplitWaiterDto w) => $"{w.Key}  {w.Title}, waits for both halves";

    private static string HiddenLine(int hidden) => hidden == 1
        ? "1 more ticket is under it, or waits on it, that you cannot see."
        : $"{hidden} more tickets are under it, or wait on it, that you cannot see.";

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
            lines.AddRange(plan.Moves.Select(MovedLine));
        }

        if (plan.Cuts.Count > 0)
        {
            lines.Add("cut in two:");
            lines.AddRange(plan.Cuts.Select(c =>
                CutLineOf(c, done?.Second.FirstOrDefault(s => s.Key == c.Key)?.NewKey)));
        }

        lines.Add($"{(done is null ? "would stay" : "stayed")} ({plan.Stays.Count} open, {plan.Done} done){(plan.Stays.Count > 0 ? ":" : "")}");
        lines.AddRange(plan.Stays.Select(t => $"  {t.Key}  {t.Type}  {t.Title}  [{t.Status}]"));

        if (plan.Closes is { Length: > 0 } closes) lines.Add(closes);

        lines.AddRange(plan.Elsewhere.Select(w =>
            $"{w.Key}, elsewhere, waits on {w.WaitsOn}. It will wait until this is back."));
        lines.AddRange(plan.WaitOnEpic.Select(WaitOnEpicLine));

        if (plan.Hidden > 0) lines.Add(HiddenLine(plan.Hidden));

        return lines;
    }
}
