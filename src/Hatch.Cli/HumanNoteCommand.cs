using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// A ticket's note on its human work - what to do, about how many minutes, and what it is done with: read, set
/// and cleared.
/// </summary>
/// <remarks>
/// Open to a key, as <see cref="StopgapCommand"/> is: the note is information and gives the loop no power over
/// the board, and it changes nothing about who works the ticket - see <c>IssueHumanNoteController</c>. The route
/// replaces the whole note, so the flags given are laid over the note the ticket holds and the whole is sent.
/// </remarks>
public sealed class HumanNoteCommand(Cli cli)
{
    public static readonly string[] HumanNoteUsage =
    [
        "usage: hatch human-note AER-5 [--do \"...\"] [--minutes N] [--with \"...\"] | --clear",
        "",
        "  hatch human-note AER-5                      read its note",
        "  hatch human-note AER-5 --do \"Write to the landlord asking for leave.\" --minutes 20",
        "                                              set the parts named; the rest are kept",
        "  hatch human-note AER-5 --with \"\"            a part given as \"\" is emptied",
        "  hatch human-note AER-5 --clear              remove the whole note",
        "",
        $"  --do is what to do, one or two sentences, at most {HumanNoteDto.MaxDo} characters.",
        $"  --minutes is a whole number from {HumanNoteDto.MinMinutes} to {HumanNoteDto.MaxMinutes}.",
        $"  --with is at most {HumanNoteDto.MaxWith} characters: tickets of one project with the same words are one",
        "  item on the waiting list, done in one sitting.",
        "  A note is information only: it changes nothing about who works the ticket.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, HumanNoteUsage);
        if (args.Length == 0) return Usage.Refuse(cli.Say, "human-note takes an issue key", HumanNoteUsage);

        var key = args[0];
        string? doing = null;
        string? with = null;
        string? minutesText = null;
        var clear = false;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg == "--clear")
            {
                clear = true;
            }
            else if (arg is "--do" or "--minutes" or "--with")
            {
                if (i + 1 >= args.Length || (args[i + 1].StartsWith("--", StringComparison.Ordinal) && args[i + 1].Length > 2))
                    return Usage.Refuse(cli.Say, $"{arg} needs a value; say \"\" to empty it", HumanNoteUsage);

                var value = args[++i];
                if (arg == "--do")
                {
                    if (doing is not null) return Usage.Refuse(cli.Say, "--do is given once", HumanNoteUsage);
                    doing = value;
                }
                else if (arg == "--with")
                {
                    if (with is not null) return Usage.Refuse(cli.Say, "--with is given once", HumanNoteUsage);
                    with = value;
                }
                else
                {
                    if (minutesText is not null) return Usage.Refuse(cli.Say, "--minutes is given once", HumanNoteUsage);
                    minutesText = value;
                }
            }
            else
            {
                return Usage.Refuse(cli.Say, $"\"{arg}\" is not a human-note option - --do, --minutes, --with or --clear", HumanNoteUsage);
            }
        }

        var given = doing is not null || with is not null || minutesText is not null;
        if (clear && given) return Usage.Refuse(cli.Say, "--clear stands alone", HumanNoteUsage);

        int? minutes = null;
        if (minutesText is { Length: > 0 })
        {
            if (!int.TryParse(minutesText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                return Usage.Refuse(cli.Say, $"--minutes is a whole number, not \"{minutesText}\"", HumanNoteUsage);
            minutes = parsed;
        }

        IssueDto? issue;
        if (!clear && !given)
        {
            issue = await cli.Board.IssueAsync(key, ct);
        }
        else if (clear)
        {
            issue = await cli.Board.SetHumanNoteAsync(key, new HumanNoteDto(null, null, null), ct);
        }
        else
        {
            var current = await cli.Board.IssueAsync(key, ct);
            if (current is null)
            {
                cli.Say.Complain($"hatch: {key} - there is nothing there");
                return 1;
            }

            // The route replaces the whole note, so what was not named is carried over from what the ticket holds.
            var own = current.HumanNote;
            issue = await cli.Board.SetHumanNoteAsync(
                key,
                new HumanNoteDto(
                    doing ?? own?.Do,
                    minutesText is null ? own?.Minutes : minutes,
                    with ?? own?.With),
                ct);
        }

        if (issue is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        cli.Say.Lines(Draw(issue.HumanNote));
        return 0;
    }

    /// <summary>The note's lines, or the plain statement that there is none.</summary>
    public static IReadOnlyList<string> Draw(HumanNoteDto? note) =>
        note is null
            ? ["human note:   none"]
            :
            [
                $"human note:   {note.Do ?? "(nobody has written what to do)"}",
                $"  minutes:    {(note.Minutes is { } m ? m.ToString(CultureInfo.InvariantCulture) : "not said")}",
                $"  done with:  {note.With ?? "nothing else"}",
            ];
}
