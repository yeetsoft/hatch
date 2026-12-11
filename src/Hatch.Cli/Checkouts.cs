using System.ComponentModel;
using System.Diagnostics;

namespace Hatch.Cli;

/// <summary>
/// One checkout this runner serves: its path, the <c>origin</c> remote it
/// declares itself with, and whether it is the one the process is standing in.
/// </summary>
/// <param name="Remote">
/// Null for a standing checkout with no <c>origin</c> configured - it is still
/// declared, as standing, just with nothing to match a project's binding
/// against.
/// </param>
public sealed record CheckoutEntry(string Path, string? Remote, bool Standing);

/// <summary>
/// Which checkouts a runner serves, and which tree a dispatch resolves to.
/// </summary>
public static class Checkouts
{
    /// <summary>
    /// The standing checkout, if there is one, followed by every named path -
    /// resolved, deduplicated, and validated before any of it is claimed or
    /// locked.
    /// </summary>
    /// <param name="standingRoot">
    /// The checkout the process is standing in, or null where there is none -
    /// a loop with no checkout of its own, served entirely by <paramref
    /// name="named"/>.
    /// </param>
    /// <param name="named">
    /// Every other checkout this runner serves, in the order named - from
    /// <c>--repo</c> or <c>HATCH_REPOS</c>.
    /// </param>
    /// <returns>
    /// False, with <paramref name="checkouts"/> empty and <paramref
    /// name="refusal"/> naming the path, the moment a named path does not
    /// exist, is not a checkout, or has no <c>origin</c> - before anything is
    /// locked or claimed.
    /// </returns>
    /// <param name="workspace">
    /// A directory this runner owns entirely - where <see cref="Clones"/>
    /// clones what the board binds, and where a clone from an earlier
    /// incarnation is found again rather than cloned twice. Null for a runner
    /// with none, which is every one before HA-19.
    /// </param>
    /// <param name="lazyWorkspace">
    /// True where the workspace was defaulted rather than asked for: one that
    /// does not exist yet is then left uncreated and unwalked, since nothing
    /// has been cloned into it and a command that clones nothing should not
    /// leave a directory behind.
    /// </param>
    /// <param name="strays">
    /// Every top-level entry under <paramref name="workspace"/> that is not
    /// itself a checkout and holds no checkout anywhere beneath it - printed
    /// rather than refused on, since a workspace a person also drops other
    /// things into is not this runner's mistake to make fatal.
    /// </param>
    public static bool TryDiscover(
        string? standingRoot,
        IReadOnlyList<string> named,
        string? workspace,
        out IReadOnlyList<CheckoutEntry> checkouts,
        out IReadOnlyList<string> strays,
        out string refusal,
        bool lazyWorkspace = false)
    {
        var found = new List<CheckoutEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var strayList = new List<string>();
        refusal = "";
        checkouts = [];
        strays = [];

        if (standingRoot is not null)
        {
            found.Add(new CheckoutEntry(standingRoot, Origin(standingRoot), Standing: true));
            seen.Add(Checkout.Canonical(standingRoot));
        }

        foreach (var path in named)
        {
            var canonical = Checkout.Canonical(path);
            if (!seen.Add(canonical)) continue;

            if (!IsCheckout(path, out refusal))
            {
                checkouts = [];
                return false;
            }

            var origin = Origin(path);
            if (origin is null)
            {
                refusal = $"hatch: {path} - has no origin remote, so a project's binding could never match it";
                return false;
            }

            found.Add(new CheckoutEntry(path, origin, Standing: false));
        }

        if (workspace is not null)
        {
            var others = standingRoot is null ? named : (IReadOnlyList<string>)[standingRoot, .. named];

            // Path arithmetic, so it runs whether or not the directory exists:
            // a checkout that contains a workspace not yet made is the same two
            // owners of one path as one that contains a workspace already there.
            if (!OverlapsCheckout(workspace, others, out refusal)) return false;
        }

        if (workspace is not null && !(lazyWorkspace && !Directory.Exists(workspace)))
        {
            if (!EnsureWorkspace(workspace, out refusal)) return false;

            foreach (var top in Directory.EnumerateDirectories(workspace))
            {
                var here = WalkForCheckouts(top).ToList();
                if (here.Count == 0)
                {
                    strayList.Add(top);
                    continue;
                }

                foreach (var dir in here)
                {
                    var canonical = Checkout.Canonical(dir);
                    if (!seen.Add(canonical)) continue;

                    // No refusal on a missing origin here, unlike a named path: a
                    // stray `git init` under the workspace is still served, just
                    // unmatchable - the same as a standing checkout with none.
                    found.Add(new CheckoutEntry(dir, Origin(dir), Standing: false));
                }
            }
        }

        checkouts = found;
        strays = strayList;
        return true;
    }

