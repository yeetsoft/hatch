using System.Diagnostics;

namespace Hatch.Cli;

/// <summary>What a reset came to, and what the loop should do about it.</summary>
public enum Reset
{
    /// <summary>The tree is on the trunk, at the remote's tip.</summary>
    Ready,

    /// <summary>Something transient - the fetch did not answer. Worth asking again.</summary>
    Later,

    /// <summary>Something that will not fix itself. Worth stopping for.</summary>
    Never,

    /// <summary>
    /// A merge in progress is why the tree could not be made current - the
    /// runner's own that would not abort, or somebody else's. Worth stopping
    /// for, same as <see cref="Never"/>, until a caller learns to tell the two
    /// apart.
    /// </summary>
    Merging,
}

/// <summary>
/// Making the tree current, behind an interface - so that the order a pass does
/// things in can be asserted without a repository, a remote and a network. That
/// order is the point: the ticket is claimed before the fetch, and the lease is
/// given back even when the fetch is what went wrong.
/// </summary>
public interface IWorkspace
{
    /// <param name="stash">
    /// Whether a dirty tree is stashed, which is what an unattended loop does,
    /// or refused with a sentence naming the files, which is what a person
    /// running one increment by hand is owed.
    /// </param>
    Reset Prepare(bool stash = true);

    /// <summary>
    /// Put the tree on the issue's branch on origin, with the trunk merged in -
    /// or leave it on the trunk and say what the session is to cut. Called with
    /// the tree already on the trunk.
    /// </summary>
    /// <param name="answer">A person's answer to which of several branches to use, if one has been given.</param>
    /// <param name="trunkLanding">This project lands work on the trunk rather than a branch per issue.</param>
    /// <param name="prefer">The branch the recorded pull request is on, taken where several branches would do.</param>
    BranchEntry Enter(string key, string title, string? answer, bool trunkLanding = false, string? prefer = null);

    /// <summary>What <see cref="Enter"/> would do, read from the refs as they stand. Changes nothing, and fetches nothing.</summary>
    BranchEntry Plan(string key, string title, string? answer, bool trunkLanding = false, string? prefer = null);

    /// <summary>
    /// What origin has for a key, from the refs as they stand: an unmerged branch,
    /// only branches already in the trunk, or nothing. Asked of a task that
    /// shares its story's branch, to see whether its own branch or its story's
    /// has been overtaken. Changes nothing, and fetches nothing.
    /// </summary>
    BranchPresence Presence(string key);

    /// <summary>
    /// Leave the tree the way the next increment expects to find it: nothing
    /// half-done, nothing uncommitted, on the trunk - with what was found
    /// along the way said as lines for the ticket.
    /// </summary>
    /// <param name="syncPullRequest">The issue has a pull request, so its branch on origin is brought up to date with the trunk.</param>
    /// <param name="recordedBranch">The head branch the issue's contribution recorded, in place of a branch named for the key.</param>
    /// <param name="carry">
    /// How this checkout was entered and how commits here are signed, so the
    /// readme step can tell a session that only read from one that pushed, and
    /// sign the commit it makes the way every other commit here is signed. Null
    /// skips the step entirely - a caller with nothing to say about entry.
    /// </param>
    Leaving Leave(string key, bool syncPullRequest, string? recordedBranch = null, Carrying? carry = null);

    /// <summary>
    /// Put the tree right after a conversation held the machine (HA-3605): half-done work aborted, an
    /// uncommitted tree stashed, a branch named for a ticket pushed, local trunk commits kept on a branch,
    /// and the tree back on the trunk. Asks nothing of a pull request. Answers a line for each thing done
    /// or found.
    /// </summary>
    /// <param name="left">What left the tree as it was - "takeover" - worded into the stash's message.</param>
    IReadOnlyList<string> GiveBack(string left);

    /// <summary>
    /// The trunk's name and every branch on origin, from one <c>ls-remote</c> -
    /// or null when origin does not answer. Fetches nothing, and touches no
    /// branch or tree.
    /// </summary>
    RemoteHeads? Heads();

    /// <summary>
    /// Every remote-tracking ref made current, and nothing else: the fetch
    /// <see cref="Prepare"/> makes, without moving the tree. False when origin
    /// did not answer.
    /// </summary>
    bool Fetch();

