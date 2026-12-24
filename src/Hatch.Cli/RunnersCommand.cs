using System.Globalization;

namespace Hatch.Cli;

/// <summary>
/// Every runner that has spoken to this Hatch lately, most recently heard from
/// first - the terminal's own reading of <c>GET /api/runners</c>.
/// </summary>
/// <remarks>
/// Nothing here re-litigates the endpoint: the ordering and the drop horizon
/// are its own (<c>src/Hatch.Api/Modules/Hatch/RunnersController.cs</c>). The
/// state word is this command's own, computed off the same facts
/// <c>runnerActivity</c> reads (<c>apps/hatch/src/lib/runners.ts</c>),
/// translated to the DTO's own field names.
/// </remarks>
public sealed class RunnersCommand(Cli cli)
{
    public static readonly string[] RunnersUsage =
    [
        "usage: hatch runners [--json]",
        "       hatch runners refuse [<model>...]",
        "       hatch runners refuse --lift <model>...",
        "",
        "  One line per runner that has spoken to this Hatch lately, most recently",
        "  heard from first: its name, what it is doing, the ticket it holds (or",
        "  none), and how long ago it last heartbeat. A row closes with the projects",
        "  it is bound to, the projects it drives (the ones it is the elected",
        "  driver for), the models it advertises and, where it refuses",
        "  any, the models it refuses and, where it is marked to take work first,",
        "  the word preferred. A runner whose loop is not beating but whose key",
        "  has called the board within its gone bound is listed too, its state",
        "  `loop not beating`, with when the loop last beat and when the key last",
        "  called; a revoked key, or one silent past the bound, is not. The row is",
        "  followed by one indented line per live session",
        "  beneath it: where, agent, OS, state. A runner's current failures follow",
        "  as `failing` lines. A caller with nothing to see prints one sentence",
        "  saying so.",
        "",
        "  --json           the endpoint's own answer, and nothing else",
        "",
        "  hatch runners refuse               the calling key's own runner's refused models, one per line",
        "  hatch runners refuse <model>...     add each to the list",
        "  hatch runners refuse --lift <model>...  take each off the list",
        "",
        "  The runner is always the calling key's own name - there is no flag for it.",
        "  Each model is its own argument; a comma inside one is refused the way",
        "  config --models refuses it.",
    ];

    public const string EmptyWords = "No runner this caller can see has spoken to this Hatch lately.";

    public const string RefusesNone = "This runner refuses no model.";

    /// <summary>The wording mirrors <see cref="LoopKey.Refusal"/>: a refusal is a key's to hold, never a flag's.</summary>
    public const string KeylessRefusal = "hatch: a refusal is a key's - run `hatch config` to create one.";

