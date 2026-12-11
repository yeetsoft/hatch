using System.Diagnostics;

namespace Hatch.Cli.Tests;

/// <summary>
/// One loop per checkout, and two loops in two checkouts - which is the line
/// that lets a second one start at all.
/// </summary>
public sealed class CheckoutTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-lock-").FullName;

    private string Tree(string name)
    {
        var path = Path.Combine(_temp, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Two_checkouts_on_one_machine_both_run()
    {
        var first = LoopLock.Take(Tree("one"), _temp, out _);
        var second = LoopLock.Take(Tree("two"), _temp, out var refusal);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal("", refusal);

        first.Dispose();
        second.Dispose();
    }

    [Fact]
    public void Two_loops_in_one_checkout_do_not()
    {
        var tree = Tree("one");
        using var held = LoopLock.Take(tree, _temp, out _);
        var second = LoopLock.Take(tree, _temp, out var refusal);

        Assert.NotNull(held);
        Assert.Null(second);

        // The pid, so the second loop can go and find the first, and the
        // checkout, because "already running here" is ambiguous the moment there
        // are two heres.
        Assert.Contains($"pid {Environment.ProcessId}", refusal, StringComparison.Ordinal);
        Assert.Contains(tree, refusal, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void Two_spellings_of_one_path_are_one_checkout()
    {
        var tree = Tree("Hatch");
        var lowered = Path.Combine(_temp, "hatch");

        // Only where the filesystem folds case, which is a property of the disk
        // and not of this code. Where it does not, the two spellings really are
        // two directories and keeping them apart is the right answer.
        Skip.IfNot(Directory.Exists(lowered), "this filesystem is case-sensitive, so there is one spelling");

        Assert.Equal(Checkout.Fingerprint(tree), Checkout.Fingerprint(lowered));

        using var held = LoopLock.Take(tree, _temp, out _);
        Assert.Null(LoopLock.Take(lowered, _temp, out var refusal));
        Assert.Contains("already running", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_written_the_long_way_round_is_the_same_checkout()
    {
        var tree = Tree("one");
        var roundabout = Path.Combine(_temp, "two", "..", "one");
        Directory.CreateDirectory(Path.Combine(_temp, "two"));

        Assert.Equal(Checkout.Fingerprint(tree), Checkout.Fingerprint(roundabout));
    }

    [SkippableFact]
    public void A_symlinked_checkout_is_the_tree_it_points_at()
    {
        var tree = Tree("one");
        var link = Path.Combine(_temp, "link");

        try
        {
            Directory.CreateSymbolicLink(link, tree);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Skip.If(true, "this platform will not make a symlink without a privilege");
        }

        Assert.Equal(Checkout.Fingerprint(tree), Checkout.Fingerprint(link));
    }

    [Fact]
    public void A_lock_whose_owner_is_gone_is_cleared_and_taken()
    {
        var tree = Tree("one");
        using var abandoned = LoopLock.Take(tree, _temp, out _);
        Assert.NotNull(abandoned);

        // The pid file is still there and the process behind it is not - a
        // machine that rebooted, or a kill -9. That is litter, not a lock.
        // say suppresses the default Console.Error write: it is process-wide,
        // and xunit runs classes in parallel (races LiveTerminalTests, which
        // captures it for real).
        using var taken = LoopLock.Take(tree, _temp, out var refusal, alive: _ => false, say: _ => { });

        Assert.NotNull(taken);
        Assert.Equal("", refusal);
    }

    [Fact]
    public void A_stale_loop_lock_is_reported_through_the_terminal_it_is_given()
    {
        var tree = Tree("one");
        using var abandoned = LoopLock.Take(tree, _temp, out _);
        var lines = new List<string>();

        using var taken = LoopLock.Take(tree, _temp, out _, alive: _ => false, say: lines.Add);

        Assert.NotNull(taken);
        Assert.Equal([$"hatch: clearing a stale lock left by pid {Environment.ProcessId}"], lines);
    }

    [Fact]
    public void A_stale_workspace_lock_is_reported_through_the_terminal_it_is_given()
    {
        var workspace = Tree("workspace");
        using var abandoned = WorkspaceLock.Take(workspace, "one", _temp, out _);
        var lines = new List<string>();

        using var taken = WorkspaceLock.Take(workspace, "one", _temp, out _, alive: _ => false, say: lines.Add);

        Assert.NotNull(taken);
        Assert.Equal([$"hatch: clearing a stale lock left by pid {Environment.ProcessId}"], lines);
    }

    [Fact]
    public void A_released_lock_is_taken_again()
    {
        var tree = Tree("one");
        LoopLock.Take(tree, _temp, out _)!.Dispose();

        using var again = LoopLock.Take(tree, _temp, out _);
        Assert.NotNull(again);
    }

    // ---- Where a runner runs from ----

    [Fact]
    public void A_long_where_loses_its_head_rather_than_its_tail()
    {
        var deep = "/" + string.Join('/', Enumerable.Repeat("a-directory-with-a-long-name", 20)) + "/Hatch";
        var where = Checkout.Where("kestrel", deep);

        // The server refuses a longer one, and a refused claim is a loop that
        // cannot start.
        Assert.Equal(ClaimRequest.MaxRunnerLength, where.Length);

        // The end of a path is the part that names a checkout, so that is the
        // part that survives.
        Assert.StartsWith("...", where, StringComparison.Ordinal);
        Assert.EndsWith("/Hatch", where, StringComparison.Ordinal);
    }

    [Fact]
    public void A_short_where_is_the_host_and_the_path_as_typed()
    {
        Assert.Equal("kestrel:/Users/x/code/Hatch", Checkout.Where("kestrel", "/Users/x/code/Hatch"));
    }

    // ---- What a runner serves ----

    [Fact]
    public void A_checkout_with_no_origin_declares_standing_and_no_remote()
    {
        var tree = Tree("no-origin");
        Git(tree, "init", "--quiet");

        Assert.True(Checkouts.TryDiscover(tree, [], null, out var checkouts, out _, out _));

        var entry = Assert.Single(checkouts);
        Assert.Equal(tree, entry.Path);
        Assert.True(entry.Standing);
        Assert.Null(entry.Remote);
    }

    [Fact]
    public void The_naming_root_is_the_standing_checkout_when_there_is_one()
    {
        var workspace = Tree("ws");
        var standing = Tree("standing");
        var named = Tree("named");

        var root = Checkouts.NamingRoot(
            [new CheckoutEntry(named, null, false), new CheckoutEntry(standing, null, true)], workspace, "here");

        Assert.Equal(standing, root);
    }

    [Fact]
    public void The_naming_root_is_a_named_repo_over_a_clone_under_the_workspace()
    {
        var workspace = Tree("ws");
        var clone = Path.Combine(workspace, "clone");
        var named = Tree("named");

        var root = Checkouts.NamingRoot(
            [new CheckoutEntry(clone, null, false), new CheckoutEntry(named, null, false)], workspace, "here");

        Assert.Equal(named, root);
    }

    [Fact]
    public void The_naming_root_is_the_workspace_when_only_clones_were_found()
    {
        var workspace = Tree("ws");

        var root = Checkouts.NamingRoot([new CheckoutEntry(Path.Combine(workspace, "clone"), null, false)], workspace, "here");

        Assert.Equal(workspace, root);
    }

    [Fact]
    public void The_naming_root_is_the_workspace_when_there_are_no_checkouts()
    {
        var workspace = Tree("ws");

        Assert.Equal(workspace, Checkouts.NamingRoot([], workspace, "here"));
    }

    [Fact]
    public void The_naming_root_is_the_typed_in_directory_when_there_is_no_workspace()
    {
        Assert.Equal("here", Checkouts.NamingRoot([], null, "here"));
        var named = Tree("named");
        Assert.Equal(named, Checkouts.NamingRoot([new CheckoutEntry(named, null, false)], null, "here"));
    }

    [Fact]
    public void A_named_checkout_with_an_origin_reads_it()
    {
        var tree = Tree("with-origin");
        Git(tree, "init", "--quiet");
        Git(tree, "remote", "add", "origin", "https://example.test/named.git");

        Assert.True(Checkouts.TryDiscover(null, [tree], null, out var checkouts, out _, out _));

        var entry = Assert.Single(checkouts);
        Assert.Equal(tree, entry.Path);
        Assert.False(entry.Standing);
        Assert.Equal("https://example.test/named.git", entry.Remote);
    }

    [Fact]
    public void A_named_checkout_with_no_origin_is_refused_naming_it()
    {
        var tree = Tree("no-origin-named");
        Git(tree, "init", "--quiet");

        Assert.False(Checkouts.TryDiscover(null, [tree], null, out var checkouts, out _, out var refusal));

        Assert.Empty(checkouts);
        Assert.Contains(tree, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_named_path_that_does_not_exist_is_refused_before_anything_else()
    {
        var missing = Path.Combine(_temp, "does-not-exist");

        Assert.False(Checkouts.TryDiscover(null, [missing], null, out var checkouts, out _, out var refusal));

        Assert.Empty(checkouts);
        Assert.Contains(missing, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_named_path_with_no_git_is_refused_naming_it()
    {
        var notAcheckout = Tree("plain-directory");

        Assert.False(Checkouts.TryDiscover(null, [notAcheckout], null, out var checkouts, out _, out var refusal));

        Assert.Empty(checkouts);
        Assert.Contains(notAcheckout, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void The_standing_checkout_named_again_is_one_entry()
    {
        var tree = Tree("standing-again");
        Git(tree, "init", "--quiet");
        Git(tree, "remote", "add", "origin", "https://example.test/standing.git");

        Assert.True(Checkouts.TryDiscover(tree, [tree], null, out var checkouts, out _, out _));

        Assert.Single(checkouts);
    }

    [Fact]
    public void A_named_path_spelled_twice_is_one_entry()
    {
        var tree = Tree("one");
        Git(tree, "init", "--quiet");
        Git(tree, "remote", "add", "origin", "https://example.test/one.git");
        var roundabout = Path.Combine(_temp, "two", "..", "one");
        Directory.CreateDirectory(Path.Combine(_temp, "two"));

        Assert.True(Checkouts.TryDiscover(null, [tree, roundabout], null, out var checkouts, out _, out _));

        Assert.Single(checkouts);
    }

    // ---- HA-19: a workspace of clones ----

    [Fact]
    public void PathFor_and_CanonicalFor_round_trip_a_plain_canonical()
    {
        var path = Checkouts.PathFor("/clones", "example.com/owner/repo");

        Assert.Equal(Path.Combine("/clones", "example.com", "owner", "repo"), path);
        Assert.Equal("example.com/owner/repo", Checkouts.CanonicalFor("/clones", path));
    }

    [Fact]
    public void PathFor_and_CanonicalFor_round_trip_a_port()
    {
        var path = Checkouts.PathFor("/clones", "example.test:8443/owner/repo");

        Assert.Equal(Path.Combine("/clones", "example.test_8443", "owner", "repo"), path);
        Assert.Equal("example.test:8443/owner/repo", Checkouts.CanonicalFor("/clones", path));
    }

    [Fact]
    public void A_workspace_finds_checkouts_at_different_depths_and_leaves_a_plain_directory_a_stray()
    {
        var workspace = Tree("workspace");

        // Shallow: directly under the workspace.
        var shallow = Path.Combine(workspace, "example.test", "owner", "shallow");
        Directory.CreateDirectory(shallow);
        Git(shallow, "init", "--quiet");
        Git(shallow, "remote", "add", "origin", "https://example.test/owner/shallow.git");

        // Deep: nested further under a top-level entry that is not itself a checkout.
        var deep = Path.Combine(workspace, "example.test", "owner", "nested", "deep");
        Directory.CreateDirectory(deep);
        Git(deep, "init", "--quiet");
        Git(deep, "remote", "add", "origin", "https://example.test/owner/deep.git");

        // A stray: a top-level entry holding no checkout anywhere beneath it.
        var stray = Path.Combine(workspace, "not-a-checkout");
        Directory.CreateDirectory(Path.Combine(stray, "just-a-file"));

        Assert.True(Checkouts.TryDiscover(null, [], workspace, out var checkouts, out var strays, out var refusal));
        Assert.Equal("", refusal);

        Assert.Contains(checkouts, c => c.Path == shallow && c.Remote == "https://example.test/owner/shallow.git");
        Assert.Contains(checkouts, c => c.Path == deep && c.Remote == "https://example.test/owner/deep.git");
        Assert.Equal(2, checkouts.Count);

        var strayFound = Assert.Single(strays);
        Assert.Equal(Path.Combine(workspace, "not-a-checkout"), strayFound);
    }

    [Fact]
    public void A_workspace_that_overlaps_a_named_checkout_is_refused_naming_both()
    {
        var workspace = Tree("workspace");
        var nested = Path.Combine(workspace, "a-checkout");
        Directory.CreateDirectory(nested);
        Git(nested, "init", "--quiet");
        Git(nested, "remote", "add", "origin", "https://example.test/a.git");

        Assert.False(Checkouts.TryDiscover(null, [nested], workspace, out var checkouts, out var strays, out var refusal));

        Assert.Empty(checkouts);
        Assert.Empty(strays);
        Assert.Contains(workspace, refusal, StringComparison.Ordinal);
        Assert.Contains(nested, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lazy_workspace_that_does_not_exist_is_neither_created_nor_walked()
    {
        var workspace = Path.Combine(_temp, "never-made");

        Assert.True(Checkouts.TryDiscover(null, [], workspace, out var checkouts, out var strays, out _, lazyWorkspace: true));

        Assert.Empty(checkouts);
        Assert.Empty(strays);
        Assert.False(Directory.Exists(workspace));
    }

    [Fact]
    public void A_lazy_workspace_that_exists_is_walked_like_any_other()
    {
        var workspace = Tree("workspace");
        var clone = Path.Combine(workspace, "example.test", "owner", "repo");
        Directory.CreateDirectory(clone);
        Git(clone, "init", "--quiet");
        Git(clone, "remote", "add", "origin", "https://example.test/owner/repo.git");

        Assert.True(Checkouts.TryDiscover(null, [], workspace, out var checkouts, out _, out _, lazyWorkspace: true));

        Assert.Equal(clone, Assert.Single(checkouts).Path);
    }

    // ---- a workspace nobody asked for gives way ----

    private string CloneUnder(string workspace, string name)
    {
        var clone = Path.Combine(workspace, "example.test", "owner", name);
        Directory.CreateDirectory(clone);
        Git(clone, "init", "--quiet");
        Git(clone, "remote", "add", "origin", $"https://example.test/owner/{name}.git");
        return clone;
    }

    [Fact]
    public void A_defaulted_workspace_gives_way_silently_to_a_checkout_that_is_one_of_its_clones()
    {
        var workspace = Tree("workspace");
        var clone = CloneUnder(workspace, "repo");

        Assert.True(Checkouts.TryDiscoverServing(
            clone, [], workspace, defaulted: true,
            out var checkouts, out _, out _, out var used, out var note));

        Assert.Null(used);
        Assert.Null(note);
        Assert.Equal(clone, Assert.Single(checkouts).Path);
    }

    [Fact]
    public void A_defaulted_workspace_that_a_checkout_contains_gives_way_and_says_so()
    {
        var checkout = Tree("home");
        var workspace = Path.Combine(checkout, "hatch", "workspace");

        Assert.True(Checkouts.TryDiscoverServing(
            checkout, [], workspace, defaulted: true,
            out _, out _, out _, out var used, out var note));

        Assert.Null(used);
        Assert.Contains("will not clone", note, StringComparison.Ordinal);
        Assert.Contains(checkout, note, StringComparison.Ordinal);
        Assert.False(Directory.Exists(workspace));
    }

    private string CheckoutDirectlyUnder(string workspace, string name)
    {
        var dir = Path.Combine(workspace, name);
        Directory.CreateDirectory(dir);
        Git(dir, "init", "--quiet");
        Git(dir, "remote", "add", "origin", $"https://example.test/owner/{name}.git");
        return dir;
    }

    [Fact]
    public void A_workspace_somebody_chose_serves_a_session_standing_in_one_of_its_clones()
    {
        var workspace = Tree("workspace");
        var clone = CloneUnder(workspace, "repo");

        Assert.True(Checkouts.TryDiscoverServing(
            clone, [], workspace, defaulted: false,
            out var checkouts, out _, out var refusal, out var used, out var note));

        Assert.Equal("", refusal);
        Assert.Null(note);
        Assert.Equal(workspace, used);
        var entry = Assert.Single(checkouts);
        Assert.Equal(clone, entry.Path);
        Assert.True(entry.Standing);
    }

    [Fact]
    public void A_workspace_somebody_chose_is_refused_where_a_checkout_sits_directly_in_it()
    {
        var workspace = Tree("workspace");
        var checkout = CheckoutDirectlyUnder(workspace, "a-checkout");

        Assert.False(Checkouts.TryDiscoverServing(
            checkout, [], workspace, defaulted: false,
            out _, out _, out var refusal, out var used, out _));

        Assert.Equal(workspace, used);
        Assert.Contains("one contains the other", refusal, StringComparison.Ordinal);
        Assert.Contains(checkout, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_somebody_chose_is_refused_for_a_named_checkout_that_is_not_one_of_its_clones()
    {
        var workspace = Tree("workspace");
        var clone = CloneUnder(workspace, "repo");
        var other = CheckoutDirectlyUnder(workspace, "mine");

        Assert.False(Checkouts.TryDiscover(
            clone, [other], workspace, out _, out _, out var refusal));

        Assert.Contains("one contains the other", refusal, StringComparison.Ordinal);
        Assert.Contains(other, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_workspace_somebody_chose_is_refused_inside_the_standing_checkout_or_equal_to_it()
    {
        var checkout = Tree("home");
        var inside = Path.Combine(checkout, "deep", "er", "workspace");
        Directory.CreateDirectory(inside);

        Assert.False(Checkouts.TryDiscoverServing(
            checkout, [], inside, defaulted: false,
            out _, out _, out var insideRefusal, out _, out _));
        Assert.Contains("one contains the other", insideRefusal, StringComparison.Ordinal);

        Assert.False(Checkouts.TryDiscoverServing(
            checkout, [], checkout, defaulted: false,
            out _, out _, out var equalRefusal, out _, out _));
        Assert.Contains("one contains the other", equalRefusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clone_shaped_path_is_no_overlap_but_one_a_level_short_is()
    {
        var workspace = Tree("workspace");

        Assert.True(Checkouts.OverlapsCheckout(
            workspace, [Path.Combine(workspace, "host", "owner", "repo")], out _));
        Assert.True(Checkouts.OverlapsCheckout(
            workspace, [Path.Combine(workspace, "host", "owner", "group", "repo")], out _));
        Assert.False(Checkouts.OverlapsCheckout(
            workspace, [Path.Combine(workspace, "host", "owner")], out _));
        Assert.False(Checkouts.OverlapsCheckout(
            workspace, [Path.Combine(workspace, "host", "owner", "repo")], out _, allowClones: false));
    }

    [Fact]
    public void An_overlap_with_a_workspace_that_does_not_exist_yet_is_still_found()
    {
        var checkout = Tree("home");
        var workspace = Path.Combine(checkout, "not-yet");

        Assert.False(Checkouts.TryDiscover(checkout, [], workspace, out _, out _, out var refusal, lazyWorkspace: true));
        Assert.Contains("one contains the other", refusal, StringComparison.Ordinal);
        Assert.False(Directory.Exists(workspace));
    }

    [Fact]
    public void A_bad_named_repo_is_a_refusal_even_when_the_workspace_is_defaulted()
    {
        var workspace = Path.Combine(_temp, "never-made");
        var missing = Path.Combine(_temp, "nowhere");

        Assert.False(Checkouts.TryDiscoverServing(
            null, [missing], workspace, defaulted: true,
            out _, out _, out var refusal, out var used, out var note));

        Assert.Contains(missing, refusal, StringComparison.Ordinal);
        Assert.Equal(workspace, used);
        Assert.Null(note);
    }

    [SkippableFact]
    public void A_defaulted_workspace_that_cannot_be_written_gives_way_and_says_so()
    {
        Skip.If(OperatingSystem.IsWindows(), "no unix modes to take write permission away with");

        var workspace = Tree("read-only");
        File.SetUnixFileMode(workspace, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Skip.If(
                Environment.UserName == "root" || Checkouts.EnsureWorkspace(workspace, out _),
                "this account can write to a read-only directory");

            Assert.True(Checkouts.TryDiscoverServing(
                null, [], workspace, defaulted: true,
                out _, out _, out _, out var used, out var note));

            Assert.Null(used);
            Assert.Contains("will not clone", note, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(workspace, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void EnsureWorkspace_makes_the_directory_and_proves_it_writable()
    {
        var path = Path.Combine(_temp, "brand-new", "workspace");

        Assert.True(Checkouts.EnsureWorkspace(path, out var refusal));
        Assert.Equal("", refusal);
        Assert.True(Directory.Exists(path));
    }

    private static void Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo { FileName = "git", WorkingDirectory = dir, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        process.WaitForExit();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_temp, recursive: true);
        }
        catch (IOException)
        {
            // The operating system's to tidy.
        }
    }
}