    /// <summary>
    /// <see cref="TryDiscover"/> for a run, which is the one place a workspace
    /// nobody asked for gives way. A defaulted workspace is dropped, and the run
    /// carries on without cloning, where it conflicts with a checkout the run
    /// stands in or names (<paramref name="note"/> stays null for a checkout
    /// that is simply one of its clones, which is the ordinary case of a
    /// session running <c>hatch</c> from inside one) or where it cannot be
    /// written (said in <paramref name="note"/>, since cloning is then off for
    /// a reason the person did not choose). Nothing else is swallowed: a bad
    /// <c>--repo</c> is still a refusal, and a workspace somebody asked for is
    /// held to every check.
    /// </summary>
    /// <param name="defaulted">Whether <paramref name="workspace"/> is the default and not a choice.</param>
    /// <param name="workspaceUsed">The workspace this run serves - <paramref name="workspace"/>, or null where it gave way.</param>
    /// <param name="note">A sentence for the person where cloning was turned off for them, otherwise null.</param>
    public static bool TryDiscoverServing(
        string? standingRoot,
        IReadOnlyList<string> named,
        string? workspace,
        bool defaulted,
        out IReadOnlyList<CheckoutEntry> checkouts,
        out IReadOnlyList<string> strays,
        out string refusal,
        out string? workspaceUsed,
        out string? note)
    {
        note = null;
        workspaceUsed = workspace;

        if (defaulted && workspace is not null)
        {
            var others = standingRoot is null ? named : (IReadOnlyList<string>)[standingRoot, .. named];
            // Strict: a defaulted workspace gives way to a clone too, quietly,
            // so a run that was never told about a workspace never serves one.
            if (!OverlapsCheckout(workspace, others, out var overlap, allowClones: false))
            {
                workspaceUsed = null;

                // Only a checkout that holds the workspace is worth saying: one
                // inside it is a clone, and being in a clone is not a problem.
                var ws = Checkout.Canonical(workspace);
                if (others.Any(o => Checkout.Canonical(o) is var c && (c == ws || IsAncestor(c, ws))))
                    note = $"{overlap}; this run will not clone";
            }
            else if (Directory.Exists(workspace) && !EnsureWorkspace(workspace, out var unwritable))
            {
                workspaceUsed = null;
                note = $"{unwritable}; this run will not clone";
            }
        }

        return TryDiscover(
            standingRoot, named, workspaceUsed, out checkouts, out strays, out refusal,
            lazyWorkspace: defaulted);
    }

    /// <summary>
    /// The directory a run is named for: the standing checkout if there is one,
    /// else the first checkout the run was named (not one discovered under the
    /// served <paramref name="workspace"/>), else the workspace, else
    /// <paramref name="fallback"/>. A clone found under the workspace never
    /// counts, or the record key would change the night after the first clone.
    /// </summary>
    public static string NamingRoot(IReadOnlyList<CheckoutEntry> checkouts, string? workspace, string fallback)
    {
        if (checkouts.FirstOrDefault(c => c.Standing) is { } standing) return standing.Path;
        var named = checkouts.FirstOrDefault(c => workspace is null || !IsUnder(workspace, c.Path));
        return named?.Path ?? workspace ?? fallback;
    }

    /// <summary>Whether <paramref name="path"/> lies under <paramref name="directory"/>.</summary>
    public static bool IsUnder(string directory, string path) =>
        IsAncestor(Checkout.Canonical(directory), Checkout.Canonical(path));