    public const string NotAKeyRefusal = "hatch: a refusal is a key's - this call is not a key's.";

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, RunnersUsage);
        if (args is ["refuse", .. var refuseArgs]) return await RefuseAsync(refuseArgs, ct);

        var json = false;

        foreach (var arg in args)
        {
            if (arg == "--json") { json = true; continue; }

            return Usage.Refuse(cli.Say, $"runners does not take \"{arg}\"", RunnersUsage);
        }

        if (json)
        {
            const string path = Board.RunnersPath;
            var answer = await cli.Board.Client.Send(HttpMethod.Get, path, null, ct);
            if (!answer.Ok)
            {
                cli.Say.Complain(cli.Board.Client.Refusal(answer, path));
                return 1;
            }

            if (answer.Body.Length > 0) cli.Say.Lines(answer.Body.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
            return 0;
        }

        var rows = await cli.Board.RunnersAsync(ct);
        if (rows.Count == 0)
        {
            cli.Say.Line(EmptyWords);
            return 0;
        }

        var statuses = await cli.Board.StatusesAsync(ct);
        foreach (var line in Render(rows, statuses, cli.Clock.GetUtcNow())) cli.Say.Line(line);
        return 0;
    }

    /// <summary>
    /// A runner's own refused models, read, set and lifted from a terminal -
    /// the calling key's own row, never another's and never a flag's.
    /// </summary>
    private async Task<int> RefuseAsync(string[] args, CancellationToken ct)
    {
        var lift = args is ["--lift", ..];
        var typed = lift ? args[1..] : args;

        foreach (var arg in typed)
        {
            if (arg.StartsWith("--", StringComparison.Ordinal))
                return Usage.Refuse(cli.Say, $"runners refuse does not take \"{arg}\"", RunnersUsage);
        }

        if (lift && typed.Length == 0)
            return Usage.Refuse(cli.Say, "--lift needs a model", RunnersUsage);

        if (string.IsNullOrWhiteSpace(cli.Settings.Key))
        {
            cli.Say.Complain(KeylessRefusal);
            return 1;
        }

        var me = await cli.Board.MeAsync(ct);
        if (me is not { Kind: "key" })
        {
            cli.Say.Complain(NotAKeyRefusal);
            return 1;
        }

        var runner = me.Name;

        if (typed.Length == 0)
        {
            var row = await cli.Board.RunnerAsync(runner, ct);
            PrintRefused(row?.RefusedModels ?? []);
            return 0;
        }

        if (RunnerModels.Normalise(typed, cli.Settings.Agent, out var kept) is { } sentence)
        {
            cli.Say.Complain($"hatch: {sentence}");
            return 1;
        }

        var held = (await cli.Board.RunnerAsync(runner, ct))?.RefusedModels ?? [];

        IReadOnlyList<string> next;
        if (lift)
        {
            var missing = kept.Where(m => !held.Contains(m, StringComparer.Ordinal)).ToList();
            if (missing.Count > 0)
            {
                foreach (var m in missing) cli.Say.Complain($"hatch: {m} is not on the list - nothing written");
                return 1;
            }

            next = held.Where(m => !kept.Contains(m, StringComparer.Ordinal)).ToList();
        }
        else
        {
            var merged = new List<string>(held);
            foreach (var m in kept.Where(m => !merged.Contains(m, StringComparer.Ordinal))) merged.Add(m);
            next = merged;
        }

        var written = await cli.Board.WriteRefusedModelsAsync(runner, next, ct);
        PrintRefused(written?.RefusedModels ?? []);
        return 0;
    }

    private void PrintRefused(IReadOnlyList<string> models)
    {
        if (models.Count == 0) { cli.Say.Line(RefusesNone); return; }
        foreach (var model in models) cli.Say.Line(model);
    }

    private static IReadOnlyList<string> Render(IReadOnlyList<RunnerDto> rows, IReadOnlyList<StatusDto> statuses, DateTimeOffset now)
    {
        var table = new List<(string Runner, string State, string Ticket, string Heard)> { ("runner", "state", "ticket", "heard") };
        table.AddRange(rows.Select(r => (r.Name, NotBeating(r, now) ? NotBeatingWords : r.TakenOver is not null ? TakenOverWords : State(r.LastSeenAt, r.GoneAfterSeconds, r.ExhaustedUntil, r.State, r.ClaimKey, now, r.AgentDownUntil, r.AgentDownKind), r.ClaimKey ?? "none", Heard(r, now) + TakenOver(r, now) + Facts(r, now) + Build(r) + Has(r) + Accelerator(r) + Signing(r) + Forge(r) + Bound(r) + Drives(r) + Models(r) + Refuses(r) + ColumnRule(r, statuses) + Preferred(r))));

        var runnerWidth = table.Max(r => r.Runner.Length);
        var stateWidth = table.Max(r => r.State.Length);
        var ticketWidth = table.Max(r => r.Ticket.Length);

        var lines = new List<string>();
        for (var i = 0; i < table.Count; i++)
        {
            var r = table[i];
            lines.Add(r.Runner.PadRight(runnerWidth) + "  " + r.State.PadRight(stateWidth) + "  " + r.Ticket.PadRight(ticketWidth) + "  " + r.Heard);
            if (i > 0)
            {
                lines.AddRange(SessionLines(rows[i - 1], now));
                lines.AddRange(FailureLines(rows[i - 1], now));
            }
        }

        return lines;
    }

    /// <summary>
    /// One indented line per live session beneath a runner's own row - where,
    /// agent, OS, state, in that order, column-aligned over this runner's live
    /// sessions alone. A session is live when it carries no end and has not
    /// fallen past its runner's own gone horizon, since the in-memory provider
    /// skips the lazy <c>EndedAt</c> write the server makes on this very read.
    /// </summary>
    private static IEnumerable<string> SessionLines(RunnerDto row, DateTimeOffset now)
    {
        var live = row.Sessions
            .Where(s => s.EndedAt is null)
            .Select(s => (Where: s.Where ?? "-", Agent: s.Agent ?? "-", Os: s.Os ?? "-", State: State(s.LastSeenAt, row.GoneAfterSeconds, s.ExhaustedUntil, s.State, s.ClaimKey, now, s.AgentDownUntil, s.AgentDownKind)))
            .Where(s => s.State != "gone")
            .ToList();

        if (live.Count == 0) yield break;

        var whereWidth = live.Max(s => s.Where.Length);
        var agentWidth = live.Max(s => s.Agent.Length);
        var osWidth = live.Max(s => s.Os.Length);

        foreach (var s in live)
            yield return "  " + s.Where.PadRight(whereWidth) + "  " + s.Agent.PadRight(agentWidth) + "  " + s.Os.PadRight(osWidth) + "  " + s.State;
    }

    /// <summary>
    /// One <c>failing</c> line per current failure beneath a runner's own row,
    /// after its sessions, in the order the board sent them: what, where, how
    /// long ago. A failure that carries a reason gets one more line naming who
    /// said it. An older board sends none, so the row reads as it always has.
    /// </summary>
    private static IEnumerable<string> FailureLines(RunnerDto row, DateTimeOffset now)
    {
        if (row.Failures.Count == 0) yield break;

        var failures = row.Failures
            .Select(f => (Words: FailureWords(f.Kind, f.Why), Where: f.Where is { Length: > 0 } w ? w : "-", Ago: Format.Ago(now - f.BeganAt), f.Kind, f.Why))
            .ToList();

        var wordsWidth = failures.Max(f => f.Words.Length);
        var whereWidth = failures.Max(f => f.Where.Length);

        foreach (var f in failures)
        {
            yield return "  failing  " + f.Words.PadRight(wordsWidth) + "  " + f.Where.PadRight(whereWidth) + "  " + f.Ago;
            if (f.Why is { Length: > 0 } why)
            {
                // An install row's reason opens with the id, which the line already names.
                if (f.Kind == RunnerFailureKinds.Install && Install(why) is { } install)
                    yield return $"  {install.Id} said: {install.Line}";
                else
                    yield return FailureWho(f.Kind) is { } who ? $"  {who} said: {why}" : $"  said: {why}";
            }
        }
    }

    /// <summary>An install row's <c>id: line</c>, or null where the reason is not in that shape.</summary>
    private static (string Id, string Line)? Install(string? why) =>
        why?.Split(": ", 2) is [{ Length: > 0 } id, var line] ? (id, line) : null;

    private static string FailureWords(string kind, string? why) => kind switch
    {
        RunnerFailureKinds.Install => $"cannot install {Install(why)?.Id ?? "a dependency"}",
        RunnerFailureKinds.Forge => "cannot reach its forge",
        RunnerFailureKinds.Signing => "cannot sign its commits",
        RunnerFailureKinds.AgentSignedOut => "agent is signed out",
        RunnerFailureKinds.AgentNotStarting => "agent will not start",
        RunnerFailureKinds.BoardPaused => "paused by the board",
        _ => kind,
    };

    private static string? FailureWho(string kind) => kind switch
    {
        RunnerFailureKinds.Forge => "gh",
        RunnerFailureKinds.Signing => "git",
        RunnerFailureKinds.AgentSignedOut or RunnerFailureKinds.AgentNotStarting => "agent",
        RunnerFailureKinds.BoardPaused => "board",
        _ => null,
    };

    /// <summary>The state a runner reads as while a conversation holds its machine and its loop is beating.</summary>
    public const string TakenOverWords = "taken over";

    /// <summary>
    /// Who holds the machine and since when - <c>by Ada, 12m ago</c> - and <c>, giving it back</c> once it
    /// has been given back and the loops are putting their trees right. Nothing for a runner no
    /// conversation holds, and for one whose loop is not beating, whose row says that instead.
    /// </summary>
    private static string TakenOver(RunnerDto row, DateTimeOffset now) =>
        row.TakenOver is { } held && !NotBeating(row, now)
            ? $"  by {held.By}, {Format.Ago(now - held.Since)}" + (held.State == "returning" ? ", giving it back" : "")
            : "";

    /// <summary>
    /// What a runner reports about its own process - the machine, the increments
    /// run and the dollars spent - each only where it has said so, so a row from
    /// an older runner reads as it always has.
    /// </summary>
    private static string Facts(RunnerDto row, DateTimeOffset now)
    {
        var parts = new List<string>();
        if (row.Host is { Length: > 0 } host) parts.Add($"on {host}");
        if (row.Image is { Length: > 0 } image) parts.Add($"image {image}");
        if (row.Runs is { } runs) parts.Add($"{runs} runs");
        if (row.Spent is { } spent) parts.Add(string.Create(CultureInfo.InvariantCulture, $"${spent:F2}"));
        if (row.TokensUsed is { } used)
            parts.Add($"{Format.Compact(used)} tokens" + (row.TokensLastHour is { } lastHour ? $" ({Format.Compact(lastHour)} last hour)" : ""));
        if (row.AgentDownUntil is { } downUntil && downUntil > now && row.AgentDownLine is { Length: > 0 } said)
            parts.Add((row.AgentDownKind == RunnerAgentDownKinds.BoardPaused ? "board said: " : "agent said: ") + said);
        return parts.Count > 0 ? "  " + string.Join(" ", parts) : "";
    }

    /// <summary>
    /// The build the runner's live loops are on, read as the one furthest
    /// behind: the short revision, its commit count, and where it sits against
    /// the board's - <c>build 6d2f2f0 #8264 behind the board</c>. Only the
    /// revision where the drift is not known, and nothing where the runner has
    /// reported no build, so a row from an older runner reads as it always has.
    /// </summary>
    private static string Build(RunnerDto row)
    {
        if (row.Revision is not { Length: > 0 } revision) return "";

        var line = "  build " + (revision.Length > 7 ? revision[..7] : revision);
        if (row.Sequence is { } sequence) line += $" #{sequence}";
        return line + row.BoardDrift switch
        {
            RunnerBoardDrift.Behind => " behind the board",
            RunnerBoardDrift.Current => " current",
            RunnerBoardDrift.Ahead => " ahead of the board",
            _ => "",
        };
    }

    /// <summary>
    /// The dependencies a runner says it has, each entry's <c>id@version</c>
    /// rendered <c>id version</c> and comma-joined; nothing where it has said
    /// none, so a row without them reads as it always has.
    /// </summary>
    private static string Has(RunnerDto row)
    {
        if (row.Has.Count == 0) return "";
        var entries = row.Has.Select(entry =>
        {
            var at = entry.IndexOf('@');
            return at == -1 ? entry : $"{entry[..at]} {entry[(at + 1)..]}";
        });
        return "  has " + string.Join(", ", entries);
    }

    /// <summary>
    /// The accelerator a runner reports, after its dependencies: the backend,
    /// the memory total across its devices in binary gigabytes, and the device
    /// count where there is more than one. Nothing where it never reported one
    /// or reported <c>none</c>, so a row without one reads as it always has.
    /// </summary>
    private static string Accelerator(RunnerDto row)
    {
        if (row.AcceleratorBackend is not { Length: > 0 } backend || backend == "none") return "";
        var line = "  accelerator " + backend;
        if (row.AcceleratorMemoryBytes is { } memory) line += " " + Format.Bytes(memory);
        if (row.AcceleratorDeviceCount is int count and > 1) line += " x" + count.ToString(CultureInfo.InvariantCulture);
        return line;
    }

    /// <summary>
    /// Whether a runner signs its commits, after its accelerator: <c>signs its
    /// commits</c>, <c>does not sign its commits</c>, or <c>signing fails:</c> and
    /// what git said. Nothing where it never said, or said a word this build does
    /// not know, so a row from an older runner reads as it always has.
    /// </summary>
    private static string Signing(RunnerDto row) => row.Signing switch
    {
        RunnerSigning.Works => "  signs its commits",
        RunnerSigning.Off => "  does not sign its commits",
        RunnerSigning.Fails => row.SigningWhy is { Length: > 0 } why ? $"  signing fails: {why}" : "  signing fails",
        _ => "",
    };

    /// <summary>
    /// Whether a runner is signed in to its forge, after its signing: <c>signed in
    /// to its forge</c>, <c>forge sign-in fails:</c> and what gh said, or <c>forge limited until</c> a time. Nothing
    /// where it never said, or said a word this build does not know, so a row from
    /// an older runner reads as it always has.
    /// </summary>
    private static string Forge(RunnerDto row) => row.Forge switch
    {
        RunnerForge.Works => "  signed in to its forge",
        RunnerForge.Fails => row.ForgeWhy is { Length: > 0 } why ? $"  forge sign-in fails: {why}" : "  forge sign-in fails",
        RunnerForge.Limited => row.ForgeUntil is { } until
            ? $"  forge limited until {until.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC"
            : "  forge limited",
        _ => "",
    };

    /// <summary>
    /// The projects a runner is bound to, closing its row; nothing where it is
    /// bound to none, so a row without them reads as it always has.
    /// </summary>
    private static string Bound(RunnerDto row) =>
        row.Projects.Count > 0 ? $"  projects {string.Join(" ", row.Projects)}" : "";

    /// <summary>
    /// The projects a runner is elected to drive, after the projects it is bound
    /// to; nothing where it drives none, so a row without them reads as it always
    /// has. An older board sends none.
    /// </summary>
    private static string Drives(RunnerDto row) =>
        row.Drives is { Count: > 0 } drives ? $"  drives {string.Join(" ", drives)}" : "";

    public const string NotBeatingWords = "loop not beating";

    /// <summary>
    /// Whether this row is a runner whose key still calls the board though its
    /// loop is not beating: its own state word would read <c>gone</c>, its key is
    /// not revoked, and the key has called within the runner's own gone bound -
    /// the bound the board listed it by. Read off the row, so it needs no field
    /// of its own; a key silent past the bound keeps the <c>gone</c> reading.
    /// </summary>
    private static bool NotBeating(RunnerDto row, DateTimeOffset now) =>
        (row.LastSeenAt is not { } seen || (now - seen).TotalSeconds > row.GoneAfterSeconds)
        && row.RevokedAt is null
        && row.LastUsedAt is { } used && (now - used).TotalSeconds <= row.GoneAfterSeconds;

    /// <summary>
    /// The heard cell: how long ago the runner was heard from, or for a loop that
    /// is not beating when the loop last beat and when its key last called.
    /// </summary>
    private static string Heard(RunnerDto row, DateTimeOffset now)
    {
        if (NotBeating(row, now))
        {
            var called = Format.Ago(now - row.LastUsedAt!.Value);
            return row.LastSeenAt is { } beat
                ? $"loop last beat {Format.Ago(now - beat)}, key last called {called}"
                : $"loop never beat, key last called {called}";
        }

        return row.LastSeenAt is { } heard ? Format.Ago(now - heard) : "never heard from";
    }

    /// <summary>
    /// The models a runner advertises, closing its row after its projects;
    /// nothing where it advertises none.
    /// </summary>
    private static string Models(RunnerDto row) =>
        row.Models.Count > 0 ? $"  models {string.Join(" ", row.Models)}" : "";

    /// <summary>
    /// The models a runner's key refuses, closing its row after the models
    /// it advertises; nothing where it refuses none.
    /// </summary>
    private static string Refuses(RunnerDto row) =>
        row.RefusedModels.Count > 0 ? $"  refuses {string.Join(", ", row.RefusedModels)}" : "";

    /// <summary>
    /// The columns a runner's rule names, closing its row after the models it
    /// refuses: <c>only Breakdown, In Review</c> under <see cref="RunnerStatusMode.Only"/>,
    /// <c>skips In Progress, Testing</c> under <see cref="RunnerStatusMode.Except"/>, in
    /// board order - nothing under <see cref="RunnerStatusMode.All"/>, or where the rule
    /// names none of the board's current columns. A Hatch too old to send
    /// <c>StatusMode</c>/<c>StatusIds</c> leaves the DTO at its own defaults
    /// (<c>all</c>, none), so the row prints nothing new.
    /// </summary>
    private static string ColumnRule(RunnerDto row, IReadOnlyList<StatusDto> statuses)
    {
        if (row.StatusMode == RunnerStatusMode.All) return "";
        var named = Columns.Workable(statuses).Where(s => row.StatusIds.Contains(s.Id)).Select(s => s.Name).ToList();
        if (named.Count == 0) return "";
        var word = row.StatusMode == RunnerStatusMode.Only ? "only" : "skips";
        return $"  {word} {string.Join(", ", named)}";
    }

    /// <summary>
    /// The word a runner marked to take work first closes its row with, after
    /// the column rule - the last thing on the row; nothing where it is not
    /// marked, so a row without the mark reads as it always has.
    /// </summary>
    private static string Preferred(RunnerDto row) => row.Preferred ? "  preferred" : "";

    /// <summary>
    /// The state word, in the order <c>runnerActivity</c> reads it - silence
    /// beats everything, then a fact the runner reports about its own account,
    /// then what it was asked to do, then what it is holding. Shared between a
    /// runner's own row and each of its sessions, which carry the same facts
    /// under their own names.
    /// </summary>
    private static string State(
        DateTimeOffset? lastSeenAt, int goneAfterSeconds, DateTimeOffset? exhaustedUntil, string state, string? claimKey, DateTimeOffset now,
        DateTimeOffset? agentDownUntil = null, string? agentDownKind = null) =>
        lastSeenAt is not { } seen || (now - seen).TotalSeconds > goneAfterSeconds ? "gone"
        : agentDownUntil is { } d && d > now
            ? (agentDownKind == RunnerAgentDownKinds.SignedOut ? "needs signing in"
                : agentDownKind == RunnerAgentDownKinds.BoardPaused ? "paused by the board"
                : "agent not starting")
        : exhaustedUntil is { } u && u > now ? "out of usage"
        : state == "paused" ? "paused"
        : state == "stopping" ? "stopping"
        : claimKey is not null ? "working"
        : "idle";
}
