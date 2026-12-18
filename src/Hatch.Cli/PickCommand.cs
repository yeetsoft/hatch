namespace Hatch.Cli;

/// <summary>
/// An issue's planning pick and coding pick: read and set.
/// </summary>
/// <remarks>
/// A key is allowed here only where the project's owner turned it on, and then
/// only to set a pick where there is none or to lower one - see
/// <c>IssuePicksController</c>. There is no clear, since a key cannot. The
/// values are judged by the server, so the rule is written in one place.
/// </remarks>
public sealed class PickCommand(Cli cli)
{
    public static readonly string[] PickUsage =
    [
        "usage: hatch pick AER-5 [--planning <model>[:<effort>]] [--coding <model>[:<effort>]]",
        "",
        "  hatch pick AER-5                          both picks, and who set them",
        "  hatch pick AER-5 --planning sonnet        the model for planning moves",
        "  hatch pick AER-5 --coding sonnet:low      the model and effort for coding moves",
        "  hatch pick AER-5 --coding :low            the effort alone",
        "",
        "  A model is haiku, sonnet or opus; an effort is low, medium, high, xhigh or max.",
        "  A key may set picks only where the project's owner turned that on, and may only set",
        "  one where there is none or lower one. A person clears a pick at the browser.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, PickUsage);
        if (args.Length == 0) return Usage.Refuse(cli.Say, "pick takes an issue key", PickUsage);

        var key = args[0];
        (string? Model, string? Effort)? planning = null;
        (string? Model, string? Effort)? coding = null;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg is not ("--planning" or "--coding"))
                return Usage.Refuse(cli.Say, $"\"{arg}\" is not a pick option - --planning or --coding", PickUsage);

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                return Usage.Refuse(cli.Say, $"{arg} needs a model, an effort after a colon, or both", PickUsage);
            if ((arg == "--planning" ? planning : coding) is not null)
                return Usage.Refuse(cli.Say, $"{arg} is given once", PickUsage);

            if (Parse(args[++i]) is not { } value)
                return Usage.Refuse(cli.Say, $"{arg} takes <model>, <model>:<effort> or :<effort> - not \"{args[i]}\"", PickUsage);

            if (arg == "--planning") planning = value;
            else coding = value;
        }

        var reading = planning is null && coding is null;
        var issue = reading
            ? await cli.Board.IssueAsync(key, ct)
            : await cli.Board.SetPicksAsync(
                key, new IssuePicksRequest(planning?.Model, planning?.Effort, coding?.Model, coding?.Effort), ct);

        if (issue is null)
        {
            cli.Say.Complain($"hatch: {key} - there is nothing there");
            return 1;
        }

        var (planningLine, codingLine) = Draw(issue);
        cli.Say.Line(planningLine ?? "planning pick:  none");
        cli.Say.Line(codingLine ?? "coding pick:    none");
        return 0;
    }

    /// <summary>
    /// <c>&lt;model&gt;[:&lt;effort&gt;]</c> as the two fields, a part not named
    /// being null. Null where the value, or a part after a colon, is empty.
    /// </summary>
    private static (string? Model, string? Effort)? Parse(string value)
    {
        var colon = value.IndexOf(':');
        var model = (colon < 0 ? value : value[..colon]).Trim();
        var effort = colon < 0 ? null : value[(colon + 1)..].Trim();

        if (effort is { Length: 0 }) return null;
        if (model.Length == 0 && effort is null) return null;
        return (model.Length == 0 ? null : model, effort);
    }

    /// <summary>The two pick lines, each null where that side holds neither a model nor an effort.</summary>
    public static (string? Planning, string? Coding) Draw(IssueDto issue) =>
        (Side("planning pick:  ", issue.PlanningModel, issue.PlanningEffort, issue.PlanningPickBy),
         Side("coding pick:    ", issue.CodingModel, issue.CodingEffort, issue.CodingPickBy));

    private static string? Side(string label, string? model, string? effort, string? by)
    {
        var parts = new[] { model, effort is { Length: > 0 } ? $"{effort} effort" : null }
            .Where(part => !string.IsNullOrEmpty(part));
        var set = string.Join(", ", parts);
        if (set.Length == 0) return null;
        return by is { Length: > 0 } ? $"{label}{set} (set by {by})" : $"{label}{set}";
    }
}
