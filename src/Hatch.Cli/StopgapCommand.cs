namespace Hatch.Cli;

/// <summary>
/// Whether an issue's plan only buys time, and the issue that fixes the cause:
/// read, set and cleared.
/// </summary>
/// <remarks>
/// Open to a key, as <see cref="DangerousCommand"/> is: the mark records a
/// statement about the plan and gives the loop no power over the board - see
/// <c>IssueStopgapController</c>. A stopgap with no cause is not carried on by
/// express; a person approves the plan.
/// </remarks>
public sealed class StopgapCommand(Cli cli)
{
    public static readonly string[] StopgapUsage =
    [
        "usage: hatch stopgap AER-5 [\"what it is\" [--cause AER-6] | --cause AER-6 | --clear]",
        "",
        "  hatch stopgap AER-5                         whether it is marked, what it is, and its cause",
        "  hatch stopgap AER-5 \"what it is\"            mark the plan as a stopgap, with no cause yet",
        "  hatch stopgap AER-5 \"what it is\" --cause AER-6   ...and link the issue that fixes the cause",
        "  hatch stopgap AER-5 --cause AER-6           link a cause to a stopgap already marked",
        "  hatch stopgap AER-5 --clear                 remove the mark and the cause",
        "",
        $"  The text is at most {StopgapRequest.MaxLength} characters. The cause must stand at the stopgap's own",
        "  priority. A stopgap with no cause is not carried on by express - a person approves the plan.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, StopgapUsage);
        if (args.Length == 0) return Usage.Refuse(cli.Say, "stopgap takes an issue key", StopgapUsage);

        var key = args[0];
        string? reason = null;
        string? cause = null;
        var clear = false;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg == "--clear")
            {
                clear = true;
            }
            else if (arg == "--cause")
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    return Usage.Refuse(cli.Say, "--cause needs an issue key", StopgapUsage);
                if (cause is not null) return Usage.Refuse(cli.Say, "--cause is given once", StopgapUsage);
                cause = args[++i].Trim();
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                return Usage.Refuse(cli.Say, $"\"{arg}\" is not a stopgap option - a reason, --cause or --clear", StopgapUsage);
            }
            else
            {
                if (reason is not null) return Usage.Refuse(cli.Say, "stopgap takes one text; quote it", StopgapUsage);
                reason = arg.Trim();
                if (reason.Length == 0)
                    return Usage.Refuse(cli.Say, "stopgap needs a reason; to remove the mark say --clear", StopgapUsage);
                if (reason.Length > StopgapRequest.MaxLength)
                    return Usage.Refuse(
                        cli.Say, $"the reason is {reason.Length} characters; the limit is {StopgapRequest.MaxLength}", StopgapUsage);
            }
        }

        if (clear && (reason is not null || cause is not null))
            return Usage.Refuse(cli.Say, "--clear stands alone", StopgapUsage);

        IssueDto? issue;

        // Nothing after the key is a read, distinguished by what was said and
        // not by a value - so an empty reason is the mistake and not a silent
        // clear, the same rule `dangerous` splits on.
        if (!clear && reason is null && cause is null)
        {
            issue = await cli.Board.IssueAsync(key, ct);
        }
        else if (clear)
        {
            issue = await cli.Board.SetStopgapAsync(key, "", null, ct);
        }
        else
        {
            // A cause alone keeps the text the issue already carries.
            if (reason is null)
            {
                var current = await cli.Board.IssueAsync(key, ct);
                if (current is null)
                {
                    cli.Say.Complain($"hatch: {key} - there is nothing there");
                    return 1;
                }

                if (string.IsNullOrEmpty(current.Stopgap))
                    return Usage.Refuse(cli.Say, $"{key} is not marked a stopgap - say what it is: hatch stopgap {key} \"what it is\" --cause {cause}", StopgapUsage);

                reason = current.Stopgap;
            }

            issue = await cli.Board.SetStopgapAsync(key, reason, cause, ct);
        }

        if (issue is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        cli.Say.Line(Draw(issue) ?? "stopgap:      not marked");
        return 0;
    }

    /// <summary>
    /// The stopgap line, with its cause where one is linked or the plain
    /// statement that there is none; null where the issue is not marked.
    /// </summary>
    public static string? Draw(IssueDto issue) =>
        string.IsNullOrEmpty(issue.Stopgap) ? null
        : issue.StopgapCauseKey is { Length: > 0 } cause ? $"stopgap:      {issue.Stopgap} (cause {cause})"
        : $"stopgap:      {issue.Stopgap} (no cause issue)";
}
