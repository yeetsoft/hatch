using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The runner's git half of an increment, as the loop and <c>work</c> call it:
/// the order it happens in, what the prompt is told, and what the ticket is told.
/// The git itself is <see cref="WorkspaceTests"/>'s.
/// </summary>
public sealed class LifecycleTests
{
    private const string Queue = "/api/work/queue";

    private static void Board(Harness h, string key = "AER-1", WorkDto? work = null, string? pullRequest = null,
        HttpStatusCode comments = HttpStatusCode.OK, bool taken = false, IReadOnlyList<LandingDto>? landings = null)
    {
        h.Wire.Json("GET", Queue, new[] { Fixtures.Row(key) });
        h.Wire.Reply("POST", $"/api/issues/{key}/claim", HttpStatusCode.OK, Fixtures.Taken(Guid.NewGuid()));
        if (taken) h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.Conflict, "\"this claim was taken over\"");
        else h.Wire.Reply("POST", $"/api/issues/{key}/claim/heartbeat", HttpStatusCode.NoContent);
        h.Wire.Reply("DELETE", $"/api/issues/{key}/claim", HttpStatusCode.NoContent);
        h.Wire.Json("GET", $"/api/work/{key}", work ?? Fixtures.Work(key, from: "In Review"));
        h.Wire.Json("GET", $"/api/issues/{key}", Fixtures.Issue(key, pullRequestUrl: pullRequest, landings: landings));
        h.Wire.Json("POST", $"/api/issues/{key}/work-log", Fixtures.WorkLogRow());
        h.Wire.Json("GET", $"/api/issues/{key}/questions", Array.Empty<QuestionDto>());
        h.Wire.Reply("POST", $"/api/issues/{key}/comments", comments, comments == HttpStatusCode.OK
            ? System.Text.Json.JsonSerializer.Serialize(Fixtures.Comment(), Fixtures.Json) : "\"no\"");
    }

    /// <summary>What the runner wrote about the tree - and not the stall guard, which a fixture board that never moves the ticket also triggers.</summary>
    private static List<CommentCreateRequest> Tidied(Harness h) =>
        h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>())
            .Where(c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal)).ToList();

    private static BranchEntry On(string path, string branch = "aer-1-thing", MergeOutcome merge = MergeOutcome.Clean,
        IReadOnlyList<string>? conflicted = null) =>
        new()
        {
            Path = path, Kind = BranchKind.Entered, Branch = branch, Sha = "abc123def", Head = "fed321cba",
            Ahead = 3, Merge = merge, Conflicted = conflicted ?? [],
        };

    // ---- The loop ----

    [Fact]
    public async Task A_pass_resets_then_enters_the_branch_then_spawns_then_leaves_then_lets_go()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Sessions.Behaviour = (_, _, _) =>
        {
            h.Workspace.Calls.Add("spawn");
            return Task.FromResult(new SessionResult(0, ""));
        };

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Equal(
            [$"prepare {h.Root}", $"enter {h.Root}", "spawn", $"leave {h.Root}"],
            h.Workspace.Calls);

        // The release is the last thing: the ticket is still the runner's to
        // write on while the tree is put right.
        var last = h.Wire.Calls[^1];
        Assert.Equal("DELETE /api/issues/AER-1/claim", last.Route);
    }

    [Fact]
    public async Task The_loops_own_source_is_checked_on_the_trunk_before_any_branch_is_entered()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Watching = () => h.Self.Print = FakeSelf.Of(("src/Hatch.Cli/GoToWork.cs", "after"));

        await new GoToWorkCommand(h.Supervised).RunAsync([], default);

        Assert.Equal([$"prepare {h.Root}"], h.Workspace.Calls);
        Assert.Empty(h.Sessions.Spawned);
    }

    [Fact]
    public async Task The_prompt_says_which_branch_and_what_the_merge_came_to()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path, merge: MergeOutcome.Conflicted, conflicted: ["a.txt", "b/c.txt"]);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var prompt = Assert.Single(h.Sessions.Spawned).Prompt;
        Assert.Contains("## The branch", prompt);
        Assert.Contains("overrides any instruction about", prompt);
        Assert.Contains("on `aer-1-thing` at abc123def, 3 commit(s) ahead of the trunk", prompt);
        Assert.Contains("  - a.txt", prompt);
        Assert.Contains("  - b/c.txt", prompt);
        Assert.Contains("Resolve them and commit the merge before you do anything else", prompt);
    }

    [Fact]
    public async Task With_no_branch_the_prompt_names_the_one_to_cut()
    {
        using var h = new Harness();
        Board(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var prompt = Assert.Single(h.Sessions.Spawned).Prompt;
        Assert.Contains("origin has no branch for this issue", prompt);
        Assert.Contains("cut `aer-1-a-ticket`", prompt);
    }

    [Fact]
    public async Task A_merged_branch_is_named_as_such_and_a_new_one_is_offered()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => new BranchEntry
        {
            Path = path, Kind = BranchKind.AlreadyMerged, Merged = ["aer-1-old"], Cut = "aer-1-old-2",
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var prompt = Assert.Single(h.Sessions.Spawned).Prompt;
        Assert.Contains("`aer-1-old` has already merged into the trunk", prompt);
        Assert.Contains("cut `aer-1-old-2`", prompt);
    }

    [Fact]
    public async Task Two_branches_ask_which_and_spawn_nothing()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => new BranchEntry
        {
            Path = path, Kind = BranchKind.Several, Candidates = ["aer-1-a", "aer-1-b"],
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Sessions.Spawned);

        var asked = Assert.Single(h.Wire.To("POST", "/api/issues/AER-1/comments")).Read<CommentCreateRequest>();
        Assert.Equal("question", asked.Kind);
        Assert.Equal("Which branch should AER-1 continue on?", asked.Body);
        Assert.Equal(["aer-1-a", "aer-1-b"], asked.Options!.Select(o => o.Label));

        // Given back, and the tree is put back on the trunk.
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains($"return {h.Root}", h.Workspace.Calls);
    }

    [Fact]
    public async Task An_answer_to_which_branch_is_handed_to_the_workspace()
    {
        using var h = new Harness();
        var answered = Fixtures.Question(9, body: "Which branch should AER-1 continue on?", answered: true);
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", questions: [answered]));

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal(["That way."], h.Workspace.Answers);
    }

    private const string Taken =
        "This ticket continues on `aer-1-b`: it holds everything on `aer-1-a`, so nobody was asked. The recorded pull request is on `aer-1-a`.";

    private static BranchEntry Holding(string path) =>
        new()
        {
            Path = path, Kind = BranchKind.Entered, Branch = "aer-1-b", Sha = "abc123def", Ahead = 3, Merge = MergeOutcome.NoOp,
            Held = ["aer-1-a"], PullRequestLeftOn = "aer-1-a",
        };

    private static List<string> SaidTaken(Harness h) =>
        h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>().Body)
            .Where(b => b.StartsWith("This ticket continues on", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task A_branch_taken_for_holding_the_others_is_said_on_the_ticket_and_worked_on()
    {
        using var h = new Harness();
        var issue = Fixtures.Issue("AER-1", pullRequestUrl: "https://forge.invalid/pr/1") with { PullRequestHeadBranch = "aer-1-a" };
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", issue: issue));
        h.Wire.Json("GET", "/api/issues/AER-1/comments", Array.Empty<CommentDto>());
        h.Workspace.Entry = (path, _) => Holding(path);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal([Taken], SaidTaken(h));
        Assert.Equal(["aer-1-a"], h.Workspace.Preferred);
        var prompt = Assert.Single(h.Sessions.Spawned).Prompt;
        Assert.Contains("origin also has `aer-1-a`; this branch holds all of it. Do not push to it.", prompt);
        Assert.Contains("The recorded pull request is from `aer-1-a`, which will not get your commits", prompt);
        Assert.DoesNotContain("so the pull request follows", prompt);

        // The tidy step works on the branch the session was on, so the older one is left as it is.
        Assert.Equal("aer-1-b", Assert.Single(h.Workspace.Left).RecordedBranch);
    }

    [Fact]
    public async Task A_branch_already_said_is_not_said_again()
    {
        using var h = new Harness();
        Board(h);
        h.Wire.Json("GET", "/api/issues/AER-1/comments", new[] { Fixtures.Comment(Taken) });
        h.Workspace.Entry = (path, _) => Holding(path);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(SaidTaken(h));
        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task A_new_pull_request_from_the_branch_taken_does_not_say_it_again()
    {
        using var h = new Harness();
        Board(h);
        h.Wire.Json("GET", "/api/issues/AER-1/comments", new[] { Fixtures.Comment(Taken) });
        h.Workspace.Entry = (path, _) => new BranchEntry
        {
            Path = path, Kind = BranchKind.Entered, Branch = "aer-1-b", Sha = "abc123def", Merge = MergeOutcome.NoOp,
            Held = ["aer-1-a"],
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(SaidTaken(h));
    }

    [Fact]
    public async Task A_branch_nobody_could_be_told_about_is_still_worked()
    {
        using var h = new Harness();
        Board(h);
        h.Wire.Reply("GET", "/api/issues/AER-1/comments", HttpStatusCode.InternalServerError, "\"no\"");
        h.Workspace.Entry = (path, _) => Holding(path);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Single(h.Sessions.Spawned);
    }

    [Fact]
    public async Task What_the_tidy_found_goes_to_the_ticket_in_one_comment()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.LeaveNotes.Add("2 uncommitted file(s) were stashed");
        h.Workspace.LeaveNotes.Add("aer-1-thing has 1 commit(s) origin does not");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var comment = Assert.Single(Tidied(h));
        Assert.Contains("- 2 uncommitted file(s) were stashed", comment.Body);
        Assert.Contains("- aer-1-thing has 1 commit(s) origin does not", comment.Body);
    }

    [Fact]
    public async Task A_tidy_with_nothing_to_say_writes_nothing()
    {
        using var h = new Harness();
        Board(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(Tidied(h));
    }

    [Fact]
    public async Task A_usage_limit_pushes_the_branch_and_writes_no_comment()
    {
        // 4pm in New York: 7:40pm is ahead of the session, whatever hour the suite runs at.
        using var h = new Harness(clock: new FakeTimeProvider(DateTimeOffset.Parse("2026-09-28T20:00:00+00:00")));
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // Pushed before Leave finds the tree, so what Leave sees is already clean.
        Assert.Equal(
            [$"prepare {h.Root}", $"enter {h.Root}", $"push {h.Root}", $"leave {h.Root}"],
            h.Workspace.Calls);

        // The runner pushed, and said nothing on the ticket: not the limit comment, not the tidy one.
        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));

        var released = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=usage-limited", released.Query, StringComparison.Ordinal);
        Assert.Contains("sessionId=s-1", released.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_usage_limit_with_nothing_to_push_writes_no_comment_either()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Nothing, null, null, null);
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.Result(
                error: true, said: "You've hit your session limit · resets 7:40pm (America/New_York)"));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Wire.To("POST", "/api/issues/AER-1/comments"));
        Assert.Contains("outcome=usage-limited", Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim")).Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ordinary_stall_still_gets_the_tidy_comment_and_not_the_limit_one()
    {
        using var h = new Harness();
        Board(h);

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("push ", StringComparison.Ordinal));
    }

    /// <summary>
    /// HA-169: the mirror of <see cref="A_usage_limit_pushes_the_branch_and_writes_no_comment"/> -
    /// a preemption takes the same push-then-one-comment path, not the stall
    /// path, for the same reason a usage limit does.
    /// </summary>
    [Fact]
    public async Task A_preemption_pushes_the_branch_and_writes_one_comment_instead_of_the_tidy_one()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Wire.Replace("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK,
            Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // Pushed before Leave finds the tree, so what Leave sees is already clean.
        Assert.Equal(
            [$"prepare {h.Root}", $"enter {h.Root}", $"push {h.Root}", $"leave {h.Root}"],
            h.Workspace.Calls);

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments);
        Assert.Contains("preempted by [AER-9](https://hatch.example/issues/AER-9) - Trunk is down", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(comments, c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal));

        // No question is opened, and nothing blocks the next pass from picking
        // this ticket straight back up.
        Assert.DoesNotContain(comments, c => c.Kind == "question");
    }

    /// <summary>
    /// HA-3701: a conversation took the runner. The put-down path is the preemption's, so the ticket is
    /// pushed and commented; the comment says a conversation did it, and names no emergency ticket.
    /// </summary>
    [Fact]
    public async Task A_conversation_taking_the_runner_pushes_the_branch_and_says_so_in_one_comment()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Wire.Replace("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK, Fixtures.Preempted("", "a conversation took the runner"));
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var comment = Assert.Single(
            h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()));
        Assert.StartsWith("A conversation took the runner.", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("preempted by", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", comment.Body, StringComparison.Ordinal);

        // Released as put down, so it counts neither as a drop nor as a stall.
        var release = Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains("outcome=preempted", release.Query, StringComparison.Ordinal);
    }

    /// <summary>HA-169's mirror of <see cref="A_usage_limit_with_nothing_to_push_writes_no_comment_either"/>.</summary>
    [Fact]
    public async Task A_preemption_with_nothing_to_push_still_writes_the_one_comment()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Nothing, null, null, null);
        h.Wire.Replace("POST", "/api/issues/AER-1/claim/heartbeat", HttpStatusCode.OK,
            Fixtures.Preempted("AER-9", "Trunk is down"));
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var comment = Assert.Single(
            h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()));
        Assert.Contains("nothing to push", comment.Body, StringComparison.Ordinal);
    }

    /// <summary>
    /// HA-337: the mirror of <see cref="A_usage_limit_pushes_the_branch_and_writes_no_comment"/> -
    /// a hard limit takes the same push-then-one-comment path, with one
    /// addition: a continuation task is filed under the ticket before the
    /// comment is written, and the comment names it.
    /// </summary>
    [Fact]
    public async Task A_hard_limit_pushes_the_branch_files_a_continuation_task_and_writes_one_comment()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", issue: Fixtures.Issue("AER-1", type: "story"))
            with
            { Playbook = Fixtures.Playbook(budget: 5) });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Workspace.DiffStatFor[h.Root] = "file.cs | 2 ++";
        h.Wire.Json("POST", "/api/issues", Fixtures.Issue("AER-2", title: "Continue: A ticket", parentKey: "AER-1"));
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            // 7,000,000 + 500,000 = 7,500,000 tokens, past the hard limit a
            // 5M-token budget carries (budget * 3 / 2) - the session is killed
            // on the spot, with no result event of its own.
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // Pushed before Leave finds the tree, so what Leave sees is already
        // clean; the diff that goes into the continuation task is read last,
        // once the branch pushed is known.
        Assert.Equal(
            [$"prepare {h.Root}", $"enter {h.Root}", $"push {h.Root}", $"leave {h.Root}", $"diff {h.Root}"],
            h.Workspace.Calls);

        var filed = Assert.Single(h.Wire.To("POST", "/api/issues")).Read<IssueCreateRequest>();
        Assert.Equal("task", filed.Type);
        Assert.Equal("AER-1", filed.ParentKey);
        Assert.Equal("Continue: A ticket", filed.Title);
        Assert.Contains("aer-1-thing", filed.Description, StringComparison.Ordinal);
        Assert.Contains("abc1234", filed.Description, StringComparison.Ordinal);
        Assert.Contains("file.cs | 2 ++", filed.Description, StringComparison.Ordinal);
        Assert.Contains("claude --resume s-1", filed.Description, StringComparison.Ordinal);

        // The run also crosses the ordinary (1x) budget on its way to the hard
        // limit, so the soft clamp's own comment lands too - untouched by this
        // task, and not the one under test here.
        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments, c => c.Body.Contains("hit its hard limit", StringComparison.Ordinal));
        Assert.Contains("7.5M tokens", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.Contains("Filed AER-2 to continue: Continue: A ticket", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(comments, c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal));
    }

    /// <summary>HA-337's mirror of <see cref="A_usage_limit_with_nothing_to_push_writes_no_comment_either"/>.</summary>
    [Fact]
    public async Task A_hard_limit_with_nothing_to_push_still_writes_the_one_comment()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", issue: Fixtures.Issue("AER-1", type: "story"))
            with
            { Playbook = Fixtures.Playbook(budget: 5) });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Nothing, null, null, null);
        h.Wire.Json("POST", "/api/issues", Fixtures.Issue("AER-2", title: "Continue: A ticket", parentKey: "AER-1"));
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments, c => c.Body.Contains("hit its hard limit", StringComparison.Ordinal));
        Assert.Contains("nothing to push", comment.Body, StringComparison.Ordinal);
        Assert.Contains("Filed AER-2 to continue", comment.Body, StringComparison.Ordinal);
    }

    /// <summary>A task's parent is never a task - HA-337 files the continuation under the task's own parent.</summary>
    [Fact]
    public async Task A_hard_limited_task_files_its_continuation_under_its_own_parent()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", issue: Fixtures.Issue("AER-1", type: "task", parentKey: "AER-0"))
            with
            { Playbook = Fixtures.Playbook(budget: 5) });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Wire.Json("POST", "/api/issues", Fixtures.Issue("AER-2", title: "Continue: A ticket", parentKey: "AER-0"));
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var filed = Assert.Single(h.Wire.To("POST", "/api/issues")).Read<IssueCreateRequest>();
        Assert.Equal("AER-0", filed.ParentKey);
    }

    /// <summary>A hard-limited ticket with no parent to file under names that on the ticket instead of filing anything.</summary>
    [Fact]
    public async Task A_hard_limited_task_with_no_parent_files_nothing_and_says_so()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", issue: Fixtures.Issue("AER-1", type: "task", parentKey: null))
            with
            { Playbook = Fixtures.Playbook(budget: 5) });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke(Fixtures.Init());
            onLine?.Invoke(Fixtures.AssistantUsage("msg-1", input: 7_000_000, output: 500_000));
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Wire.To("POST", "/api/issues"));

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments, c => c.Body.Contains("hit its hard limit", StringComparison.Ordinal));
        Assert.Contains("could not be filed", comment.Body, StringComparison.Ordinal);
    }

    /// <summary>
    /// HA-1990: the mirror of <see cref="A_usage_limit_pushes_the_branch_and_writes_no_comment"/> -
    /// an unservable model takes the same push-then-one-comment path, not the
    /// stall path, for the same reason a usage limit and a preemption do: the
    /// session did not get to say whether what it left is fit to publish.
    /// </summary>
    [Fact]
    public async Task A_model_refusal_pushes_the_branch_and_writes_one_comment_instead_of_the_tidy_one()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(model: "fable") });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, null) } };
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        // Pushed before Leave finds the tree, so what Leave sees is already clean.
        Assert.Equal(
            [$"prepare {h.Root}", $"enter {h.Root}", $"push {h.Root}", $"leave {h.Root}"],
            h.Workspace.Calls);

        var comments = h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()).ToList();
        var comment = Assert.Single(comments);
        Assert.Contains("fable", comment.Body, StringComparison.Ordinal);
        Assert.Contains("no longer offers", comment.Body, StringComparison.Ordinal);
        Assert.Contains("for the rest of this run", comment.Body, StringComparison.Ordinal);
        Assert.Contains("aer-1-thing was pushed, now at abc1234", comment.Body, StringComparison.Ordinal);
        Assert.Contains("fake-agent --resume fake-session-1", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(comments, c => c.Body.StartsWith("The runner tidied", StringComparison.Ordinal));

        // No question is opened, and nothing blocks the next pass from picking
        // this ticket straight back up.
        Assert.DoesNotContain(comments, c => c.Kind == "question");
    }

    /// <summary>HA-1990's mirror of the usage limit's own "until" phrasing.</summary>
    [Fact]
    public async Task A_model_refusal_with_a_known_reset_says_until_not_for_the_rest_of_the_run()
    {
        using var h = new Harness(clock: new FakeTimeProvider(DateTimeOffset.Parse("2026-09-28T20:00:00+00:00")));
        Board(h, work: Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(model: "fable") });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Pushed, "aer-1-thing", "abc1234", null);
        var resetAt = DateTimeOffset.Parse("2026-09-29T19:40:00+00:00");
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, resetAt) } };
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var comment = Assert.Single(
            h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()));
        Assert.Contains("until", comment.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("for the rest of this run", comment.Body);
    }

    /// <summary>HA-1990's mirror of <see cref="A_usage_limit_with_nothing_to_push_writes_no_comment_either"/>.</summary>
    [Fact]
    public async Task A_model_refusal_with_nothing_to_push_still_writes_the_one_comment()
    {
        using var h = new Harness();
        Board(h, work: Fixtures.Work("AER-1", from: "In Review") with { Playbook = Fixtures.Playbook(model: "fable") });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.PushFor[h.Root] = new LimitPushed(LimitPush.Nothing, null, null, null);
        var runtime = h.Runtime with { Adapter = new FakeAdapter { ModelRefused = new ModelRefusal.Recognised(null, null) } };
        h.Sessions.Behaviour = (_, onLine, _) =>
        {
            onLine?.Invoke("FAKE-RESULT fake-session-1|Did a fake thing|In fake detail.|7|2.5|45000");
            return Task.FromResult(new SessionResult(1, ""));
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        var comment = Assert.Single(
            h.Wire.To("POST", "/api/issues/AER-1/comments").Select(c => c.Read<CommentCreateRequest>()));
        Assert.Contains("nothing to push", comment.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_recorded_pull_request_is_synced_and_none_is_not()
    {
        using var with = new Harness();
        Board(with, pullRequest: "https://forge.example/pr/1");
        await new GoToWorkCommand(with.Runtime).RunAsync(["--once"], default);
        Assert.True(Assert.Single(with.Workspace.Left).Sync);

        using var without = new Harness();
        Board(without);
        await new GoToWorkCommand(without.Runtime).RunAsync(["--once"], default);
        Assert.False(Assert.Single(without.Workspace.Left).Sync);
    }

    [Fact]
    public async Task A_contributions_recorded_branch_is_handed_to_leaving()
    {
        using var h = new Harness();
        Board(h, work: Recorded(Fixtures.Work("AER-1", from: "In Review")), pullRequest: "https://forge.example/pr/1");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal("ar-77-something", Assert.Single(h.Workspace.Left).RecordedBranch);
    }

    [Fact]
    public async Task A_row_with_no_recorded_branch_hands_leaving_none()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pr/1");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Null(Assert.Single(h.Workspace.Left).RecordedBranch);
    }

    [Fact]
    public async Task A_recheck_of_a_contribution_checks_its_recorded_branch()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);
        h.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Says(MergeVerdicts.Clean);
        h.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Says(MergeVerdicts.Clean);

        await lifecycle.RecheckAsync(Recorded(work), chosen, default);

        Assert.Equal(
            ["check /checkouts/one AER-1 ar-77-something", "check /checkouts/two AER-1 ar-77-something"],
            h.Workspace.Calls);
    }

    // ---- What LeaveAsync hands back ----

    [Fact]
    public async Task LeaveAsync_reports_a_branch_on_origin_with_no_pull_request_recorded()
    {
        using var h = new Harness();
        Board(h);
        h.Wire.Json("PUT", "/api/issues/AER-1/merge-check", Fixtures.MergeCheck());
        h.Workspace.FoundFor[h.Root] = Found(MergeVerdicts.Clean);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default);

        Assert.False(left.HasPullRequest);
        Assert.True(left.BranchOnOrigin);
    }

    [Fact]
    public async Task LeaveAsync_reports_a_branch_on_origin_with_a_pull_request_recorded()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");
        h.Wire.Json("PUT", "/api/issues/AER-1/merge-check", Fixtures.MergeCheck());
        h.Workspace.FoundFor[h.Root] = Found(MergeVerdicts.Clean);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default);

        Assert.True(left.HasPullRequest);
        Assert.True(left.BranchOnOrigin);
    }

    [Fact]
    public async Task LeaveAsync_carries_the_entered_branchs_origin_tip_and_the_signing_to_leave()
    {
        using var h = new Harness();
        Board(h);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);
        var signing = new CommitSigning(Signing.Works, true);
        var entered = new BranchEntry { Path = h.Root, Kind = BranchKind.Entered, Branch = "ha-31-thing", OriginSha = "deadbeef" };

        await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default, entered: [entered], signing: signing);

        Assert.Equal(new Carrying("deadbeef", signing), Assert.Single(h.Workspace.LeftCarrying));
    }

    [Fact]
    public async Task LeaveAsync_carries_no_origin_tip_for_a_checkout_that_had_no_branch_at_entry()
    {
        using var h = new Harness();
        Board(h);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);
        var signing = new CommitSigning(Signing.Off, true);
        var entered = new BranchEntry { Path = h.Root, Kind = BranchKind.None, Cut = "ha-31-thing" };

        await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default, entered: [entered], signing: signing);

        Assert.Equal(new Carrying(null, signing), Assert.Single(h.Workspace.LeftCarrying));
    }

    [Fact]
    public async Task LeaveAsync_carries_nothing_without_an_entered_branch_or_signing()
    {
        using var h = new Harness();
        Board(h);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default);

        Assert.Null(Assert.Single(h.Workspace.LeftCarrying));
    }

    [Fact]
    public async Task LeaveAsync_with_no_branch_on_origin_reports_neither()
    {
        using var h = new Harness();
        Board(h);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(Fixtures.Work("AER-1", from: "In Review"), chosen, ownsTicket: true, default);

        Assert.False(left.HasPullRequest);
        Assert.False(left.BranchOnOrigin);
    }

    [Fact]
    public async Task LeaveAsync_on_a_trunk_landing_project_never_asks_about_a_pull_request()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(
            Fixtures.Work("AER-1", from: "In Review", landing: Landings.Trunk), chosen, ownsTicket: true, default);

        Assert.False(left.HasPullRequest);
        Assert.False(Assert.Single(h.Workspace.Left).Sync);
    }

    [Fact]
    public async Task LeaveAsync_on_a_trunk_landing_project_with_no_landing_recorded_reports_it_missing()
    {
        using var h = new Harness();
        Board(h, landings: []);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(
            Fixtures.Work("AER-1", from: "In Review", landing: Landings.Trunk), chosen, ownsTicket: true, default);

        Assert.False(left.HasLanding);
    }

    [Fact]
    public async Task LeaveAsync_on_a_trunk_landing_project_with_a_landing_recorded_reports_it_present()
    {
        using var h = new Harness();
        Board(h, landings: [Fixtures.Landing()]);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var left = await new Lifecycle(h.Runtime).LeaveAsync(
            Fixtures.Work("AER-1", from: "In Review", landing: Landings.Trunk), chosen, ownsTicket: true, default);

        Assert.True(left.HasLanding);
    }

    // ---- What EnterAsync/Plan compute for a trunk-landing project ----

    [Fact]
    public async Task EnterAsync_on_a_trunk_landing_project_enters_a_trunk_landing_branch()
    {
        using var h = new Harness();
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var entering = await new Lifecycle(h.Runtime).EnterAsync(
            Fixtures.Work("AER-1", landing: Landings.Trunk), chosen, default);

        Assert.True(Assert.Single(entering.Entries).TrunkLanding);
    }

    [Fact]
    public async Task EnterAsync_on_a_pull_request_project_enters_a_branch_that_is_not_trunk_landing()
    {
        using var h = new Harness();
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var entering = await new Lifecycle(h.Runtime).EnterAsync(Fixtures.Work("AER-1"), chosen, default);

        Assert.False(Assert.Single(entering.Entries).TrunkLanding);
    }

    [Fact]
    public void Plan_on_a_trunk_landing_project_plans_a_trunk_landing_branch()
    {
        using var h = new Harness();
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var plan = new Lifecycle(h.Runtime).Plan(Fixtures.Work("AER-1", landing: Landings.Trunk), chosen);

        Assert.True(Assert.Single(plan).TrunkLanding);
    }

    [Fact]
    public void Plan_on_a_pull_request_project_plans_a_branch_that_is_not_trunk_landing()
    {
        using var h = new Harness();
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        var plan = new Lifecycle(h.Runtime).Plan(Fixtures.Work("AER-1"), chosen);

        Assert.False(Assert.Single(plan).TrunkLanding);
    }

    [Fact]
    public async Task A_dry_run_on_a_trunk_landing_project_says_so_and_changes_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1", landing: Landings.Trunk));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        Assert.Contains(h.Say.Said, l => l.StartsWith("# would enter:", StringComparison.Ordinal)
            && l.Contains("this project lands on the trunk", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Method != "GET"));
    }

    [Fact]
    public async Task A_dry_run_on_an_issue_holding_both_texts_prints_the_specification_as_the_brief()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1", issue: Fixtures.Issue(
                "AER-1", description: "The person's own words.", specification: "What the session is to build.",
                specificationWrittenBy: "a-runner", specificationWrittenByKind: "key")));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        Assert.Contains("The ticket's Specification, written by a session:", printed, StringComparison.Ordinal);
        Assert.Contains("The person's own description is on the ticket too; `hatch show AER-1` prints both.", printed, StringComparison.Ordinal);
        Assert.Contains("What the session is to build.", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("The person's own words.", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("would only print it again", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_prints_the_changed_description_when_the_board_sends_what_it_was()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1",
            issue: Fixtures.Issue(
                "AER-1", description: "Make the button green.", specification: "What the session is to build.",
                specificationWrittenBy: "a-runner", specificationWrittenByKind: "key"),
            sinceBreakdown: new WorkSinceBreakdownDto("Make the button blue.", null)));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        Assert.Contains("## The description has changed", printed, StringComparison.Ordinal);
        Assert.Contains("Make the button [-blue.-] {+green.+}", printed, StringComparison.Ordinal);
        Assert.Contains("What the session is to build.", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_on_a_parent_sent_back_prints_the_rows_words_the_change_and_where_each_child_stands()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-12", PromptTests.SentBackWithChildren());

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-12", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        var row = printed.IndexOf("Where the prompt lists its children, revise them and file no second set.", StringComparison.Ordinal);
        var change = printed.IndexOf("## The description has changed", StringComparison.Ordinal);
        var children = printed.IndexOf("## Its children", StringComparison.Ordinal);
        Assert.True(row >= 0 && change > row && children > change, "the row's words, the change, then the children");
        Assert.Contains("Make the button [-blue.-] {+green.+}", printed[change..children], StringComparison.Ordinal);
        Assert.Contains("(To Do)", printed[children..], StringComparison.Ordinal);
        Assert.Contains("(In Review)", printed[children..], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_prints_the_title_s_level_and_what_it_allows()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1", issue: Fixtures.Issue("AER-1") with { TitleLevel = "locked" }));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        Assert.Contains("The title of this ticket is at level `locked`: change nothing about it.", printed, StringComparison.Ordinal);
        Assert.Contains("The level holds whatever the playbook above says.", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_prints_the_specification_a_person_edited_when_the_board_sends_what_it_was()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1",
            issue: Fixtures.Issue(
                "AER-1", description: "The person's own words.", specification: "Build the new thing.",
                specificationWrittenBy: "a-person", specificationWrittenByKind: "person"),
            sinceBreakdown: new WorkSinceBreakdownDto(null, "Build the old thing.")));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        Assert.Contains("## A person edited the Specification", printed, StringComparison.Ordinal);
        Assert.Contains("Build the [-old-] {+new+} thing.", printed, StringComparison.Ordinal);
        Assert.Contains("Keep their change. A rewrite of the Specification carries it through, and does not put back what they took out.", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("## The description has changed", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_prints_both_sections_in_order_when_the_board_sends_both_texts()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1",
            issue: Fixtures.Issue(
                "AER-1", description: "Make the button green.", specification: "Build the new thing.",
                specificationWrittenBy: "a-person", specificationWrittenByKind: "person"),
            sinceBreakdown: new WorkSinceBreakdownDto("Make the button blue.", "Build the old thing.")));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        var description = printed.IndexOf("## The description has changed", StringComparison.Ordinal);
        var specification = printed.IndexOf("## A person edited the Specification", StringComparison.Ordinal);
        Assert.True(description >= 0 && specification > description, "the description's section, then the Specification's");
        Assert.Contains("Make the button [-blue.-] {+green.+}", printed[description..specification], StringComparison.Ordinal);
        Assert.Contains("Build the [-old-] {+new+} thing.", printed[specification..], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dry_run_against_a_board_that_sends_no_record_prints_the_prompt_as_before()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1",
            issue: Fixtures.Issue(
                "AER-1", description: "Make the button green.", specification: "What the session is to build.",
                specificationWrittenBy: "a-runner", specificationWrittenByKind: "key")));

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        var printed = string.Join('\n', h.Say.Said);
        Assert.DoesNotContain("The description has changed", printed, StringComparison.Ordinal);
        Assert.Contains("What the session is to build.", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_lease_puts_the_tree_back_and_writes_nothing()
    {
        using var h = new Harness();
        Board(h, taken: true);
        h.Workspace.LeaveNotes.Add("a note that must not be written");
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Workspace.Left);
        Assert.Contains($"return {h.Root}", h.Workspace.Calls);
        Assert.Empty(Tidied(h));
    }

    [Fact]
    public async Task A_tidy_that_throws_does_not_fail_the_increment_or_keep_the_lease()
    {
        using var h = new Harness();
        Board(h, comments: HttpStatusCode.Forbidden);
        h.Workspace.LeaveNotes.Add("something");

        Assert.Equal(0, await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default));

        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
        Assert.Contains(h.Say.Complained, l => l.Contains("could not be left tidy, or the ticket told"));
    }

    // ---- hatch work ----

    [Fact]
    public async Task Work_does_not_stash_and_starts_and_ends_the_tree_as_the_loop_does()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Entry = (path, _) => On(path);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Equal([false], h.Workspace.Stashed);
        Assert.Equal([$"prepare {h.Root}", $"enter {h.Root}", $"leave {h.Root}"], h.Workspace.Calls);
        Assert.Contains("on `aer-1-thing`", Assert.Single(h.Sessions.Spawned).Prompt);
    }

    [Fact]
    public async Task Work_on_a_tree_that_will_not_reset_spawns_nothing_and_gives_the_ticket_back()
    {
        using var h = new Harness();
        Board(h);
        h.Workspace.Answer = Reset.Never;

        Assert.Equal(1, await new WorkCommand(h.Runtime).RunAsync(["AER-1"], default));

        Assert.Empty(h.Sessions.Spawned);
        Assert.Single(h.Wire.To("DELETE", "/api/issues/AER-1/claim"));
    }

    [Fact]
    public async Task A_dry_run_prints_the_branch_it_would_start_on_and_changes_nothing()
    {
        using var h = new Harness();
        h.Wire.Json("GET", "/api/work/AER-1", Fixtures.Work("AER-1"));
        h.Workspace.Entry = (path, _) => On(path, merge: MergeOutcome.Clean);

        Assert.Equal(0, await new WorkCommand(h.Runtime).RunAsync(["AER-1", "--dry-run"], default));

        Assert.Equal([$"plan {h.Root}"], h.Workspace.Calls);
        Assert.Empty(h.Workspace.Prepared);
        Assert.Contains(h.Say.Said, l => l.StartsWith("# would enter:", StringComparison.Ordinal)
            && l.Contains("would be on aer-1-thing", StringComparison.Ordinal));
        Assert.Contains(h.Say.Said, l => l.Contains("## The branch", StringComparison.Ordinal));
        Assert.Empty(h.Wire.Calls.Where(c => c.Method != "GET"));
    }

    // ---- What origin's branch now looks like ----

    private static Verdict Found(string kind = MergeVerdicts.Conflicted) =>
        new(kind, "main", new string('a', 40), "aer-1-thing", new string('b', 40), kind == MergeVerdicts.Conflicted ? ["a.txt"] : []);

    private static List<Call> Verdicts(Harness h) => [.. h.Wire.To("PUT", "/api/issues/AER-1/merge-check")];

    [Fact]
    public async Task What_leaving_found_is_put_under_the_checkouts_remote()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");
        h.Wire.Json("PUT", "/api/issues/AER-1/merge-check", Fixtures.MergeCheck());
        h.Workspace.FoundFor[h.Root] = Found();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var put = Assert.Single(Verdicts(h)).Read<MergeCheckRequest>();
        Assert.Equal("https://example.test/repo.git", put.Remote);
        Assert.Equal(MergeVerdicts.Conflicted, put.Verdict);
        Assert.Equal(["a.txt"], put.Files);
        Assert.Equal("test:/checkout", put.Runner);
    }

    [Fact]
    public async Task A_bound_project_puts_it_under_the_bindings_own_remote_for_each_checkout()
    {
        using var h = new Harness();
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", primary: false, matchedRemote: "https://example.test/two.git");
        Board(h, work: Fixtures.Work("AER-1", from: "In Review", repositories: [one, two]), pullRequest: "https://forge.example/pulls/1");
        h.Wire.Json("PUT", "/api/issues/AER-1/merge-check", Fixtures.MergeCheck());
        h.Workspace.FoundFor["/checkouts/two"] = Found();

        var runtime = h.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };

        await new GoToWorkCommand(runtime).RunAsync(["--once"], default);

        Assert.Equal("https://example.test/two.git", Assert.Single(Verdicts(h)).Read<MergeCheckRequest>().Remote);
    }

    [Fact]
    public async Task Nothing_found_reports_nothing()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(Verdicts(h));
    }

    /// <summary>
    /// A verdict the board refuses is a line of its own, and the comment about
    /// the tree is still written.
    /// </summary>
    [Fact]
    public async Task A_refused_verdict_still_writes_the_tidy_comment()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");
        h.Wire.Reply("PUT", "/api/issues/AER-1/merge-check", HttpStatusCode.BadRequest, "\"no\"");
        h.Workspace.FoundFor[h.Root] = Found();
        h.Workspace.LeaveNotes.Add("something was left");

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Single(Verdicts(h));
        Assert.Single(Tidied(h));
        Assert.Contains(h.Say.Complained, l => l.Contains("would not take the verdict", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lost_lease_puts_nothing()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1", taken: true);
        h.Wire.Json("PUT", "/api/issues/AER-1/merge-check", Fixtures.MergeCheck());
        h.Workspace.FoundFor[h.Root] = Found();
        h.Sessions.Behaviour = FakeSessions.UntilStopped();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(Verdicts(h));
        Assert.Empty(h.Workspace.Left);
    }

    [Fact]
    public async Task A_checkout_with_no_origin_and_nothing_to_report_under_is_left_alone()
    {
        using var h = new Harness();
        Board(h, pullRequest: "https://forge.example/pulls/1");
        h.Workspace.FoundFor[h.Root] = Found();

        await new GoToWorkCommand(h.Runtime with { Checkouts = [new CheckoutEntry(h.Root, null, Standing: true)] })
            .RunAsync(["--once"], default);

        Assert.Empty(Verdicts(h));
    }

    // ---- Asking again about a conflict ----

    private static readonly string TrunkSha = new('a', 40);

    private static Verdict Says(string kind, params string[] files) =>
        new(kind, "main", TrunkSha, "aer-1-thing", new string('b', 40), files);

    /// <summary>Two checkouts of two repositories, as a project that binds both would resolve to.</summary>
    private static (Lifecycle Lifecycle, Checkouts.Choice Chosen, WorkDto Work) TwoRepositories(
        Harness h, HttpStatusCode put = HttpStatusCode.OK)
    {
        var runtime = h.Runtime with
        {
            Checkouts =
            [
                new CheckoutEntry("/checkouts/one", "https://example.test/one.git", Standing: true),
                new CheckoutEntry("/checkouts/two", "https://example.test/two.git", Standing: false),
            ],
        };

        var chosen = new Checkouts.Choice(
            "/checkouts/one", ["/checkouts/two"],
            [("/checkouts/one", null), ("/checkouts/two", null)],
            [
                new Checkouts.RepositoryLine("/checkouts/one", "https://example.test/one.git", true, null),
                new Checkouts.RepositoryLine("/checkouts/two", "https://example.test/two.git", false, null),
            ]);

        h.Wire.Reply(
            "PUT", "/api/issues/AER-1/merge-check", put,
            put == HttpStatusCode.OK ? System.Text.Json.JsonSerializer.Serialize(Fixtures.MergeCheck(), Fixtures.Json) : "\"no\"");
        return (new Lifecycle(runtime), chosen, Fixtures.ConflictWork("AER-1"));
    }

    [Fact]
    public async Task A_recheck_checks_every_checkout_and_puts_every_verdict_under_its_own_remote()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);
        h.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Says(MergeVerdicts.Clean);
        h.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Says(MergeVerdicts.Conflicted, "a.txt");

        var found = await lifecycle.RecheckAsync(work, chosen, default);

        Assert.Equal(["check /checkouts/one AER-1", "check /checkouts/two AER-1"], h.Workspace.Calls);
        Assert.False(found.Unknown);
        Assert.True(found.Reported);
        Assert.Equal(["/checkouts/two"], found.Conflicts.Select(c => c.Path));
        Assert.Equal(["a.txt"], found.Files);

        var puts = h.Wire.To("PUT", "/api/issues/AER-1/merge-check").Select(c => c.Read<MergeCheckRequest>()).ToList();
        Assert.Equal(["https://example.test/one.git", "https://example.test/two.git"], puts.Select(p => p.Remote));
    }

    [Fact]
    public async Task A_recheck_does_not_fetch_because_the_reset_already_did()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);

        await lifecycle.RecheckAsync(work, chosen, default);

        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("fetch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_recheck_that_cannot_read_one_checkout_is_unknown_and_still_reports_the_other()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);
        h.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Says(MergeVerdicts.Clean);

        var found = await lifecycle.RecheckAsync(work, chosen, default);

        Assert.True(found.Unknown);
        Assert.Single(found.Verdicts);
        Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/merge-check"));
    }

    [Fact]
    public async Task A_recheck_whose_verdict_the_board_refused_says_it_was_not_reported()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h, HttpStatusCode.BadRequest);
        h.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Says(MergeVerdicts.Clean);
        h.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Says(MergeVerdicts.Clean);

        var found = await lifecycle.RecheckAsync(work, chosen, default);

        Assert.False(found.Reported);
        Assert.False(found.Unknown);
        Assert.Empty(found.Conflicts);
    }

    [Fact]
    public async Task A_judgement_fetches_each_checkout_first_and_then_checks_and_reports_the_same_way()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);
        h.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Says(MergeVerdicts.Clean);
        h.Workspace.Verdicts[("/checkouts/two", "AER-1")] = Says(MergeVerdicts.Clean);

        var found = await lifecycle.JudgeAsync(work, chosen, default);

        Assert.Equal(
            [
                "fetch /checkouts/one", "check /checkouts/one AER-1",
                "fetch /checkouts/two", "check /checkouts/two AER-1",
            ],
            h.Workspace.Calls);
        Assert.Empty(found.Conflicts);
        Assert.Equal(2, h.Wire.To("PUT", "/api/issues/AER-1/merge-check").Count);
    }

    [Fact]
    public async Task A_judgement_whose_fetch_failed_is_unknown_for_that_checkout_and_does_not_check_it()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoRepositories(h);
        h.Workspace.FetchAnswer = false;
        h.Workspace.Verdicts[("/checkouts/one", "AER-1")] = Says(MergeVerdicts.Clean);

        var found = await lifecycle.JudgeAsync(work, chosen, default);

        Assert.True(found.Unknown);
        Assert.DoesNotContain(h.Workspace.Calls, c => c.StartsWith("check", StringComparison.Ordinal));
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/merge-check"));
    }

    // ---- The build recheck and its judgement ----

    private static readonly string BuildTip = new('b', 40);
    private static readonly string PushedTip = new('e', 40);

    private static RemoteHeads HeadsAt(string tip) =>
        new("main", new Dictionary<string, string> { ["main"] = TrunkSha, ["aer-1-thing"] = tip });

    /// <summary>The same two checkouts, over a project that binds both, holding the verdicts it is told to.</summary>
    private static (Lifecycle Lifecycle, Checkouts.Choice Chosen, WorkDto Work) TwoBuilds(
        Harness h, params BuildCheckDto[] builds)
    {
        var (lifecycle, chosen, _) = TwoRepositories(h);
        var one = Fixtures.Repository("https://example.test/one.git", "example.test/one", primary: true, matchedRemote: "https://example.test/one.git");
        var two = Fixtures.Repository("https://example.test/two.git", "example.test/two", primary: false, matchedRemote: "https://example.test/two.git");

        h.Wire.Json("PUT", "/api/issues/AER-1/build-check", Fixtures.Build());
        foreach (var path in new[] { "/checkouts/one", "/checkouts/two" }) h.Workspace.HeadsFor[path] = HeadsAt(BuildTip);

        return (lifecycle, chosen, Fixtures.BuildWork("AER-1", builds, [one, two]));
    }

    [Fact]
    public async Task A_build_recheck_across_two_repositories_reads_only_the_one_that_failed_and_fetches_its_logs()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(
            h,
            Fixtures.Build(BuildVerdicts.Passed, "example.test/one"),
            Fixtures.Build(BuildVerdicts.Failed, "example.test/two", failing: ["web"]));
        h.Forge.Reading = (path, _) => new ForgeAnswer(
            new BuildRead(BuildVerdicts.Failed, [new FailingCheck("web", null, 7)]), null);
        h.Forge.Excerpts["web"] = "boom";

        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        Assert.Equal(["/checkouts/two " + BuildTip], h.Forge.Reads.Select(r => r).ToList());
        Assert.Equal(["example.test/two"], h.Forge.Canonicals);
        Assert.Equal(["web"], h.Forge.Logs);
        Assert.False(found.Unknown);
        Assert.True(found.Reported);

        var repo = Assert.Single(found.StillFailing);
        Assert.Equal("/checkouts/two", repo.Path);
        Assert.Equal("boom", Assert.Single(repo.Failing).Excerpt);

        var put = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/build-check")).Read<BuildCheckRequest>();
        Assert.Equal("https://example.test/two.git", put.Remote);
        Assert.False(put.PushedByIncrement);
    }

    private static WorkDto Recorded(WorkDto work, string branch = "ar-77-something") =>
        work with
        {
            Issue = work.Issue with
            {
                Contribution = new ContributionDto(null, branch, "someone", "NONE", DateTimeOffset.UnixEpoch, "runner"),
            },
        };

    [Fact]
    public async Task A_build_recheck_of_a_contribution_reads_the_tip_of_its_recorded_branch_and_not_a_key_named_one()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        foreach (var path in new[] { "/checkouts/one", "/checkouts/two" })
            h.Workspace.HeadsFor[path] = new RemoteHeads("main", new Dictionary<string, string>
            {
                ["main"] = TrunkSha, ["aer-1-thing"] = BuildTip, ["ar-77-something"] = PushedTip,
            });
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);

        await lifecycle.RecheckBuildAsync(Recorded(work), chosen, default);

        Assert.Equal(["/checkouts/one " + PushedTip], h.Forge.Reads);
        var put = Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/build-check")).Read<BuildCheckRequest>();
        Assert.Equal(PushedTip, put.Sha);
    }

    [Fact]
    public async Task A_build_recheck_of_a_contribution_whose_recorded_branch_is_gone_reads_nothing()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));

        var found = await lifecycle.RecheckBuildAsync(Recorded(work), chosen, default);

        Assert.True(found.Unknown);
        Assert.Empty(h.Forge.Reads);
    }

    [Fact]
    public async Task A_task_on_its_storys_shared_branch_ignores_a_recorded_branch()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Workspace.HeadsFor["/checkouts/one"] = new RemoteHeads("main", new Dictionary<string, string>
        {
            ["main"] = TrunkSha, ["aer-9-story"] = PushedTip, ["ar-77-something"] = BuildTip,
        });
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);

        await lifecycle.RecheckBuildAsync(Recorded(work with { BranchKey = "AER-9" }), chosen, default);

        Assert.Equal(["/checkouts/one " + PushedTip], h.Forge.Reads);
    }

    [Fact]
    public async Task A_build_recheck_does_not_fetch_and_reads_the_tip_from_origin_without_touching_the_tree()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);

        await lifecycle.RecheckBuildAsync(work, chosen, default);

        Assert.Equal(["heads /checkouts/one"], h.Workspace.Calls);
    }

    [Fact]
    public async Task A_build_recheck_whose_tip_moved_reports_the_new_tips_build_and_says_there_is_nothing_to_fix_on_the_old()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Workspace.HeadsFor["/checkouts/one"] = HeadsAt(PushedTip);
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);

        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        Assert.Empty(found.StillFailing);
        Assert.False(found.Unknown);
        Assert.Equal(PushedTip, Assert.Single(h.Wire.To("PUT", "/api/issues/AER-1/build-check")).Read<BuildCheckRequest>().Sha);
        Assert.Empty(h.Forge.Logs);
    }

    [Fact]
    public async Task A_build_recheck_of_an_ambiguous_branch_is_unknown_and_reads_nothing()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Workspace.HeadsFor["/checkouts/one"] = new RemoteHeads("main", new Dictionary<string, string>
        {
            ["main"] = TrunkSha, ["aer-1-thing"] = BuildTip, ["aer-1-other"] = PushedTip,
        });

        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        Assert.True(found.Unknown);
        Assert.Empty(h.Forge.Reads);
        Assert.Empty(h.Wire.To("PUT", "/api/issues/AER-1/build-check"));

        var line = Assert.Single(h.Say.Complained);
        Assert.Contains("aer-1-other", line);
        Assert.Contains("aer-1-thing", line);
    }

    [Fact]
    public async Task A_build_recheck_of_two_branches_reads_the_one_its_merge_check_names()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Workspace.HeadsFor["/checkouts/one"] = new RemoteHeads("main", new Dictionary<string, string>
        {
            ["main"] = TrunkSha, ["aer-1-old"] = PushedTip, ["aer-1-thing"] = BuildTip,
        });
        work = work with
        {
            Issue = work.Issue with
            {
                MergeChecks = [Fixtures.MergeCheck(MergeVerdicts.Clean, "main", "example.test/one") with { Branch = "aer-1-thing" }],
            },
        };
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);

        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        Assert.Equal(["/checkouts/one " + BuildTip], h.Forge.Reads.ToList());
        Assert.False(found.Unknown);
        Assert.Equal("aer-1-thing", Assert.Single(found.StillFailing).Branch);
    }

    [Fact]
    public async Task A_build_judgement_marks_a_moved_tip_pending_and_pushed_and_says_nothing_for_one_that_stayed()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(
            h,
            Fixtures.Build(BuildVerdicts.Failed, "example.test/one"),
            Fixtures.Build(BuildVerdicts.Failed, "example.test/two"));
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);
        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);
        h.Wire.Replace("PUT", "/api/issues/AER-1/build-check", HttpStatusCode.OK,
            System.Text.Json.JsonSerializer.Serialize(Fixtures.Build(BuildVerdicts.Pending), Fixtures.Json));
        var before = h.Wire.To("PUT", "/api/issues/AER-1/build-check").Count;

        h.Workspace.HeadsFor["/checkouts/one"] = HeadsAt(PushedTip);
        var judged = await lifecycle.JudgeBuildAsync("AER-1", found, chosen, default);

        Assert.True(judged.Pushed);
        Assert.False(judged.Unknown);
        var marked = h.Wire.To("PUT", "/api/issues/AER-1/build-check").Skip(before).Select(c => c.Read<BuildCheckRequest>()).ToList();
        var mark = Assert.Single(marked);
        Assert.Equal("https://example.test/one.git", mark.Remote);
        Assert.Equal(PushedTip, mark.Sha);
        Assert.Equal(BuildVerdicts.Pending, mark.Verdict);
        Assert.True(mark.PushedByIncrement);
    }

    [Fact]
    public async Task A_build_judgement_that_finds_every_tip_where_it_was_says_nothing_was_pushed()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);
        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        var judged = await lifecycle.JudgeBuildAsync("AER-1", found, chosen, default);

        Assert.False(judged.Pushed);
        Assert.False(judged.Unknown);
    }

    [Fact]
    public async Task A_build_judgement_that_cannot_read_origin_is_unknown()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/one"));
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);
        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);
        h.Workspace.HeadsFor["/checkouts/one"] = null;

        var judged = await lifecycle.JudgeBuildAsync("AER-1", found, chosen, default);

        Assert.False(judged.Pushed);
        Assert.True(judged.Unknown);
    }

    [Fact]
    public async Task A_build_recheck_in_a_repository_the_runner_has_no_checkout_of_is_unknown_and_not_clear()
    {
        using var h = new Harness();
        var (lifecycle, chosen, work) = TwoBuilds(h, Fixtures.Build(BuildVerdicts.Failed, "example.test/elsewhere"));

        var found = await lifecycle.RecheckBuildAsync(work, chosen, default);

        // Not "no longer failing": that would send the pass straight back to the
        // same issue.
        Assert.True(found.Unknown);
        Assert.Empty(found.StillFailing);
        Assert.Empty(h.Forge.Reads);
        Assert.Contains(h.Say.Complained, l => l.Contains("no checkout here holds the repository", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_build_recheck_for_a_project_that_binds_nothing_takes_any_failed_verdict_as_the_standing_checkouts()
    {
        using var h = new Harness();
        h.Wire.Json("PUT", "/api/issues/AER-1/build-check", Fixtures.Build());
        h.Workspace.HeadsFor[h.Root] = HeadsAt(BuildTip);
        h.Forge.Answer = new ForgeAnswer(new BuildRead(BuildVerdicts.Failed, [new FailingCheck("api", null)]), null);
        var chosen = new Checkouts.Choice(h.Root, [], [(h.Root, null)], []);

        // Another runner spelled the remote its own way.
        var work = Fixtures.BuildWork("AER-1", [Fixtures.Build(BuildVerdicts.Failed, "other.example/o/r")]);

        var found = await new Lifecycle(h.Runtime).RecheckBuildAsync(work, chosen, default);

        Assert.False(found.Unknown);
        Assert.Single(found.StillFailing);
        Assert.Null(h.Forge.Canonicals.Single());
    }

    // ---- Changed since this brief ----

    private static void Created(Harness h) =>
        h.Wire.Json("GET", "/api/issues/AER-1/events", new[]
        {
            new IssueEventDto(1, "somebody", "created", null, DateTimeOffset.UnixEpoch),
        });

    private static IReadOnlyList<PathCommits> Landed() =>
        [new PathCommits(".hatch/dependencies.json", [new TrunkCommit("abc1234", "2026-11-10", "Deps: drop postgres", "On purpose.")])];

    private static WorkDto Naming(string kind = WorkKinds.Advance) =>
        Fixtures.Work("AER-1", from: "In Review", issue: Fixtures.Issue("AER-1", description: "Add to `.hatch/dependencies.json`.")) with { Kind = kind };

    [Fact]
    public async Task A_brief_naming_a_file_that_changed_since_it_was_set_carries_the_commit_into_the_prompt()
    {
        using var h = new Harness();
        Board(h, work: Naming());
        Created(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        var prompt = Assert.Single(h.Sessions.Spawned).Prompt;
        Assert.Contains("## Changed since this brief", prompt);
        Assert.Contains("Deps: drop postgres", prompt);
        Assert.Contains("On purpose.", prompt);
        Assert.Equal([".hatch/dependencies.json"], Assert.Single(h.Workspace.SinceAsked));
    }

    [Fact]
    public async Task A_brief_that_is_a_specification_is_dated_by_its_last_respecified_event()
    {
        using var h = new Harness();
        var respecified = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        var redescribed = DateTimeOffset.Parse("2026-11-25T00:00:00Z");
        var work = Fixtures.Work(
            "AER-1", from: "In Review",
            issue: Fixtures.Issue(
                "AER-1", description: "No path here.", specification: "Add to `.hatch/dependencies.json`.",
                specificationWrittenByKind: "key")) with { Kind = WorkKinds.Advance };
        Board(h, work: work);
        h.Wire.Json("GET", "/api/issues/AER-1/events", new[]
        {
            new IssueEventDto(3, "somebody", "redescribed", null, redescribed),
            new IssueEventDto(2, "somebody", "respecified", null, respecified),
            new IssueEventDto(1, "somebody", "created", null, DateTimeOffset.UnixEpoch),
        });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal([".hatch/dependencies.json"], Assert.Single(h.Workspace.SinceAsked));
        Assert.Equal(respecified, Assert.Single(h.Workspace.SinceAt));
    }

    [Fact]
    public async Task A_brief_that_is_a_description_is_still_dated_by_its_last_redescribed_event()
    {
        using var h = new Harness();
        var respecified = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        var redescribed = DateTimeOffset.Parse("2026-11-25T00:00:00Z");
        Board(h, work: Naming());
        h.Wire.Json("GET", "/api/issues/AER-1/events", new[]
        {
            new IssueEventDto(3, "somebody", "respecified", null, respecified),
            new IssueEventDto(2, "somebody", "redescribed", null, redescribed),
            new IssueEventDto(1, "somebody", "created", null, DateTimeOffset.UnixEpoch),
        });
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal(redescribed, Assert.Single(h.Workspace.SinceAt));
    }

    /// <summary>
    /// Serves the events route the way the real one does: only the kinds asked for, newest first,
    /// <c>limit</c> to a page (100 where none is given). Seeds 149 newer status changes over one
    /// edit of <paramref name="kind"/>, plus the creation.
    /// </summary>
    private static void BusyIssue(Harness h, string kind, DateTimeOffset editedAt)
    {
        var all = new List<IssueEventDto> { new(1, "somebody", "created", null, DateTimeOffset.UnixEpoch), new(2, "somebody", kind, null, editedAt) };
        for (var i = 0; i < 149; i++)
            all.Add(new IssueEventDto(3 + i, "somebody", "status_changed", null, editedAt.AddHours(1 + i)));
        Assert.Equal(151, all.Count);

        h.Wire.Serve("GET", "/api/issues/AER-1/events", call =>
        {
            var query = System.Web.HttpUtility.ParseQueryString(call.Query);
            var kinds = query.GetValues("kind");
            var limit = query["limit"] is { } l ? int.Parse(l) : 100;
            var page = all
                .Where(e => kinds is null || kinds.Contains(e.Kind))
                .OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .Take(limit)
                .ToList();
            return System.Text.Json.JsonSerializer.Serialize(page, Fixtures.Json);
        });
    }

    private static WorkDto Specified() =>
        Fixtures.Work(
            "AER-1", from: "In Review",
            issue: Fixtures.Issue(
                "AER-1", description: "No path here.", specification: "Add to `.hatch/dependencies.json`.",
                specificationWrittenByKind: "key")) with { Kind = WorkKinds.Advance };

    [Theory]
    [InlineData(true, "respecified")]
    [InlineData(false, "redescribed")]
    public async Task An_issue_with_more_than_a_page_of_events_is_still_dated_by_its_last_edit(bool specified, string kind)
    {
        using var h = new Harness();
        var editedAt = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        Board(h, work: specified ? Specified() : Naming());
        BusyIssue(h, kind, editedAt);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Equal(editedAt, Assert.Single(h.Workspace.SinceAt));
    }

    [Theory]
    [InlineData(true, "respecified")]
    [InlineData(false, "redescribed")]
    public async Task The_events_read_asks_only_for_the_kind_that_sets_the_brief_and_the_creation(bool specified, string kind)
    {
        using var h = new Harness();
        Board(h, work: specified ? Specified() : Naming());
        BusyIssue(h, kind, DateTimeOffset.Parse("2026-11-20T00:00:00Z"));
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        // The increment's own reads of the ticket's split_off events, before and after the work, are other reads.
        var read = Assert.Single(h.Wire.Calls, c => c.Method == "GET" && c.Path == "/api/issues/AER-1/events"
            && !c.Query.Contains("split_off", StringComparison.Ordinal));
        Assert.Equal(new[] { "kind=created", $"kind={kind}" }.Order(), read.Query.TrimStart('?').Split('&').Order());
    }

    [Fact]
    public async Task A_failed_events_read_gives_no_section()
    {
        using var h = new Harness();
        Board(h, work: Naming());
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.DoesNotContain("## Changed since this brief", Assert.Single(h.Sessions.Spawned).Prompt);
        Assert.Empty(h.Workspace.SinceAsked);
    }

    [Fact]
    public async Task A_conflicts_dispatch_is_not_asked()
    {
        using var h = new Harness();
        Board(h, work: Naming(WorkKinds.Conflicts));
        Created(h);
        h.Workspace.Entry = (path, _) => On(path);
        h.Workspace.SinceFor[h.Root] = Landed();

        await new GoToWorkCommand(h.Runtime).RunAsync(["--once"], default);

        Assert.Empty(h.Workspace.SinceAsked);
    }
}