    /// <summary>Whether <paramref name="other"/> lies at least three segments below <paramref name="ws"/> - the depth of <c>host/owner/repo</c>. Both canonical.</summary>
    private static bool IsCloneShaped(string ws, string other) =>
        IsAncestor(ws, other)
        && other[(ws.Length + 1)..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length >= 3;

    private static bool IsAncestor(string a, string b) => b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Every checkout under <paramref name="dir"/>, not descending into one found.</summary>
    private static IEnumerable<string> WalkForCheckouts(string dir)
    {
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            if (Directory.Exists(Path.Combine(sub, ".git")) || File.Exists(Path.Combine(sub, ".git")))
            {
                yield return sub;
                continue;
            }

            foreach (var nested in WalkForCheckouts(sub)) yield return nested;
        }
    }

    /// <summary>Where a clone of <paramref name="canonical"/> lives under <paramref name="workspace"/>.</summary>
    public static string PathFor(string workspace, string canonical)
    {
        var segments = canonical.Split('/');
        segments[0] = segments[0].Replace(':', '_'); // a port's ':' - Windows will not take one in a name
        return Path.Combine([workspace, .. segments]);
    }

    /// <summary>The reverse of <see cref="PathFor"/> - test-only today, kept for symmetry.</summary>
    public static string CanonicalFor(string workspace, string path)
    {
        var relative = Path.GetRelativePath(workspace, path).Replace(Path.DirectorySeparatorChar, '/');
        var slash = relative.IndexOf('/');
        var host = slash < 0 ? relative : relative[..slash];
        return host.Replace('_', ':') + (slash < 0 ? "" : relative[slash..]);
    }