    /// <summary>
    /// Whether origin's <paramref name="branch"/> still holds <paramref name="sha"/>: at it, past it (a
    /// descendant), gone, or moved off it. Reads origin with <c>ls-remote</c> and fetches only when the tip
    /// differs, to tell a descendant from a rewrite. Moves no branch and no tree.
    /// </summary>
    BranchHolding BranchHolds(string branch, string sha);

    /// <summary>
    /// Whether <paramref name="sha"/> is on origin's <paramref name="trunk"/>, read
    /// from the refs as they stand - a sha that does not resolve is
    /// <c>(null, false)</c>. Does not fetch.
    /// </summary>
    (string? Full, bool OnTrunk) ResolveOnTrunk(string sha, string trunk);

    /// <summary>
    /// Whether the issue's branch on origin still merges with the trunk on
    /// origin, read from the refs as they stand. Does not fetch, and touches no
    /// worktree or index. Null when it cannot be said.
    /// </summary>
    Verdict? Check(string key, string? playbookFilePath = null, string? recordedBranch = null);

    /// <summary>
    /// A path's exact bytes, read from the refs as they stand - does not fetch;
    /// the caller brings <c>origin/&lt;trunk&gt;</c> current first.
    /// </summary>
    BlobRead ReadBlob(string trunk, string path);

    /// <summary>
    /// Whether the tree is exactly as a check session was given it: nothing
    /// uncommitted, and <c>HEAD</c> still at <paramref name="head"/> - which is
    /// <see cref="BranchEntry.Head"/>, what <see cref="Enter"/> left it at, not
    /// <see cref="BranchEntry.Sha"/>, which is where the branch stood before
    /// the trunk was merged forward into it.
    /// </summary>
    bool TreeUnchanged(string head);

    /// <summary>
    /// The trunk into the issue's branch on origin, when it is not there
    /// already - fetching first, so the answer is about origin's branch as it
    /// is now.
    /// </summary>
    Synced Sync(string key, string? recordedBranch = null);

    /// <summary>
    /// Back on the trunk and nothing else - what an increment whose lease went
    /// to another runner is owed, which is not the writes <see cref="Leave"/> makes.
    /// </summary>
    void Return();

    /// <summary>
    /// Commits everything in the tree, untracked files included, onto the
    /// issue's branch - cutting it first if the tree is still on the trunk -
    /// and pushes it to origin, with no force. Called only when a session ended
    /// because its Claude account ran out of usage: the one place a runner
    /// pushes a session's uncommitted work for it - committing it first, which
    /// <see cref="Leave"/>'s backstop push of commits already made does not -
    /// because green-before-pushed is not a session's to judge once it can no
    /// longer say so. Called before <see cref="Leave"/>, which then finds a clean
    /// tree.
    /// </summary>
    LimitPushed PushForLimit(string key, string title);

    /// <summary>
    /// What <paramref name="branch"/> changes relative to the trunk, as
    /// <c>git diff --stat</c> would print it - best-effort, and null wherever it
    /// cannot be read rather than thrown.
    /// </summary>
    string? DiffStat(string branch);

    /// <summary>
    /// The commits that landed on origin's trunk after <paramref name="at"/> to each
    /// of <paramref name="paths"/>, newest first and capped - best-effort, empty
    /// wherever git cannot say rather than thrown.
    /// </summary>
    IReadOnlyList<PathCommits> Since(DateTimeOffset at, IReadOnlyList<string> paths);

    /// <summary>
    /// Clears a merge in progress, trying <c>git merge --abort</c>, then
    /// <c>git reset --merge</c>, then <c>git reset --hard</c> - stopping at the
    /// first that takes. Never deletes a branch, moves a branch, or touches a
    /// commit.
    /// </summary>
    ForcedAbort AbortMerge();

    /// <summary>
    /// What the last <see cref="Prepare"/> found blocking it, when it answered
    /// <see cref="Reset.Merging"/> - null on every other answer.
    /// </summary>
    MergeBlock? MergeBlocked { get; }
}

/// <summary>What <see cref="IWorkspace.BranchHolds"/> found of a branch on origin and the commit it was written at.</summary>
public enum BranchHolding
{
    /// <summary>The branch is at the sha, or past it.</summary>
    Holds,

