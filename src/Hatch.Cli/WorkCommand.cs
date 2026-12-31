namespace Hatch.Cli;

/// <summary>
/// One increment, on the next thing due or on a named ticket.
/// </summary>
/// <remarks>
/// The claim is taken here and let go of in a <c>finally</c>, so that every way
/// out of this command goes through the same door: a finished session, a failed
/// one, one that would not start, and a Ctrl-C - which arrives as a cancelled
/// token and unwinds through the same block.
/// </remarks>
public sealed class WorkCommand(Runtime runtime)
{
    public static readonly string[] WorkUsage =
    [
        "usage: hatch work [<issue key>] [--mine] [--under <epic key>] [-i] [--quiet]",
        "                  [--project <key>]...",
        "                  [--model <model>] [--effort <effort>] [--dry-run] [--no-keys]",
        "                  [--abort-merge]",
        "                  [--repo <path>]... [--workspace <dir>]",
        "",
        "  One increment: claim a ticket, spawn one headless agent session with the",
        "  prompt, model and effort its column and type call for, and exit when that",
        "  session ends. Run inside the checkout the board is about, or name one with",
        "  --repo or HATCH_REPOS.",
        "",
        "  With no key it takes the next actionable issue on the board. A key names",
        "  one outright; --under names the epic to look under. Not both - one says",
        "  which ticket, the other says where to look for one.",
        "",
        "  --mine             the next ticket `hatch do-my-work` would take - only the",
        "                     caller's own. Refused together with a key: one names the",
        "                     ticket, the other narrows which ticket is picked",
        "  --project <key>    look only in this project, repeatable. Narrows the scan, so",
        "                     it does nothing with a key, and never touches the runner's row",
        "  -i                 a session you sit in, rather than a headless one",
        "  --quiet            say nothing until the increment is finished",
        "  --model            beat the playbook, for this run only",
        "  --effort           ...and likewise",
        "  --agent <id>       beats HATCH_AGENT, for this run only",
        "  --dry-run          print the prompt and exit: claims nothing, spawns nothing,",
        "                     and clones nothing even where a workspace is configured",
        "  --no-keys          read no keys from this terminal - Ctrl-C and --stop-file still work",
        "  --abort-merge      abort any merge in progress in a served checkout, the",
        "                     loop's or not, and carry on - uncommitted edits in that",
        "                     merge are discarded",
        "  --repo <path>      also serve this checkout, repeatable - the whole list for this",
        "                     run, beside the standing checkout if there is one; HATCH_REPOS",
        "                     is not consulted when this is given",
        "  --workspace <dir>  clone every repository the board binds that this runner has",
        "                     no checkout of, into <dir> - HATCH_WORKSPACE is not consulted",
        "                     when this is given. With none set, <dir> is a per-user",
        "                     default; `--workspace off` never clones",
        "",
        "  Exits 0 when an increment ran, whatever the session itself exited with;",
        "  1 on a refusal; 2 when there is nothing to do - the board is idle, the",
        "  ticket is blocked, or another runner has it; 130 on an interrupt.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(runtime.Say, WorkUsage);

        string? key = null, under = null, model = null, effort = null, agent = null;
        var dry = false;
        var attach = false;
        var quiet = false;
        var mine = false;
        var abortMerge = false;
        var repoFlags = new List<string>();
        var projectFlags = new List<string>();
        string? workspaceFlag = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mine": mine = true; break;
                case "--model" when i + 1 < args.Length: model = args[++i]; break;
                case "--effort" when i + 1 < args.Length: effort = args[++i]; break;
                case "--agent" when i + 1 < args.Length: agent = args[++i]; break;
                case "--agent":
                    return Usage.Refuse(runtime.Say, "work --agent takes an id", WorkUsage);
                case "--under" when i + 1 < args.Length: under = args[++i]; break;
                case "--dry-run": dry = true; break;
                case "--quiet": quiet = true; break;
                case "--abort-merge": abortMerge = true; break;
                // Recognised so it is not refused as an unknown flag - Program.cs
                // already acted on it, before this command was ever constructed.
                case "--no-keys": break;
                case "-i" or "--interactive": attach = true; break;
                case "--repo" when i + 1 < args.Length: repoFlags.Add(args[++i]); break;
                case "--repo":
                    return Usage.Refuse(runtime.Say, "work --repo takes a path", WorkUsage);
                case "--project" when i + 1 < args.Length: projectFlags.Add(args[++i]); break;
                case "--project":
                    return Usage.Refuse(runtime.Say, "work --project takes a project key", WorkUsage);
                case "--workspace" when i + 1 < args.Length: workspaceFlag = args[++i]; break;
                case "--workspace":
                    return Usage.Refuse(runtime.Say, "work --workspace takes a directory", WorkUsage);
                case var flag when flag.StartsWith('-'):
                    return Usage.Refuse(runtime.Say, $"work does not take {flag}", WorkUsage);
                default: key = args[i]; break;
            }
        }

        if (!ProjectFlags.Parse(projectFlags, out var projects, out var badProject))
        {
            return Usage.Refuse(
                runtime.Say, $"work --project names a project, like AER - not \"{badProject}\"", WorkUsage);
        }

        var agentId = agent ?? runtime.Settings.Agent;
        if (!Agents.Resolve(
            agentId, runtime.Settings, runtime.Say.Complain,
            out var agentSessions, out var agentAdapter, out var agentRefusal))
        {
            runtime.Say.Complain(agentRefusal);
            return 1;
        }

        // Only an explicit flag replaces Sessions - exactly how --repo only
        // rebuilds the board when actually given. Harness hands every test a
        // FakeSessions; rebuilding unconditionally would silently swap it for
        // a real ClaudeSessionRunner on every run this command is tested with.
        if (agent is not null)
            runtime = runtime with
            {
                Sessions = agentSessions, Adapter = agentAdapter, Settings = runtime.Settings with { Agent = agentId },
            };

        if (repoFlags.Count > 0 || workspaceFlag is not null)
        {
            // The whole list for this run, in place of Settings.Repos - the
            // highest layer wins whole, as the settings already fold, rather
            // than a merge nobody can predict from the command line. The
            // standing checkout, if there is one, is still named first. Likewise
            // for the workspace: a flag given here is this run's whole answer,
            // and HATCH_WORKSPACE is not folded in beside it.
            var standing = runtime.Checkouts.FirstOrDefault(c => c.Standing)?.Path;
            var effectiveRepos = repoFlags.Count > 0 ? repoFlags : runtime.Settings.Repos;
            var (effectiveWorkspace, defaulted) = runtime.Settings.WorkspaceFor(workspaceFlag);

            if (!Checkouts.TryDiscoverServing(
                    standing, effectiveRepos, effectiveWorkspace, defaulted,
                    out var repoCheckouts, out var strays, out var badRepo, out var servedWorkspace, out var workspaceNote))
            {
                runtime.Say.Complain(badRepo);
                return 1;
            }

            if (workspaceNote is not null) runtime.Say.Complain(workspaceNote);

            foreach (var stray in strays)
                runtime.Say.Line($"hatch: {stray} - not a checkout, and nothing under it is one either; left alone");

            var root = Checkouts.NamingRoot(repoCheckouts, servedWorkspace, runtime.Root);
            runtime = runtime with
            {
                Checkouts = repoCheckouts,
                Root = root,
                Where = Checkout.Where(Checkout.Host(), root),
                Board = runtime.NewBoard(),
                Settings = runtime.Settings.WithWorkspace(servedWorkspace, defaulted),
            };
        }

        // After the block above, which replaces the board and with it anything set earlier.
        runtime.Board.Projects = projects;

        if (runtime.Checkouts.Count == 0 && runtime.Settings.Workspace is null)
        {
            runtime.Say.Complain("hatch: this is not a git repository, and a ticket is about a codebase.");
            runtime.Say.Complain(
                "hatch:   run it inside a checkout, name one with --repo, set HATCH_REPOS, or give a --workspace to clone into.");
            return 1;
        }

        // Two different asks: a bare key is "this ticket", --under is "whatever
        // is next below this one". Silently preferring either would be a run
        // spent on a ticket nobody named, so both together is a refusal.
        if (key is { Length: > 0 } && under is { Length: > 0 })
        {
            runtime.Say.Complain(
                "hatch: work takes a key or --under, not both - one names the ticket, the other names where to look for it");
            return 1;
        }

        // A key names the ticket; --mine narrows which ticket is picked when
        // none is named - somebody who names one has already chosen it, the
        // same refusal --under makes and for the same reason.
        if (key is { Length: > 0 } && mine)
        {
            runtime.Say.Complain(
                "hatch: work takes a key or --mine, not both - one names the ticket, the other narrows which ticket is picked");
            return 1;
        }

        // A dry run claims nothing and resets nothing, so it takes no lock. A
        // real run resets the clones under the workspace, and two runs doing
        // that to the same clones would trample each other - so the lock is
        // taken here, before SpendAsync, whose first act is the heartbeat, and
        // let go on every way out.
        if (dry) return await DryRunAsync(key, under, mine, model, effort, agentId, ct);

        if (!WorkspaceLock.Serve(runtime, out var served, out var held, out var refusal))
        {
            runtime.Say.Complain(refusal);
            return 1;
        }

        runtime = served;
        await runtime.SayCannotSignAsync(ct);
        await runtime.SayCannotReachForgeAsync(ct);
        try { return await SpendAsync(key, under, mine, model, effort, attach, quiet, abortMerge, ct); }
        finally { held?.Dispose(); }
    }

    /// <summary>
    /// The prompt, and nothing else. Claims nothing, because it spawns nothing -
    /// and reads <c>work/next</c> rather than walking the claim, since a dry run
    /// that took a lease would be exactly the thing it is a dry run of.
    /// </summary>
    private async Task<int> DryRunAsync(
        string? key, string? under, bool mine, string? model, string? effort, string agent, CancellationToken ct)
    {
        var clones = runtime.Settings.Workspace is not null;

        // Asked before the first read, so the board is told what this machine signs.
        await runtime.AskSigningAsync(ct);
        await runtime.AskForgesAsync(ct);

        WorkDto? work;
        try
        {
            work = key is { Length: > 0 }
                ? await runtime.Board.WorkAsync(runtime.Checkouts, key, null, ct, clones)
                : await runtime.Board.NextAsync(runtime.Checkouts, under, runtime.OffsetMinutes, ct, clones, mine, runtime.RunnerName);
        }
        catch (HatchException e)
        {
            runtime.Say.Complain(e.Message);
            return 1;
        }

        if (work is null)
        {
            await runtime.Idle(mine).ReportAsync(under, null, runtime.OffsetMinutes, ct);
            return 2;
        }

        if (Refuse(work)) return 2;

        if (work.Hop)
        {
            runtime.Say.Line($"# {work.Issue.Key} {work.FromStatus.Name} -> {work.ToStatus?.Name}");
            runtime.Say.Line($"# {Picker.HopWord(work.HopKind, work.HopUnder)}: carried across with no session");
            return 0;
        }

        if (RefuseRow(work, model)) return 2;

        var chosen = Checkouts.Choose(work.Repositories, runtime.Checkouts, runtime.Root, runtime.Settings.BaseBranch);
        if (chosen is null)
        {
            // The server said clear because this runner will clone what it
            // lacks - a dry run clones nothing, so it has nowhere to spawn.
            // With no workspace the server would have refused, so what is
            // left is bindings that really changed between the two reads.
            runtime.Say.Complain(
                runtime.Settings.Workspace is not null
                    ? $"hatch: {work.Issue.Key} - {work.Repositories.First(r => r.Primary).Remote} has no checkout here yet, and a dry run clones nothing"
                    : Changed(work.Issue.Key));
            return 2;
        }

        model ??= work.Playbook?.Model ?? "";
        effort ??= work.Playbook?.Effort ?? "";

        runtime.Say.Line(
            work.Kind == WorkKinds.Conflicts ? $"# {work.Issue.Key} {work.FromStatus.Name}, {Conflicts.Words(work.Issue)}"
            : work.Kind == WorkKinds.Build ? $"# {work.Issue.Key} {work.FromStatus.Name}, {Builds.Words(work.Issue)}"
            : $"# {work.Issue.Key} {work.FromStatus.Name} -> {work.ToStatus?.Name}");
        runtime.Say.Line($"# model {model}, effort {effort}");
        runtime.Say.Line($"# agent {agent}");
        if (Prompt.PlaybookLine(work) is { } playbookLine) runtime.Say.Line($"# {playbookLine}");
        runtime.Say.Line(
            work.Playbook?.DeniedTools is { Count: > 0 } denied
                ? $"# tools: denied {string.Join(", ", denied)}"
                : "# tools: all");
        if (work.Playbook?.IsCheck == true)
            runtime.Say.Line($"# check: pass -> {work.ToStatus?.Name ?? "?"}, fail -> {work.FailStatusName ?? "?"}");
        if (Prompt.OverrideLine(work, model, effort) is { } chose) runtime.Say.Line($"# {chose}");

        // What the branch step would do, read from the refs as they stand - so
        // as of the last fetch, and nothing here fetches, checks out or merges.
        var lifecycle = new Lifecycle(runtime);
        work = lifecycle.Settle(work, chosen);
        var plan = lifecycle.Plan(work, chosen);
        foreach (var entry in plan) runtime.Say.Line($"# would enter: {entry.Sentence()}");
        runtime.Say.Line("");
        var signing = await runtime.CanSignAsync(chosen.Root, ct);
        runtime.Say.Lines(Prompt.Compose(
            work, chosen.Repositories, plan, signing: new CommitSigning(signing.State, work.AllowsUnsignedCommits, signing.OldGit)).Split('\n'));
        return 0;
    }

    /// <summary>
    /// The project's repositories no longer match what the queue said a moment
    /// before - the same "changed under us" a picked-up dispatch walks past,
    /// said here because a named or dry-run read has nowhere to walk on to.
    /// </summary>
    private static string Changed(string key) =>
        $"hatch: {key} - the project's repositories changed under us since this was read - try again";

    private async Task<int> SpendAsync(
        string? key, string? under, bool mine, string? model, string? effort, bool attach, bool quiet, bool abortMerge,
        CancellationToken ct)
    {
        if (!runtime.Sessions.CanSpawn(out var missing))
        {
            runtime.Say.Complain(missing);
            return 1;
        }

        // One heartbeat, so that an increment run by hand shows up beside the
        // loops on the Runners page rather than being a session nobody can see.
        // The instruction is not read: there is no second pass here to apply
        // one to, and the row ages out on its own once this exits. The one
        // refusal that is not weather still ends the run, before anything is
        // claimed.

        // Inert outside a checkout that actually holds this source - an
        // operator running `hatch` against their own unrelated project has
        // none of it to compare against.
        var source = Directory.Exists(Path.Combine(runtime.Root, "src", "Hatch.Cli"))
            ? runtime.SourceRevision().Newest(["src/Hatch.Cli", "src/Hatch.Contracts"])
            : null;

        // What provisioning could not install at the start. Only a failure: a fine
        // answer would end the row a loop at this checkout opened.
        var install = runtime.InstallAnswer() is { Why: not null } failing ? failing : ((string Id, string? Why)?)null;

        var beat = await runtime.Runners().BeatAsync(
            runtime.Machine.Stamp(new RunnerHeartbeatRequest(
                Kind: RunnerKinds.Once,
                Line: key is { Length: > 0 } ticket ? $"one increment on {ticket}" : "one increment, by hand",
                Has: runtime.AdvertisedHas,
                Models: runtime.AdvertisedModels(),
                RefusesDangerous: runtime.Settings.RefusesDangerous,
                Where: runtime.Where,
                Host: Checkout.Host(),
                Agent: runtime.Adapter.Id,
                Revision: runtime.CliRevision.Revision,
                Sequence: runtime.CliRevision.Sequence,
                BuiltAt: runtime.CliRevision.BuiltAt,
                SourceRevision: source?.Sha,
                SourceSequence: source?.Sequence,
                LauncherVersion: runtime.Launcher?.Version,
                Install: install?.Id,
                InstallWhy: install?.Why)),
            ct);

        if (beat.Refusal is { Length: > 0 } refusal)
        {
            runtime.Say.Complain($"hatch: {refusal}");
            return 1;
        }

        // No tally here - this is one increment, not a night - so the readout's
        // runner row shows this one and nothing carried from a restart.
        runtime.Readout.SetRunner(new RunnerSnapshot(runtime.RunnerName, beat.Instruction?.For, 1, TimeSpan.Zero, 0m, null));

        var clones = runtime.Settings.Workspace is not null;

        WorkDto? work = null;
        Claim? claim = null;
        Checkouts.Choice? chosen = null;

        // Set once a real, headless increment starts - so a catch below that
        // never reaches a report can still ask what `claude --resume` would
        // take. Null for an attached session, which is a person's to resume.
        Increment? increment = null;

        // What the release in the `finally` below says about how this
        // increment went - the report's own verdict on the ordinary path, or
        // dropped where the runner itself fell over. Null on every other way
        // out, matching every release before this one.
        string? releaseOutcome = null;

        // The report's own reason, carried alongside the outcome above - set
        // only for a quiet stop, dropped or flagged alike.
        string? releaseReason = null;

        // The session the outcome above was reached in, so the work-log row
        // the release stamps is the one for this session.
        string? releaseSessionId = null;

        // The runner failure the increment ended on, sent with the release so
        // the board writes it on the ticket. Null on every other way out.
        ReleaseFailure? releaseFailure = null;

        // The runner's clock just before the session started; null where none ran.
        DateTimeOffset? started = null;

        try
        {
            if (key is { Length: > 0 })
            {
                // A live claim held by somebody else comes back as `blocked`
                // carrying the server's sentence, so a ticket another runner is
                // working refuses here and nothing is spawned.
                WorkDto? named;
                try
                {
                    named = await runtime.Board.WorkAsync(runtime.Checkouts, key, null, ct, clones);
                }
                catch (HatchException e)
                {
                    runtime.Say.Complain(e.Message);
                    return 1;
                }

                if (named is null)
                {
                    runtime.Say.Complain($"hatch: {key} - there is nothing to do here");
                    return 2;
                }

                if (Refuse(named)) return 2;

                // Express, standing in a column marked to skip: carried across with
                // no session, and nothing above this has taken a checkout or a
                // claim yet, so there is nothing to undo.
                if (named.Hop)
                {
                    string? walkOn;
                    try
                    {
                        (_, walkOn) = await runtime.Board.HopAsync(runtime.Checkouts, key, ct, clones);
                    }
                    catch (HatchException e)
                    {
                        runtime.Say.Complain(e.Message);
                        return 1;
                    }

                    if (walkOn is not null)
                    {
                        runtime.Say.Complain($"hatch: {key} - {walkOn}");
                        return 2;
                    }

                    runtime.Say.Line($"hatch: {key}  {named.FromStatus.Name} -> {named.ToStatus?.Name}  {Picker.HopReason(named.HopKind, named.HopUnder)}");
                    return 0;
                }

                if (RefuseRow(named, model)) return 2;

                // Without a clone, so that the ordinary case - already matched, or
                // never going to match at all - refuses exactly as it always has,
                // before anything is claimed. Only a primary this runner could
                // still clone its way to needs the claim first.
                var preclaim = Checkouts.Choose(named.Repositories, runtime.Checkouts, runtime.Root, runtime.Settings.BaseBranch);
                if (preclaim is null && runtime.Settings.Workspace is null)
                {
                    runtime.Say.Complain(Changed(key));
                    return 2;
                }

                // The race between that read and this take, which the server
                // decides and this only reports.
                var (taken, refused) = await Claim.TakeAsync(
                    runtime.Board.Client, key, runtime.Where, ct, runtime.Heartbeat,
                    playbookId: named.Playbook?.Id);
                if (taken is null)
                {
                    runtime.Say.Complain($"hatch: {key} - {refused?.Sentence ?? "the claim was refused"}");
                    return 2;
                }

                Checkouts.Choice resolvedChoice;
                try
                {
                    if (preclaim is not null)
                    {
                        resolvedChoice = preclaim;
                    }
                    else
                    {
                        // Only now, with the lease already held: a checkout cloned for
                        // a ticket nobody ends up spending is a checkout somebody
                        // else's increment would have to notice and clean up.
                        var resolved = Clones.Resolve(
                            named, runtime.Checkouts, runtime.Root, runtime.Settings.BaseBranch,
                            runtime.Settings.Workspace, runtime.MakeClone);
                        runtime = runtime with { Checkouts = resolved.Checkouts };

                        if (resolved.Failed is { } failure)
                        {
                            await taken.ReleaseAsync();

                            // Best-effort: the claim is already let go of either way.
                            try
                            {
                                await runtime.Board.CommentAsync(
                                    key, $"hatch could not clone {failure.Remote} into {failure.Path}:\n\n    {failure.Error}", ct);
                            }
                            catch (Exception e) when (e is HatchException or OperationCanceledException)
                            {
                                runtime.Say.Complain($"hatch: {key} - could not tell the board that {failure.Remote} could not be cloned - {e.Message}");
                            }

                            runtime.Say.Complain(
                                $"hatch: {key} - could not clone {failure.Remote} into {failure.Path}: {failure.Error}");
                            return 2;
                        }

                        if (resolved.Chosen is not { } fromClone)
                        {
                            await taken.ReleaseAsync();
                            runtime.Say.Complain(Changed(key));
                            return 2;
                        }

                        resolvedChoice = fromClone;
                    }
                }
                catch (Exception)
                {
                    await taken.ReleaseAsync();
                    throw;
                }

                (work, claim, chosen) = (named, taken, resolvedChoice);
            }
            else
            {
                // The same walk the loop uses, so one rule picks a ticket wherever
                // a ticket is picked.
                var picked = await runtime.Picker().PickAsync(under, runtime.OffsetMinutes, ct, runtime.Heartbeat, mine);

                switch (picked.Outcome)
                {
                    case Pick.Idle:
                        await runtime.Idle(mine).ReportAsync(under, picked.Queue, runtime.OffsetMinutes, ct);
                        return 2;

                    case Pick.Busy:
                        runtime.Say.Lines(Picker.BusyReport(under, picked.Busy));
                        return 2;

                    case Pick.Skipped:
                        runtime.Say.Lines(Picker.SkippedReport(picked.Skipped!));
                        return 2;

                    case Pick.Unreadable:
                        return 1;

                    case Pick.Refused:
                        runtime.Say.Complain(picked.Refusal ?? "hatch: the board refused this pass");
                        return 1;

                    case Pick.Hopped:
                        var hop = picked.Hopped!;
                        runtime.Say.Line($"hatch: {hop.Key}  {hop.From} -> {hop.To}  {hop.Reason}");
                        return 0;
                }

                if (picked.Checkouts is { } grown) runtime = runtime with { Checkouts = grown };
                (work, claim, chosen) = (picked.Work!, picked.Claim!, picked.Chosen!);
            }

            // What the server decided, unless a flag says otherwise. The
            // playbook's model is already the effective value - an issue
            // carrying its own has had it folded in there - so a flag beats an
            // override for free, and typing one is naming a value for this run.
            model ??= work.Playbook?.Model ?? "";
            effort ??= work.Playbook?.Effort ?? "";

            // The tree is made ready the way the loop makes it, and for the same
            // reason: a session should not have to work out its own base. One
            // difference - a tree with changes in it is refused rather than
            // stashed, because somebody is sitting there and they are theirs.
            foreach (var (path, baseBranch) in chosen.Resets)
            {
                var ws = runtime.Workspace(path, baseBranch);
                var reset = ws.Prepare(stash: false);

                // --abort-merge answers in advance the question a merge in the
                // way would otherwise refuse the run for: clear it past what the
                // plain abort already tried, and ask again. A refusal leaves
                // reset at Merging, so it falls into the same case below.
                if (reset == Reset.Merging && abortMerge)
                {
                    reset = MergeAbort.Clear(ws, path, () => ws.Prepare(stash: false), runtime.Say.Line, out var abortRefusal, "--abort-merge");
                    if (abortRefusal is { Length: > 0 }) runtime.Say.Complain(abortRefusal);
                }
                else if (reset == Reset.Merging)
                {
                    // Nothing has already said "abort it in advance" - the
                    // banner, and up to 30 seconds on `a`, before the same
                    // refusal a tree that cannot be reset at all gets.
                    var (asked, complaint) = await MergeAbort.AskAsync(runtime, ws, path, () => ws.Prepare(stash: false), ct);
                    reset = asked;
                    if (complaint is { Length: > 0 }) runtime.Say.Complain(complaint);
                }

                switch (reset)
                {
                    case Reset.Never:
                    case Reset.Merging:
                        return 1;

                    case Reset.Later:
                        runtime.Say.Complain($"hatch: the workspace is not ready ({path}) - try again");
                        return 1;
                }
            }

            var lifecycle = new Lifecycle(runtime);

            // Which branch the work goes on - see Lifecycle.Settle.
            work = lifecycle.Settle(work, chosen);

            // The loop's own recheck, through the same call: the board's verdict
            // was read before the claim and the reset, and a conflict that has
            // gone since is nothing to spend a session on.
            Rechecked? found = null;
            if (work.Kind == WorkKinds.Conflicts)
            {
                found = await lifecycle.RecheckAsync(work, chosen, ct);

                if (found.Conflicts.Count == 0)
                {
                    if (found.Unknown)
                    {
                        runtime.Say.Complain(
                            $"hatch: {work.Issue.Key} - its branch could not be checked against the trunk, so nothing was spawned");
                        return 1;
                    }

                    runtime.Say.Line(
                        $"hatch: {work.Issue.Key} no longer conflicts with {found.Trunk ?? Conflicts.Trunk(work.Issue)} - nothing to do");
                    return 0;
                }
            }

            // And a failing build, through the same call as the loop's.
            BuildFound? built = null;
            if (work.Kind == WorkKinds.Build)
            {
                built = await lifecycle.RecheckBuildAsync(work, chosen, ct);

                if (built.StillFailing.Count == 0)
                {
                    if (built.Unknown)
                    {
                        runtime.Say.Complain(
                            $"hatch: {work.Issue.Key} - its build could not be read, so nothing was spawned");
                        return 1;
                    }

                    runtime.Say.Line($"hatch: {work.Issue.Key} {built.Nothing()} - nothing to do");
                    return 0;
                }
            }

            // Before the branch is prepared, as the loop asks it: the merge of
            // the trunk into that branch is a commit.
            var signing = await runtime.CanSignAsync(chosen.Root, ct);
            await runtime.AskForgeAsync(chosen.Root, Runtime.CanonicalOf(chosen, work.Repositories), ct);
            if (signing.State != Signing.Works && !work.AllowsUnsignedCommits)
            {
                runtime.Say.Complain(
                    $"hatch: {work.Issue.Key} - this project allows only signed commits, and git here cannot sign"
                    + (signing.Why.Length > 0 ? $" ({signing.Why})" : " (it is not set to sign commits)")
                    + " - nothing was spawned");
                return GoToWorkCommand.CannotSignExitCode;
            }

            if (signing.Fails) runtime.Unsigned.Set(signing.OldGit);
            var commitSigning = new CommitSigning(signing.State, work.AllowsUnsignedCommits, signing.OldGit);

            var entering = await lifecycle.EnterAsync(work, chosen, ct);
            if (entering.Asked)
            {
                await lifecycle.LeaveAsync(work, chosen, ownsTicket: false, ct);
                return 2;
            }

            var since = await lifecycle.SinceAsync(work, chosen, ct);

            // False until a branch below says otherwise, rather than true until
            // one says not: an exception thrown out of either branch is neither
            // a finished attach nor a report to read `LostLease` off, and
            // defaulting to "owned" would have the `finally` below write a tidy
            // comment and push a pending merge for an increment that never
            // finished.
            var owned = false;
            IncrementReport? report = null;
            try
            {
                if (attach)
                {
                    var code = await AttachAsync(work, model, effort, claim, chosen, entering.Entries, found, built, since, commitSigning, ct);
                    owned = true;

                    // work -i has no LetGo or stall-counting concept - that is
                    // for an unattended loop that would otherwise fail all
                    // night, and there is a person watching this session - so
                    // either outcome is one plain comment, not the report/LetGo
                    // machinery the headless path uses.
                    if (work.Playbook?.IsCheck == true)
                    {
                        var clean = await lifecycle.TreeUnchangedAsync(chosen, entering.Entries, ct);
                        if (!clean)
                        {
                            await runtime.Board.CommentAsync(
                                work.Issue.Key, "This check session left the tree changed, so its verdict was not applied.", ct);
                        }
                        else
                        {
                            try
                            {
                                var applied = await runtime.Board.VerdictAsync(runtime.Checkouts, work.Issue.Key, claim.Token, ct);
                                if (applied is null)
                                    await runtime.Board.CommentAsync(work.Issue.Key, "This check session ended without a verdict.", ct);
                            }
                            catch (HatchException e)
                            {
                                runtime.Say.Complain($"hatch: {work.Issue.Key} - the verdict could not be applied - {e.Message}");
                            }
                        }
                    }

                    return code;
                }

                // Zero for an increment that happened, whatever the session exited
                // with: the report is where "it went badly" is said, and a shell
                // that treated a hard ticket as a broken command would be one more
                // thing an operator has to work around.
                increment = runtime.Increment();

                using var skip = CancellationTokenSource.CreateLinkedTokenSource(ct);
                void OnSkip() => skip.Cancel();
                runtime.Controls.Skipped += OnSkip;
                // Read before the session: a pull request left waiting is this
                // increment's only where it was written at or after this.
                started = runtime.Clock.GetUtcNow();
                try
                {
                    report = await increment.RunAsync(
                        work, chosen.Root, model, effort, quiet, claim, skip.Token, ct, chosen.AddDirs, chosen.Repositories, entering.Entries,
                        found is null ? null : new ConflictRun(found, judge => lifecycle.JudgeAsync(work, chosen, judge)),
                        built is null ? null : new BuildRun(built, judge => lifecycle.JudgeBuildAsync(work.Issue.Key, built, chosen, judge)),
                        work.Playbook?.IsCheck == true ? ct2 => lifecycle.TreeUnchangedAsync(chosen, entering.Entries, ct2) : (Func<CancellationToken, Task<bool>>?)null,
                        runnerName: runtime.RunnerName, incrementNumber: 1, since: since, signing: commitSigning);
                }
                finally
                {
                    runtime.Controls.Skipped -= OnSkip;
                }

                owned = !report.LostLease;
                releaseOutcome = report.ReleaseOutcome;
                releaseReason = report.ReleaseReason;
                releaseSessionId = report.SessionId;
                releaseFailure = report.ReleaseFailure;
                return 0;
            }
            finally
            {
                owned &= !claim.LostToOthers;
                var limit = report?.UsageLimitResetAt is { } resetAt
                    ? new UsageLimitInfo(resetAt, report.UsageLimitResetKnown, report.SessionId, report.UsageLimitPassed)
                    : null;
                var preempted = report is { Preempted: true }
                    ? new PreemptionInfo(report.PreemptedKey!, report.PreemptedTitle!, report.SessionId)
                    : null;
                var modelRefusal = report is { Unservable: true }
                    ? new ModelRefusalInfo(report.UnservableModel!, report.UnservableUntil, report.SessionId)
                    : null;
                var left = await lifecycle.LeaveAsync(
                    work, chosen, owned, CancellationToken.None, limit, preempted, modelRefusal: modelRefusal,
                    entered: entering.Entries, signing: commitSigning);

                // A pull request this increment left written and waiting is the
                // forge failing this runner - see GoToWork, which reads it the same way.
                if (started is { } began) releaseFailure ??= Lifecycle.ForgeFailure(left.Waiting, runtime.RunnerName, began);

                // Something happened - the ticket moved into review, or a
                // conflict resolved, or a build fix pushed, on a branch judged
                // by origin rather than the column - and nobody can find a
                // pull request for it. Never also a stall: the two guards'
                // conditions are mutually exclusive by construction.
                var trunkLanding = work.Landing == Landings.Trunk;
                if (report is not null
                    && (report.Moved || report.Resolved || report.FixPushed)
                    && report.EndedInReview
                    && (trunkLanding ? !left.HasLanding : left.BranchOnOrigin && !left.HasPullRequest && !left.HasWaitingPullRequest))
                {
                    releaseOutcome = await Unpublished.RefuseAsync(
                        runtime.Board, runtime.Say, report, entering.Entries, work.LetGo, trunkLanding, runtime.Adapter, CancellationToken.None);
                }

                // Every opening banner has a closing one - null only for the
                // attach path, which prints its own header and has no report to
                // close with; a person is sitting at that session.
                if (report is not null)
                    runtime.Say.Lines(Banner.Closing(report, Readout.OneLine(runtime.Readout.Snapshot().UsageWindows)));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // One failed increment, not an unhandled crash: whatever stage this
            // was in - picking, claiming, the reset, the recheck, the branch
            // switch, or the session itself - the tree has already gone back to
            // the trunk by now, by the same `finally` that runs on every other
            // way out of the inner try above, or was never moved off it to
            // begin with. A ticket picked by the walk rather than named names
            // itself through the claim it had already taken when it fell over.
            var ticketKey = work?.Issue.Key ?? (e as PickFailedException)?.Key ?? key;
            var cause = e is PickFailedException { InnerException: { } inner } ? inner : e;
            var why = $"{cause.GetType().Name}: {cause.Message}";

            runtime.Say.Complain(ticketKey is { Length: > 0 }
                ? $"hatch: {ticketKey} - the runner failed, and is letting it go - {why}"
                : $"hatch: the runner failed, before a ticket was settled on - {why}");

            if (ticketKey is { Length: > 0 })
                await LetGo.CommentAsync(runtime.Board, runtime.Say, runtime.Adapter, ticketKey, why, increment?.SessionId, CancellationToken.None);

            // The runner fell over rather than the increment running to a
            // verdict, so the claim (where one was ever held) goes back the
            // same way any other stall does.
            releaseOutcome = ClaimOutcomes.Dropped;
            releaseReason = ClaimLostReasons.Error;
            releaseSessionId = increment?.SessionId;
            releaseFailure = null;

            return 1;
        }
        finally
        {
            runtime.Unsigned.Clear();
            if (claim is not null) await claim.ReleaseAsync(releaseOutcome, releaseReason, releaseSessionId, releaseFailure);
        }
    }

    /// <summary>
    /// The same ticket, the same playbook, the same budget, in a session
    /// somebody is sitting in front of - claimed for as long as it runs, and
    /// released when it ends.
    /// </summary>
    /// <remarks>
    /// Its lost-lease sentinel is written and never acted on: there is a person
    /// in front of that terminal, and killing their session out from under them
    /// is not the heartbeat's call.
    /// </remarks>
    private async Task<int> AttachAsync(
        WorkDto work, string model, string effort, Claim claim, Checkouts.Choice chosen,
        IReadOnlyList<BranchEntry> branches, Rechecked? conflict, BuildFound? build,
        IReadOnlyList<RepoSince> since, CommitSigning signing, CancellationToken ct)
    {
        runtime.Say.Line($"hatch: {work.Issue.Key} [{work.Issue.Type}] {work.Issue.Title}");
        runtime.Say.Line(
            work.Kind == WorkKinds.Conflicts ? $"hatch: {model}, effort {effort}, {work.FromStatus.Name}, {Conflicts.Words(work.Issue)}"
            : work.Kind == WorkKinds.Build ? $"hatch: {model}, effort {effort}, {work.FromStatus.Name}, {Builds.Words(work.Issue)}"
            : $"hatch: {model}, effort {effort}, {work.FromStatus.Name} -> {work.ToStatus?.Name}");
        var rules = work.Playbook?.DeniedTools;
        runtime.Say.Line(rules is { Count: > 0 }
            ? $"hatch:   tools: denied {string.Join(", ", rules)}"
            : "hatch:   tools: all");
        if (Prompt.OverrideLine(work, model, effort) is { } chose) runtime.Say.Line($"hatch:   {chose}");
        runtime.Say.Line("");

        // The prompt carries what was said to the agent, so it is read. Nothing
        // here declares hooks: a person is in that session, and they can say
        // it to the agent themselves.
        await runtime.Increment().MarkSaidAsync(work, ct);

        return await runtime.Sessions.AttachAsync(
            new SessionRequest(chosen.Root, model, effort, Prompt.Compose(work, chosen.Repositories, branches, conflict, build, since, signing), Quiet: false, chosen.AddDirs,
                DeniedTools: work.Playbook?.DeniedTools ?? [], Settings: runtime.Settings)
            {
                Unsigned = signing is { State: Signing.Fails, Allows: true },
                Issue = work.Issue.Key,
            },
            ct);
    }

    /// <summary>
    /// Whether the dispatch says no agent should be spawned - and if so, why, in
    /// the server's own sentence.
    /// </summary>
    /// <remarks>
    /// A refusal that names a question prints the question. Being told a ticket
    /// is blocked and then having to go and ask what by is two round trips for
    /// something already in hand.
    /// </remarks>
    private bool Refuse(WorkDto work)
    {
        if (work.Blocked is not { Length: > 0 } why) return false;

        runtime.Say.Complain($"hatch: {work.Issue.Key} - {why}");

        // The refusal may be the repository fold, which names the repository
        // and not how to get a checkout of it: a runner that holds none of the
        // primary and will not clone has three ways to one, said here before
        // anything is claimed.
        if (runtime.Settings.Workspace is null
            && Checkouts.Choose(work.Repositories, runtime.Checkouts, runtime.Root, runtime.Settings.BaseBranch) is null)
        {
            var primary = work.Repositories.First(r => r.Primary).Remote;
            runtime.Say.Complain(
                $"hatch:   run it inside a checkout of {primary}, name one with --repo, or give a --workspace to clone into.");
        }

        var open = work.Questions.Where(q => q.Answers.Count == 0 && q.AskedAgain is null).ToList();
        if (open.Count > 0)
        {
            runtime.Say.Complain("");
            foreach (var line in Questions.Draw(open, runtime.Board.Client.Origin)) runtime.Say.Complain(line);
            runtime.Say.Complain($"  hatch answer {work.Issue.Key}");
            runtime.Say.Complain($"  {runtime.Board.Client.Origin}/issues/{work.Issue.Key}");
        }

        return true;
    }

    /// <summary>
    /// Whether this row is one this agent cannot take - pinned to another
    /// agent's model, where the flag, when given, is the whole answer to
    /// "what model" since it beats the playbook the same way it does
    /// everywhere else named is resolved; or carrying denied-tools rules this
    /// agent's adapter cannot honour; or pinned to a model its server has not
    /// pulled; or pinned to a model the runner has stopped offering.
    /// </summary>
    private bool RefuseRow(WorkDto work, string? model)
    {
        if (Picker.WrongAgent(model ?? work.Playbook?.Model, runtime.Settings.Agent, runtime.Families) is { } why)
        {
            runtime.Say.Complain($"hatch: {work.Issue.Key} - {why}");
            return true;
        }

        if (!runtime.Adapter.CanDeny(work.Playbook?.DeniedTools ?? [], out var denied))
        {
            runtime.Say.Complain($"hatch: {work.Issue.Key} - {denied}");
            return true;
        }

        if (!runtime.Adapter.CanServe(model ?? work.Playbook?.Model, out var unserved))
        {
            runtime.Say.Complain($"hatch: {work.Issue.Key} - {unserved}");
            return true;
        }

        if (runtime.Narrowing.Refusal(model ?? work.Playbook?.Model, runtime.Settings.Agent, runtime.Clock.GetUtcNow(), runtime.Clock) is { } narrowed)
        {
            runtime.Say.Complain($"hatch: {work.Issue.Key} - {narrowed}");
            return true;
        }

        return false;
    }
}