    /// <summary>
    /// Whether <paramref name="path"/> can be made into a directory a clone may
    /// be written under - created if it does not exist, and proved writable.
    /// </summary>
    public static bool EnsureWorkspace(string path, out string refusal)
    {
        refusal = "";
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, $".hatch-write-check-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            refusal = $"hatch: {path} - could not be created, or is not writable";
            return false;
        }
    }

    /// <summary>
    /// Two owners of one path: a clone under a tree being reset, or a tree under a directory of clones.
    /// With <paramref name="allowClones"/>, a checkout at the depth a clone sits at
    /// (<see cref="PathFor"/>: host, owner and repository, so at least three segments
    /// below the workspace) is one of the workspace's own clones and is no overlap -
    /// a session the loop starts stands in one. A checkout directly under the
    /// workspace, one that holds it, or the workspace itself still is.
    /// </summary>
    public static bool OverlapsCheckout(string workspace, IReadOnlyList<string> others, out string refusal, bool allowClones = true)
    {
        var ws = Checkout.Canonical(workspace);
        foreach (var raw in others)
        {
            var other = Checkout.Canonical(raw);
            if (allowClones && IsCloneShaped(ws, other)) continue;
            if (other == ws || IsAncestor(ws, other) || IsAncestor(other, ws))
            {
                refusal = $"hatch: {workspace} and {raw} - one contains the other, and a clone under a tree being " +
                           "reset (or a tree under a directory of clones) is two owners of one path";
                return false;
            }
        }

        refusal = "";
        return true;
    }

    /// <summary>
    /// Whether a path exists and carries a <c>.git</c> - the one check
    /// <c>hatch config --repo</c> makes before it writes a path down, and the
    /// first two <see cref="TryDiscover"/> makes before it ever asks for an
    /// origin.
    /// </summary>
    public static bool IsCheckout(string path, out string refusal)
    {
        if (!Directory.Exists(path))
        {
            refusal = $"hatch: {path} - no such directory";
            return false;
        }

        if (!Directory.Exists(Path.Combine(path, ".git")) && !File.Exists(Path.Combine(path, ".git")))
        {
            refusal = $"hatch: {path} - not a checkout, there is no .git here";
            return false;
        }

        refusal = "";
        return true;
    }

    /// <summary>
    /// <c>git rev-parse --show-toplevel</c>: the root of the checkout
    /// <paramref name="dir"/> lies in, or null where there is none to find - no
    /// git on <c>PATH</c>, or not inside a checkout.
    /// </summary>
    internal static string? Toplevel(string dir)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir };
        start.ArgumentList.Add("rev-parse");
        start.ArgumentList.Add("--show-toplevel");

        var result = GitProcess.Run(start);
        return result.Ok && result.Out.Trim().Length > 0 ? Path.GetFullPath(result.Out.Trim()) : null;
    }

    /// <summary>
    /// <c>git remote get-url origin</c>, swallowing every way that can fail: no
    /// git on <c>PATH</c>, no <c>.git</c> here, no remote named <c>origin</c>.
    /// A checkout without one is still a checkout - just not one a project's
    /// binding can ever match.
    /// </summary>
    internal static string? Origin(string root)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = root };
        start.ArgumentList.Add("remote");
        start.ArgumentList.Add("get-url");
        start.ArgumentList.Add("origin");

        var result = GitProcess.Run(start);
        return result.Ok && result.Out.Trim().Length > 0 ? result.Out.Trim() : null;
    }

    /// <summary>
    /// One repository the project binds, resolved against the checkouts this
    /// runner holds - for the prompt's own <c>## Repositories</c> section, which
    /// names every one the project binds whether or not this runner has it.
    /// </summary>
    /// <param name="Path">Null where this runner holds no checkout of it.</param>
    public sealed record RepositoryLine(string? Path, string Remote, bool Primary, string? BaseBranch);

    /// <summary>Where a dispatch spawns, what it resets first, and what the prompt names.</summary>
    /// <param name="Root">The checkout the session is spawned in.</param>
    /// <param name="AddDirs">Every other matched checkout, for <c>--add-dir</c>.</param>
    /// <param name="Resets">Every matched checkout, in the project's own order, with the base branch to reset each to.</param>
    /// <param name="Repositories">Every bound repository, matched or not - empty for an unbound project.</param>
    public sealed record Choice(
        string Root,
        IReadOnlyList<string> AddDirs,
        IReadOnlyList<(string Path, string? BaseBranch)> Resets,
        IReadOnlyList<RepositoryLine> Repositories);

    /// <summary>
    /// One checkout a verdict is taken in, and what to report it under.
    /// </summary>
    /// <param name="Remote">
    /// The checkout's <c>origin</c> as it spells it - the name a verdict is put
    /// under, for the board to canonicalise. Null for a standing checkout with
    /// no origin, which has nothing to report under.
    /// </param>
    /// <param name="Canonical">
    /// The board's own identity for the repository, where the project binds it.
    /// Null for a project that binds nothing, where the board has none to give.
    /// </param>
    /// <param name="PlaybookFilePath">
    /// The repository's own <see cref="WorkRepositoryDto.PlaybookFilePath"/>,
    /// passed to <see cref="IWorkspace.Check"/> for this checkout. Null for the
    /// standing checkout, which binds no repository to carry one.
    /// </param>
    public sealed record Polled(string Path, string? BaseBranch, string? Remote, string? Canonical, string? PlaybookFilePath = null);

    /// <summary>
    /// Every checkout of this runner's that a poll of the issue looks in: each
    /// bound repository it holds - not only the primary, because the board
    /// records a verdict per repository - or, for a project that binds nothing,
    /// the standing checkout.
    /// </summary>
    /// <remarks>
    /// The same matching <see cref="Choose"/> does, and for the same reason it
    /// is not written a second way: the board's own <c>MatchedRemote</c> first,
    /// the first checkout for a remote two of them share. What differs is that
    /// nothing here needs the primary: a runner that holds only the second of
    /// two repositories can still say whether the branch conflicts in it.
    /// </remarks>
    public static IReadOnlyList<Polled> ToPoll(
        IReadOnlyList<WorkRepositoryDto> repositories,
        IReadOnlyList<CheckoutEntry> checkouts,
        string? standingBaseBranch)
    {
        if (repositories.Count == 0)
            return checkouts.FirstOrDefault(c => c.Standing) is { } standing
                ? [new Polled(standing.Path, standingBaseBranch, standing.Remote, null)]
                : [];

        var byRemote = checkouts.Where(c => c.Remote is not null)
            .GroupBy(c => c.Remote!).ToDictionary(g => g.Key, g => g.First());

        var found = new List<Polled>();
        foreach (var r in repositories)
        {
            var matched = r.MatchedRemote is { } m && byRemote.TryGetValue(m, out var byDeclared)
                ? byDeclared
                : byRemote.GetValueOrDefault(r.Remote);
            if (matched is null) continue;

            found.Add(new Polled(
                matched.Path,
                matched.Standing ? standingBaseBranch ?? r.BaseBranch : r.BaseBranch,
                matched.Remote,
                r.Canonical,
                r.PlaybookFilePath));
        }

        return found;
    }

    /// <summary>
    /// The checkout a pull request's own repository is held in - or null when
    /// the url names a bound repository this runner holds no checkout of, which
    /// is a skip, since another runner may hold it.
    /// </summary>
    /// <remarks>
    /// The url is folded to <c>host[:port]/path</c>, lowercased and without its
    /// scheme, and only tested for starting with a bound repository's
    /// <see cref="WorkRepositoryDto.Canonical"/> and a slash - the slash keeps
    /// <c>o/r</c> from matching <c>o/r-two</c>. The board's own identity rule is
    /// not written a second way here. A url that names none of them - one that
    /// does not parse, or a host the board spells differently, such as an ssh
    /// alias - falls back to the first checkout <paramref name="polled"/>
    /// holds, which is what every caller did before the url was consulted.
    /// </remarks>
    public static Polled? ForPullRequest(
        string url, IReadOnlyList<WorkRepositoryDto> repositories, IReadOnlyList<Polled> polled)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var folded = $"{uri.Authority}{uri.AbsolutePath}".ToLowerInvariant();
            foreach (var r in repositories)
            {
                if (folded.StartsWith(r.Canonical.ToLowerInvariant() + "/", StringComparison.Ordinal))
                    return polled.FirstOrDefault(p => p.Canonical == r.Canonical);
            }
        }

        return polled.FirstOrDefault();
    }

    /// <summary>
    /// Where to spawn an unbound project's dispatch, or one bound to
    /// repositories this runner holds - or null when the primary matched
    /// nothing this runner has, which is the caller's cue to treat the ticket
    /// as having changed under it: the queue said otherwise a moment before.
    /// </summary>
    public static Choice? Choose(
        IReadOnlyList<WorkRepositoryDto> repositories,
        IReadOnlyList<CheckoutEntry> checkouts,
        string standingRoot,
        string? standingBaseBranch)
    {
        if (repositories.Count == 0)
            return new Choice(standingRoot, [], [(standingRoot, standingBaseBranch)], []);

        // GroupBy rather than ToDictionary: two checkouts can now share one
        // remote - two clones of the same repository named on one runner -
        // which was impossible when the only source was the standing checkout.
        // The first survivor wins, in discovery's own order (standing, then
        // named in the order given), which is the sensible one.
        var byRemote = checkouts.Where(c => c.Remote is not null)
            .GroupBy(c => c.Remote!).ToDictionary(g => g.Key, g => g.First());

        // A binding's matched checkout: the server's own MatchedRemote first,
        // matched against what it declared - or, for a checkout this pass
        // itself just cloned, which the server never saw, one whose raw Remote
        // happens to equal this binding's own. Safe because a pre-existing
        // checkout whose raw .Remote equalled a binding's Remote exactly would
        // already have MatchedRemote set by the server; the raw fallback can
        // only ever resolve a checkout this pass just cloned.
        CheckoutEntry? Match(WorkRepositoryDto r) =>
            r.MatchedRemote is { } m && byRemote.TryGetValue(m, out var byDeclared)
                ? byDeclared
                : byRemote.TryGetValue(r.Remote, out var byRaw) ? byRaw : null;

        var primary = repositories.Single(r => r.Primary);
        if (Match(primary) is null) return null;

        // HATCH_BASE_BRANCH beats a binding's own BaseBranch, but only for the
        // checkout it has always applied to - the standing one - wherever that
        // checkout sits in the project's own order. Everywhere else, the
        // binding's BaseBranch is what Workspace.Prepare() resets to, falling
        // back to origin/HEAD there when it too is null.
        var lines = repositories.Select(r =>
        {
            var matched = Match(r);
            var baseBranch = matched is { Standing: true } ? standingBaseBranch ?? r.BaseBranch : r.BaseBranch;
            return new RepositoryLine(matched?.Path, r.Remote, r.Primary, baseBranch);
        }).ToList();

        var root = lines.First(l => l.Primary).Path!;
        var addDirs = lines.Where(l => !l.Primary && l.Path is not null).Select(l => l.Path!).ToList();
        var resets = lines.Where(l => l.Path is not null).Select(l => (l.Path!, l.BaseBranch)).ToList();
        return new Choice(root, addDirs, resets, lines);
    }
}