    /// <summary>Origin has no such branch.</summary>
    Gone,

    /// <summary>The branch is somewhere that does not contain the sha.</summary>
    Moved,

    /// <summary>Origin did not answer, so nothing is said.</summary>
    Unknown,
}

/// <summary>What came of pushing a session's work after its account ran out of usage.</summary>
public enum LimitPush
{
    /// <summary>Nothing had changed - no reason to cut a branch nobody's work would be on.</summary>
    Nothing,

    Pushed,

    /// <summary>Something would not go - named in <see cref="LimitPushed.Why"/>. The work stays on this machine.</summary>
    Refused,
}

/// <param name="Branch">The issue's branch, cut if it did not exist - null only for <see cref="LimitPush.Nothing"/> off the trunk.</param>
/// <param name="Sha">
/// The local commit's sha, once there is one - on <see cref="LimitPush.Pushed"/>,
/// and on the <see cref="LimitPush.Refused"/> whose commit went through and only
/// the push itself did not. Null everywhere nothing has been committed yet.
/// </param>
public sealed record LimitPushed(LimitPush Outcome, string? Branch, string? Sha, string? Why);

/// <summary>
/// The slate every increment starts on: the trunk, as the remote has it now.
/// </summary>
/// <remarks>
/// <para>This is the loop's guarantee rather than a session's good intentions.
/// A playbook can say "fetch first, then branch from the trunk" and be edited
/// by an operator who did not know that sentence was load-bearing, or read by a
/// session already most of the way through something else. What a night of
/// unattended increments cannot have is one run cutting its branch off the last
/// run's leftovers - so the tree is made current here, before anything is
/// spawned, and a playbook that says nothing at all about git still gets a
/// correct base.</para>
///
/// <para>Nothing here destroys work that is not recoverable. Uncommitted and
/// untracked changes go into a stash, named for the hour it was taken, and stay
/// on this machine - because whatever is in the tree at two in the morning was
/// probably left there by a person, and <c>git stash pop</c> is how they get it
/// back. Committed work is never at risk from a checkout: branches are refs,
/// and the branch the last increment pushed is still under its own name. The
/// exception is a commit sitting on the trunk and nowhere else, which the reset
/// moves off - that is what the "ahead" line is for, said out loud while there
/// is still something to count, with the reflog holding the commits
/// themselves.</para>
/// </remarks>
/// <param name="git">
/// How git is run, where something other than a process apiece is wanted - a
/// test host that is slow to fork, chiefly. Null, which is every runner, spawns.
/// </param>
/// <param name="gitBytes">
/// The same seam as <paramref name="git"/>, for the raw-byte read - a test that
/// wants fixed bytes back with no process. Null, which is every runner, spawns.
/// </param>
/// <param name="unsigned">
/// Whether this increment's commits are to be unsigned, read at each call - see
/// <see cref="UnsignedCommits"/>. Null is never, which is every command but the loop's.
/// </param>
/// <param name="refused">
/// Called with git's own line each time a call is refused for want of credentials -
/// see <see cref="GitProcess.Refusal"/>. The loop passes the one that records the checkout's
/// forge sign-in as failing. Null is nobody to tell, which is every command but the loop's.
/// </param>
/// <param name="remoteLimit">
/// How long a call that talks to the remote - fetch, ls-remote, push - has before it is ended.
/// Null is <see cref="GitProcess.RemoteLimit"/>; a test passes milliseconds.
/// </param>
public sealed partial class Workspace(
    string root, string? configuredBase, Action<string> say, Action<string> complain, Workspace.GitRunner? git = null,
    Workspace.GitBytesRunner? gitBytes = null, UnsignedCommits? unsigned = null, Action<string>? refused = null,
    TimeSpan? remoteLimit = null)
    : IWorkspace
{
    /// <summary>Git in a directory: its exit code, standard output and standard error.</summary>
    public delegate (int Code, string Out, string Err) GitRunner(string dir, string[] args);

    /// <summary>Git in a directory, where the output is bytes rather than text.</summary>
    public delegate (int Code, byte[] Out, string Err) GitBytesRunner(string dir, string[] args);

    /// <summary>
    /// What a branch is cut from, and the one thing about it that cannot be
    /// written down in this repository: a repository's trunk is called whatever
    /// its operator calls it.
    /// </summary>
    /// <remarks>
    /// <c>origin/HEAD</c> is what a clone recorded and is a local read, so it is
    /// asked first. Some checkouts never got one - an <c>init</c> and a
    /// <c>remote add</c>, or a mirror that did not publish a default - and for
    /// those the remote is asked directly, which is a round trip and so is the
    /// fallback rather than the rule. <c>HATCH_BASE_BRANCH</c> settles it
    /// without either.
    /// </remarks>
    public string? BaseBranch()
    {
        if (!string.IsNullOrWhiteSpace(configuredBase)) return configuredBase;

        // A clone writes refs/remotes/origin/<name> here. Anything else was
        // written by hand and is not a branch name this can take the tail of -
        // a name may have slashes in it, so there is no guessing at where one
        // starts - and the remote is asked instead.
        var symbolic = Git("symbolic-ref", "--quiet", "refs/remotes/origin/HEAD");
        if (symbolic.Ok)
        {
            var name = symbolic.Out.Trim();
            const string prefix = "refs/remotes/origin/";
            if (name.StartsWith(prefix, StringComparison.Ordinal))
            {
                name = name[prefix.Length..];
                if (!name.StartsWith("refs/", StringComparison.Ordinal) && name.Length > 0) return name;
            }
        }

        var remote = Git("ls-remote", "--symref", "origin", "HEAD");
        if (!remote.Ok) return null;

        // Each symref line is "ref: <target>\tHEAD" - the target and the
        // "ref:" marker share the column before the tab, not either side of it.
        foreach (var line in remote.Out.Split('\n'))
        {
            var parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            const string marker = "ref: ";
            var left = parts[0].Trim();
            if (!left.StartsWith(marker, StringComparison.Ordinal)) continue;

            var name = left[marker.Length..].Trim();
            const string heads = "refs/heads/";
            if (name.StartsWith(heads, StringComparison.Ordinal)) return name[heads.Length..];
        }

        return null;
    }

    /// <summary>Put the tree on the trunk, at the remote's tip.</summary>
    public Reset Prepare(bool stash = true)
    {
        if (!Git("rev-parse", "--git-dir").Ok)
        {
            complain($"hatch: {root} is not a git repository, so there is no trunk to reset to");
            return Reset.Never;
        }

        // The fetch comes before the trunk is named, and the order is the whole
        // difference between waiting a minute and ending a night. Naming the
        // trunk can need the remote too - a checkout with no origin/HEAD asks it
        // - and a remote that cannot be reached would come back from there as
        // "there is no trunk", which reads as a broken repository and stops the
        // loop. Asked in this order, an unreachable origin is always the fetch's
        // answer.
        //
        // Every remote-tracking ref and not only the trunk's: an increment that
        // goes looking for what a sibling ticket landed reads a ref that is
        // current, and --prune takes away the ones whose branches went when
        // their pull request merged.
        if (!Git("fetch", "--quiet", "--prune", "origin").Ok)
        {
            complain("hatch: could not fetch from origin");
            return Reset.Later;
        }

        if (BaseBranch() is not { Length: > 0 } trunk)
        {
            complain("hatch: cannot tell which branch is the trunk here - name it in HATCH_BASE_BRANCH");
            return Reset.Never;
        }

        if (!Git("rev-parse", "--verify", "--quiet", $"refs/remotes/origin/{trunk}").Ok)
        {
            complain($"hatch: origin has no {trunk} - HATCH_BASE_BRANCH names the trunk if it is called something else");
            return Reset.Never;
        }

        // Before the tree is looked at for changes: a merge left half-done
        // shows up there as a wall of conflicted files, and is not something a
        // stash can take. The runner's own is taken back; anybody else's is not
        // the runner's to abort.
        if (SettleMerge() == MergeSettled.Blocked) return Reset.Merging;

        if (!(stash ? Stash() : Refuse())) return Reset.Never;

        if (Git("rev-parse", "--verify", "--quiet", $"refs/heads/{trunk}").Ok)
        {
            var ahead = Git("rev-list", "--count", $"origin/{trunk}..{trunk}");
            if (ahead.Ok && int.TryParse(ahead.Out.Trim(), out var count) && count > 0)
                say($"hatch:   {trunk} was {count} commit(s) ahead of origin and is not now - git reflog has them");
        }

        // "HEAD" is what rev-parse calls a detached one, and "was HEAD" is not
        // a sentence anybody can act on.
        var head = Git("rev-parse", "--abbrev-ref", "HEAD").Out.Trim();
        if (head == "HEAD") head = "a detached head";

        // -B rather than a checkout and then a reset: it creates the trunk in a
        // checkout that never had it, moves it in one that has drifted, and
        // lands on it either way.
        var put = Git("checkout", "--quiet", "-B", trunk, $"refs/remotes/origin/{trunk}");
        if (!put.Ok)
        {
            complain($"hatch: could not put the tree on {trunk}{put.Because}");
            return Reset.Never;
        }

        var at = Git("rev-parse", "--short", "HEAD").Out.Trim();
        say($"hatch:   workspace on {trunk} at {at}{(head.Length > 0 ? $", was {head}" : "")}");

        // Last, and after the checkout: the branch this is standing on is the
        // trunk by then, so the two branches that must survive are surviving by
        // where the call sits rather than by anything it checks.
        PruneGone(trunk);

        return Reset.Ready;
    }

    /// <summary>
    /// The refusal a person is owed instead of a stash: they are sitting there,
    /// and the changes in the tree are theirs to look at.
    /// </summary>
    private bool Refuse()
    {
        var dirty = Git("status", "--porcelain");
        if (!dirty.Ok || dirty.Out.Trim().Length == 0) return true;

        var files = dirty.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Length > 3 ? l[3..] : l).ToList();
        var named = string.Join(", ", files.Take(5));
        if (files.Count > 5) named += $", and {files.Count - 5} more";

        complain($"hatch: the tree has changes in it ({named}) - commit or stash them first; this is not stashing them for you");
        return false;
    }

    private bool MergeInProgress() => GitPath("MERGE_HEAD") is { } head && File.Exists(head);

    private string? MarkerPath() => GitPath("hatch-merge");

    /// <summary>A file under the git directory - which is not <c>.git</c> in a worktree or a submodule.</summary>
    private string? GitPath(string name)
    {
        var path = Git("rev-parse", "--git-path", name);
        if (!path.Ok) return null;

        var text = path.Out.Trim();
        return text.Length == 0 ? null : System.IO.Path.GetFullPath(text, root);
    }

    /// <summary>
    /// Everything in the tree, tracked or not, ignored files aside - so a stash
    /// never swallows node_modules or a .env. Named for where it came from,
    /// because a stash list read a week later is otherwise a column of "WIP on
    /// main".
    /// </summary>
    private bool Stash()
    {
        var dirty = Git("status", "--porcelain");
        if (!dirty.Ok || dirty.Out.Trim().Length == 0) return true;

        var count = dirty.Out.Trim().Split('\n').Length;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

        if (!Git("stash", "push", "--include-untracked", "--quiet", "--message", $"hatch: workspace at {stamp}").Ok)
        {
            complain("hatch: the tree has changes in it that would not stash - clear them by hand");
            return false;
        }

        say($"hatch:   stashed {count} change(s) the tree was carrying - git stash pop takes them back");
        return true;
    }

    /// <summary>
    /// The branches whose pull requests merged, and which origin has since
    /// dropped.
    /// </summary>
    /// <remarks>
    /// <para>A checkout that has run a week of increments has a branch for every
    /// ticket it ever worked. This reads what the fetch established and takes
    /// those away; it is housekeeping, and it runs where housekeeping is safe,
    /// which is standing on the trunk with the tree already stashed clean.</para>
    ///
    /// <para><c>%(upstream:track)</c> is the entire rule. It is <c>[gone]</c>
    /// for a branch that had an upstream and has not got one now, and empty for
    /// a branch that never had one - and that second case is the one worth being
    /// careful about. A rule written as "is this name on origin" deletes
    /// somebody's half-finished local work, because unfinished and merged look
    /// identical from there.</para>
    ///
    /// <para><c>-D</c> rather than <c>-d</c>: a squash merge leaves the branch's
    /// commits nowhere in the trunk's history, so the merge check refuses on
    /// exactly the branches this is here to delete. The sha goes on the terminal
    /// instead, and <c>git branch &lt;name&gt; &lt;sha&gt;</c> is how one comes
    /// back.</para>
    ///
    /// <para>Nothing here fails a reset. A branch that will not delete - checked
    /// out in another worktree, most likely - is a line on the terminal, not a
    /// reason to end a night.</para>
    /// </remarks>
    private void PruneGone(string trunk)
    {
        var refs = Git(
            "for-each-ref", "--format=%(refname:short) %(objectname:short) %(upstream) %(upstream:track)",
            "refs/heads");
        if (!refs.Ok) return;

        foreach (var line in refs.Out.Split('\n'))
        {
            // Track last, because it is the only one of the four that can
            // contain a space; a branch with no upstream leaves the last two
            // empty.
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;

            var (name, sha, upstream, track) = (parts[0], parts[1], parts[2], parts[3]);
            if (track != "[gone]") continue;
            if (!upstream.StartsWith("refs/remotes/origin/", StringComparison.Ordinal)) continue;

            // The trunk cannot read [gone] - origin has it, which was checked
            // above - and git will not delete the branch it is standing on
            // either way. The line is here so the rule says so where somebody
            // reads the rule.
            if (name == trunk) continue;

            if (Git("branch", "--delete", "--force", "--quiet", name).Ok)
                say($"hatch:   deleted {name}, was {sha} - origin dropped it when it merged");
            else
                complain($"hatch:   {name} is gone from origin and would not delete - it is still here");
        }
    }

    private readonly record struct Ran(int Code, string Out, string Err)
    {
        public bool Ok => Code == 0;

        /// <summary>What git complained of, first line, for a sentence that is not a transcript.</summary>
        public string Why => Err.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

        /// <summary><see cref="Why"/> as a trailing cause - empty when git said nothing.</summary>
        public string Because => Why.Length > 0 ? $" - {Why}" : "";
    }

    /// <summary>
    /// The arguments git is started with, and the environment it is started in,
    /// when this increment's commits are to be unsigned: the settings travel in
    /// the environment, which no settings file sees, and a git too old to read
    /// them is given the same two as <c>-c</c> instead.
    /// </summary>
    private string[] Signed(string[] args, ProcessStartInfo? start)
    {
        if (unsigned is not { On: true }) return args;

        if (!unsigned.OldGit)
        {
            if (start is not null) Reach.Unsigned(start.Environment);
            return args;
        }

        return ["-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", .. args];
    }

    private Ran Git(params string[] args)
    {
        var ran = GitOnce(args);
        if (!ran.Ok && GitProcess.Refusal(ran.Err) is { } why) refused?.Invoke(why);
        return ran;
    }

    private Ran GitOnce(string[] args)
    {
        if (git is not null)
        {
            args = Signed(args, null);
            var (code, stdout, stderr) = git(root, args);
            return new Ran(code, stdout, stderr);
        }

        var start = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = root,
        };
        var signed = Signed(args, start);
        foreach (var arg in signed) start.ArgumentList.Add(arg);

        var result = GitProcess.Run(start, GitProcess.TalksToRemote(signed) ? remoteLimit ?? GitProcess.RemoteLimit : null);
        return new Ran(result.Code, result.Out, result.Err);
    }

    /// <summary>
    /// Git in a directory, read as bytes rather than text - for the one caller
    /// that cannot afford <see cref="Git"/>'s decode. Reads
    /// <see cref="Process.StandardOutput"/>'s <c>BaseStream</c> directly, and
    /// never a read method on <see cref="Process.StandardOutput"/> itself: the
    /// first of those triggers the <c>StreamReader</c>'s BOM/encoding detection,
    /// which can consume leading bytes before <c>BaseStream</c> is ever touched.
    /// </summary>
    private (int Code, byte[] Out, string Err) GitBytes(params string[] args)
    {
        if (gitBytes is not null) return gitBytes(root, Signed(args, null));

        var start = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = root,
        };
        foreach (var arg in Signed(args, start)) start.ArgumentList.Add(arg);

        var result = GitProcess.RunBytes(start);
        return (result.Code, result.Out, result.Err);
    }
}
