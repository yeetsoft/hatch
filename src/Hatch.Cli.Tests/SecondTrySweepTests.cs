using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The runner's look at finished runs for the tests that passed only on a second try, and the report to the
/// board that follows. The forge and the board are doubles; the clock is a fake.
/// </summary>
public sealed class SecondTrySweepTests : IDisposable
{
    private const string TrunkBuilds = "/api/trunk-builds";
    private const string Projects = "/api/projects";
    private const string Route = "/api/second-tries";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 9, 27, 2, 0, 0, TimeSpan.Zero));
    private readonly Harness _h;
    private readonly SecondTrySweep _sweep = new();
    private readonly List<string> _complained = [];

    public SecondTrySweepTests()
    {
        _h = new Harness(clock: _clock);
        _h.Wire.Reply("GET", TrunkBuilds, HttpStatusCode.OK, Json(new[] { Fixtures.TrunkBuild() }));
        _h.Wire.Reply("GET", Projects, HttpStatusCode.OK, Json(new[] { Project(filesSecondTries: true) }));
        _h.Runtime.Readout.SetDrives(["AER"]);
    }

    public void Dispose() => _h.Dispose();

    /// <summary>
    /// A board that takes every report and records each case. The wire answers with the first rule that is
    /// left for a route, so a refusal a test wants first is written before this.
    /// </summary>
    private void Accept() =>
        _h.Wire.Serve("POST", Route, call => Json(call.Read<SecondTriesRequest>().Cases.Select(c => new SecondTryOutcomeDto(c.Name, SecondTryOutcomes.Recorded))));

    private Runtime Runtime => _h.Runtime with { Clock = _clock };

    private Task SweepAsync() => _sweep.SweepAsync(Runtime, _complained.Add, default);

    private static string Json(object body) => JsonSerializer.Serialize(body, Fixtures.Json);

    private static ProjectDto Project(bool filesSecondTries) =>
        new(1, "AER", "AER", 0, DateTimeOffset.UnixEpoch, null, null,
            [new ProjectRepositoryDto("https://example.test/repo.git", Fixtures.MergeCanonical, null)],
            null, [], false, false, FilesSecondTryTickets: filesSecondTries);

    private FinishedRun Run(long id, TimeSpan? age = null, int attempt = 1, string? branch = "feature/x") =>
        new(id, id + 1000, attempt, $"https://example.test/repo/actions/runs/{id}", branch, _clock.GetUtcNow() - (age ?? TimeSpan.FromHours(1)));

    private void Forge(params FinishedRun[] runs) => _h.Forge.FinishedRuns = new FinishedRunsAnswer(runs, null);

    private void Marks(long id, params string[] messages) => _h.Forge.RunMarksFor[id + 1000] = new RunMarksAnswer(messages, null);

    private IReadOnlyList<SecondTriesRequest> Posted() =>
        [.. _h.Wire.To("POST", Route).Select(c => c.Read<SecondTriesRequest>())];

    /// <summary>Time passing, with the loop's beat still telling this runner what it drives - or the board's word ages out.</summary>
    private void Later(TimeSpan span)
    {
        _clock.Advance(span);
        _h.Runtime.Readout.SetDrives(["AER"]);
    }

    [Fact]
    public async Task A_runner_that_drives_nothing_reads_nothing()
    {
        _h.Runtime.Readout.SetDrives([]);
        Forge(Run(1));

        await SweepAsync();

        Assert.Empty(_h.Forge.FinishedRunReads);
        Assert.Equal(0, _h.Wire.Count("GET", TrunkBuilds));
    }

    [Fact]
    public async Task A_project_that_files_no_second_try_tickets_still_reads_runs_and_posts_no_second_try()
    {
        _h.Wire.Replace("GET", Projects, HttpStatusCode.OK, Json(new[] { Project(filesSecondTries: false) }));
        Forge(Run(1));
        Marks(1, "A.B.Case\nit broke");

        await SweepAsync();

        Assert.Single(_h.Forge.FinishedRunReads);
        Assert.Single(_h.Forge.RunMarkReads);
        Assert.Empty(Posted());
    }

    [Fact]
    public async Task A_run_is_reported_once_with_its_cases_and_never_again()
    {
        Forge(Run(7, branch: "feature/x"));
        Marks(7, "A.B.Case\nit broke\nat X.Y()", "A.B.Other");

        Accept();
        await SweepAsync();

        var request = Assert.Single(Posted());
        Assert.Equal("https://example.test/repo.git", request.Remote);
        Assert.Equal("7", request.RunId);
        Assert.Equal("https://example.test/repo/actions/runs/7", request.RunUrl);
        Assert.Equal("feature/x", request.Branch);
        Assert.Equal(_clock.GetUtcNow() - TimeSpan.FromHours(1), request.RanAt);
        Assert.Equal(_h.Runtime.RunnerName, request.Runner);
        Assert.Equal([new SecondTryCase("A.B.Case", "it broke\nat X.Y()"), new SecondTryCase("A.B.Other")], request.Cases);

        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Single(Posted());
        Assert.Single(_h.Forge.RunMarkReads);
        Assert.Equal(2, _h.Forge.FinishedRunReads.Count);
    }

    [Fact]
    public async Task A_rerun_is_the_same_run_to_the_board_but_is_read_again()
    {
        Forge(Run(7, attempt: 1));
        Marks(7, "A.B.Case");
        Accept();
        await SweepAsync();

        Forge(Run(7, attempt: 2));
        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.All(Posted(), p => Assert.Equal("7", p.RunId));
        Assert.Equal(2, Posted().Count);
    }

    [Fact]
    public async Task A_run_with_no_second_tries_posts_nothing_and_is_not_read_again()
    {
        Forge(Run(7));
        Marks(7);

        await SweepAsync();
        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Empty(Posted());
        Assert.Single(_h.Forge.RunMarkReads);
    }

    [Fact]
    public async Task A_report_the_board_refuses_is_sent_again_at_the_next_look()
    {
        Forge(Run(7));
        Marks(7, "A.B.Case");
        _h.Wire.Replace("POST", Route, HttpStatusCode.BadRequest, "no");

        await SweepAsync();

        Assert.Single(Posted());
        Assert.Single(_complained);
        Assert.Contains("could not report", _complained[0], StringComparison.Ordinal);

        _h.Wire.Replace("POST", Route, HttpStatusCode.OK, Json(new[] { new SecondTryOutcomeDto("A.B.Case", SecondTryOutcomes.Recorded) }));
        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Equal(2, Posted().Count);

        Later(SecondTrySweep.Every);
        await SweepAsync();
        Assert.Equal(2, Posted().Count);
    }

    [Fact]
    public async Task A_refused_run_does_not_stop_the_next_one()
    {
        Forge(Run(8), Run(7, age: TimeSpan.FromHours(2)));
        Marks(8, "A.B.First");
        Marks(7, "A.B.Second");
        _h.Wire.Once("POST", Route, HttpStatusCode.BadRequest, "no");
        Accept();

        await SweepAsync();

        Assert.Equal(["8", "7"], Posted().Select(p => p.RunId));
    }

    [Fact]
    public async Task A_board_without_the_route_is_said_once_for_good_and_ends_the_look()
    {
        Forge(Run(8), Run(7, age: TimeSpan.FromHours(2)));
        Marks(8, "A.B.First");
        Marks(7, "A.B.Second");
        _h.Wire.Replace("POST", Route, HttpStatusCode.NotFound, "");

        await SweepAsync();
        Assert.Single(Posted());

        Later(SecondTrySweep.Every);
        await SweepAsync();
        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Single(_h.Say.Complained, l => l.Contains("second try", StringComparison.Ordinal));
        Assert.Empty(_complained);
    }

    [Fact]
    public async Task A_complaint_stands_and_is_handed_over_on_every_call_until_a_look_comes_clean()
    {
        _h.Forge.FinishedRuns = new FinishedRunsAnswer(null, "gh is not installed");

        await SweepAsync();
        Assert.Single(_complained);

        // Inside the five minutes: no forge call, and the line is still handed over.
        _complained.Clear();
        Later(TimeSpan.FromMinutes(1));
        await SweepAsync();
        Assert.Single(_complained);
        Assert.Single(_h.Forge.FinishedRunReads);

        Later(SecondTrySweep.Every);
        Forge(Run(7));
        Marks(7);
        _complained.Clear();
        await SweepAsync();
        Assert.Equal(2, _h.Forge.FinishedRunReads.Count);

        // The look came clean, so nothing stands now.
        _complained.Clear();
        Later(TimeSpan.FromMinutes(1));
        await SweepAsync();
        Assert.Empty(_complained);
    }

    [Fact]
    public async Task A_complaint_that_stands_is_not_said_twice_by_the_train()
    {
        // The train says a line only if the tick before did not: a line handed over each tick is said once.
        var said = new List<string>();
        _h.Forge.FinishedRuns = new FinishedRunsAnswer(null, "gh is not installed");

        var before = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            var now = new HashSet<string>();
            void Complain(string line)
            {
                now.Add(line);
                if (!before.Contains(line)) said.Add(line);
            }

            await _sweep.SweepAsync(Runtime, Complain, default);
            before = now;
            Later(TimeSpan.FromMinutes(1));
        }

        Assert.Single(said);
    }

    [Fact]
    public async Task A_checkout_is_looked_at_once_in_five_minutes()
    {
        Forge(Run(7));
        Marks(7);

        await SweepAsync();
        Later(TimeSpan.FromMinutes(4));
        await SweepAsync();
        Assert.Single(_h.Forge.FinishedRunReads);
        Assert.Equal(1, _h.Wire.Count("GET", TrunkBuilds));

        Later(TimeSpan.FromMinutes(1));
        await SweepAsync();
        Assert.Equal(2, _h.Forge.FinishedRunReads.Count);
    }

    [Fact]
    public async Task At_most_ten_runs_are_read_in_a_look_newest_first_and_the_rest_at_the_next()
    {
        var runs = Enumerable.Range(1, 15).Select(i => Run(i, age: TimeSpan.FromHours(i))).ToArray();
        Forge(runs);
        foreach (var run in runs) Marks(run.Id);

        await SweepAsync();

        Assert.Equal(10, _h.Forge.RunMarkReads.Count);
        Assert.Equal("1001", _h.Forge.RunMarkReads[0].Split(' ')[1]);

        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Equal(15, _h.Forge.RunMarkReads.Count);
    }

    [Fact]
    public async Task A_run_older_than_seven_days_is_not_read()
    {
        Forge(Run(1, age: TimeSpan.FromDays(8)), Run(2, age: TimeSpan.FromDays(6)));
        Marks(1, "A.B.Old");
        Marks(2, "A.B.New");

        Accept();
        await SweepAsync();

        Assert.Equal([$"{_h.Runtime.Checkouts[0].Path} 1002"], _h.Forge.RunMarkReads);
        Assert.Equal(["A.B.New"], Posted().SelectMany(p => p.Cases).Select(c => c.Name));
    }

    [Fact]
    public async Task More_than_fifty_cases_go_in_batches_of_fifty()
    {
        Forge(Run(7));
        Marks(7, [.. Enumerable.Range(1, 120).Select(i => $"A.B.Case{i}")]);

        Accept();
        await SweepAsync();

        Assert.Equal([50, 50, 20], Posted().Select(p => p.Cases.Count));
        Assert.All(Posted(), p => Assert.Equal("7", p.RunId));

        Later(SecondTrySweep.Every);
        await SweepAsync();
        Assert.Equal(3, Posted().Count);
    }

    [Fact]
    public async Task A_run_is_done_only_when_every_batch_was_accepted()
    {
        Forge(Run(7));
        Marks(7, [.. Enumerable.Range(1, 60).Select(i => $"A.B.Case{i}")]);
        _h.Wire.Once("POST", Route, HttpStatusCode.BadRequest, "no");
        Accept();

        // The first batch is refused, so the second is not sent and the run is left.
        await SweepAsync();
        Assert.Equal([50], Posted().Select(p => p.Cases.Count));
        Assert.Single(_complained);

        // The next look sends the whole run, and then it is done.
        Later(SecondTrySweep.Every);
        await SweepAsync();
        Assert.Equal([50, 50, 10], Posted().Select(p => p.Cases.Count));

        Later(SecondTrySweep.Every);
        await SweepAsync();
        Assert.Equal(3, Posted().Count);
    }

    [Fact]
    public async Task A_ticket_filed_or_added_to_is_said_with_its_key_and_the_case()
    {
        Forge(Run(7));
        Marks(7, "A.B.One", "A.B.Two", "A.B.Three");
        _h.Wire.Replace("POST", Route, HttpStatusCode.OK, Json(new[]
        {
            new SecondTryOutcomeDto("A.B.One", SecondTryOutcomes.Filed, "AER-9"),
            new SecondTryOutcomeDto("A.B.Two", SecondTryOutcomes.Added, "AER-8"),
            new SecondTryOutcomeDto("A.B.Three", SecondTryOutcomes.Recorded),
        }));

        await SweepAsync();

        var lines = _h.Say.Said.Where(l => l.Contains("second try", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains("AER-9", lines[0], StringComparison.Ordinal);
        Assert.Contains("A.B.One", lines[0], StringComparison.Ordinal);
        Assert.Contains("AER-8", lines[1], StringComparison.Ordinal);
        Assert.Contains("A.B.Two", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_read_of_a_runs_checks_leaves_it_for_the_next_look()
    {
        Forge(Run(7));
        _h.Forge.RunMarksFor[1007] = new RunMarksAnswer(null, "HTTP 502");

        Accept();
        await SweepAsync();

        Assert.Single(_complained);
        Assert.Empty(Posted());

        Marks(7, "A.B.Case");
        Later(SecondTrySweep.Every);
        await SweepAsync();

        Assert.Single(Posted());
    }

    // ---- What a message makes of itself ----

    [Fact]
    public void The_first_line_is_the_name_and_the_rest_is_the_error()
    {
        var cases = SecondTrySweep.Cases(["  A.B.Case  \nit broke\nat X.Y()", "A.B.Crlf\r\nfirst\r\nsecond"]);

        Assert.Equal(
            [new SecondTryCase("A.B.Case", "it broke\nat X.Y()"), new SecondTryCase("A.B.Crlf", "first\r\nsecond")],
            cases);
    }

    [Theory]
    [InlineData("A.B.Case")]
    [InlineData("A.B.Case\n")]
    [InlineData("A.B.Case\n   \n")]
    public void A_blank_error_is_none(string message)
    {
        Assert.Equal([new SecondTryCase("A.B.Case")], SecondTrySweep.Cases([message]));
    }

    [Theory]
    [InlineData('\u0085')]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    [InlineData('\r')]
    public void Every_character_the_board_refuses_in_a_name_ends_the_name(char ends)
    {
        var cases = SecondTrySweep.Cases([$"A.B.Case{ends}why"]);

        Assert.Equal([new SecondTryCase("A.B.Case", "why")], cases);
    }

    [Fact]
    public void A_long_error_is_cut_to_what_the_board_keeps()
    {
        var cases = SecondTrySweep.Cases(["A.B.Case\n" + new string('x', SecondTryCase.MaxError + 500)]);

        Assert.Equal(SecondTryCase.MaxError, cases[0].Error!.Length);
    }

    [Fact]
    public void A_name_that_is_empty_or_too_long_is_dropped_and_the_rest_are_kept()
    {
        var cases = SecondTrySweep.Cases([
            "\nno name", "   ", "\0\0\nonly nuls", new string('n', SecondTryCase.MaxName + 1) + "\nwhy",
            new string('n', SecondTryCase.MaxName) + "\nwhy", "A.B.Kept"]);

        Assert.Equal([new string('n', SecondTryCase.MaxName), "A.B.Kept"], cases.Select(c => c.Name));
    }

    [Fact]
    public void A_name_counts_once_in_a_run()
    {
        var cases = SecondTrySweep.Cases(["A.B.Case\nfirst", "A.B.Other", "A.B.Case\nsecond"]);

        Assert.Equal([new SecondTryCase("A.B.Case", "first"), new SecondTryCase("A.B.Other")], cases);
    }

    // ---- Nightly run failures ----

    private const string Issues = "/api/issues";

    private readonly List<IssueCardDto> _bugs = [];
    private int _nextBug = 1;

    /// <summary>
    /// Wires the board's bug search and filing routes: the search, like the real route, answers every look
    /// with the whole list and leaves the exact-title match to the caller - filing adds to it.
    /// </summary>
    private void SetupNightly()
    {
        RefreshBugs();
        _h.Wire.Serve("POST", Issues, call =>
        {
            var request = call.Read<IssueCreateRequest>();
            var key = $"AER-{_nextBug++}";
            AddBug(key, request.Title, specification: request.Specification ?? "");
            return Json(Fixtures.Issue(key, type: request.Type, title: request.Title, statusId: 1, specification: request.Specification ?? ""));
        });
    }

    private void RefreshBugs() => _h.Wire.Replace("GET", Issues, HttpStatusCode.OK, Json(_bugs));

    /// <summary>A bug already on the board: findable by its title, and readable for its link.</summary>
    private void AddBug(
        string key, string title, DateTimeOffset? closedAt = null, string specification = "",
        IReadOnlyList<CommentDto>? comments = null)
    {
        _bugs.Add(Fixtures.Card(key, "bug", title, statusId: 1) with { ClosedAt = closedAt });
        _h.Wire.Replace("GET", $"/api/issues/{key}", HttpStatusCode.OK, Json(Fixtures.Issue(key, type: "bug", title: title, specification: specification)));
        _h.Wire.Replace("GET", $"/api/issues/{key}/comments", HttpStatusCode.OK, Json(comments ?? []));
        _h.Wire.Replace("POST", $"/api/issues/{key}/comments", HttpStatusCode.OK, Json(Fixtures.Comment()));
        RefreshBugs();
    }

    private void NightlyMarks(long id, params string[] messages)
    {
        var existing = _h.Forge.RunMarksFor.GetValueOrDefault(id + 1000, new RunMarksAnswer([], null));
        _h.Forge.RunMarksFor[id + 1000] = existing with { Nightly = messages };
    }

    private IReadOnlyList<IssueCreateRequest> Filed() => [.. _h.Wire.To("POST", Issues).Select(c => c.Read<IssueCreateRequest>())];

    private IReadOnlyList<CommentCreateRequest> CommentsOn(string key) =>
        [.. _h.Wire.To("POST", $"/api/issues/{key}/comments").Select(c => c.Read<CommentCreateRequest>())];

    [Fact]
    public async Task A_failed_nightly_run_files_a_bug_with_the_right_request()
    {
        SetupNightly();
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nit broke\nline two");

        await SweepAsync();

        var request = Assert.Single(Filed());
        Assert.Equal(1, request.ProjectId);
        Assert.Equal("bug", request.Type);
        Assert.Equal("Nightly run failing: Runner image", request.Title);
        Assert.Null(request.Priority);
        Assert.Null(request.LocalModel);
        Assert.Null(request.TitleLevel);
        Assert.Null(request.Design);
        Assert.Null(request.HumanWork);
        Assert.Null(request.StatusId);
        Assert.Null(request.PreApproval);
        Assert.Equal("Run: https://example.test/repo/actions/runs/7\n\nit broke\nline two", request.Specification);
        Assert.Contains(_h.Say.Said, l => l == "hatch: AER-1 filed - nightly run Runner image failed");
    }

    [Fact]
    public async Task A_second_failed_run_comments_on_the_open_bug_it_already_filed()
    {
        SetupNightly();
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nfirst failure");
        await SweepAsync();
        Assert.Single(Filed());

        Later(SecondTrySweep.Every);
        Forge(Run(8, age: TimeSpan.FromMinutes(30)));
        Marks(8);
        NightlyMarks(8, "Runner image\nsecond failure");
        await SweepAsync();

        Assert.Single(Filed());
        var comment = Assert.Single(CommentsOn("AER-1"));
        Assert.Equal("Run: https://example.test/repo/actions/runs/8\n\nsecond failure", comment.Body);
        Assert.Contains(_h.Say.Said, l => l == "hatch: AER-1 has another failed run - Runner image");
    }

    [Fact]
    public async Task A_run_already_linked_on_the_bugs_Specification_does_nothing()
    {
        SetupNightly();
        AddBug(
            "AER-9", "Nightly run failing: Runner image",
            specification: "Run: https://example.test/repo/actions/runs/7\n\nfirst failure");
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nfirst failure");

        await SweepAsync();

        Assert.Empty(Filed());
        Assert.Empty(CommentsOn("AER-9"));
    }

    [Fact]
    public async Task A_run_already_linked_in_a_comment_does_nothing()
    {
        SetupNightly();
        AddBug(
            "AER-9", "Nightly run failing: Runner image",
            comments: [Fixtures.Comment("Run: https://example.test/repo/actions/runs/7\n\nfirst failure")]);
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nfirst failure");

        await SweepAsync();

        Assert.Empty(Filed());
        Assert.Empty(CommentsOn("AER-9"));
    }

    [Fact]
    public async Task A_run_whose_url_is_a_prefix_of_another_runs_url_is_not_held_by_it()
    {
        SetupNightly();
        AddBug(
            "AER-9", "Nightly run failing: Runner image",
            specification: "Run: https://example.test/repo/actions/runs/123\n\nolder");
        Forge(Run(12));
        Marks(12);
        NightlyMarks(12, "Runner image\nnew failure");

        await SweepAsync();

        Assert.Empty(Filed());
        var comment = Assert.Single(CommentsOn("AER-9"));
        Assert.Equal("Run: https://example.test/repo/actions/runs/12\n\nnew failure", comment.Body);
    }

    [Fact]
    public async Task A_run_from_before_the_bugs_close_files_nothing()
    {
        SetupNightly();
        AddBug("AER-9", "Nightly run failing: Runner image", closedAt: _clock.GetUtcNow());
        Forge(Run(7, age: TimeSpan.FromHours(2)));
        Marks(7);
        NightlyMarks(7, "Runner image\nold failure");

        await SweepAsync();

        Assert.Empty(Filed());
        Assert.Empty(CommentsOn("AER-9"));
    }

    [Fact]
    public async Task A_run_after_the_bugs_close_files_a_new_bug()
    {
        SetupNightly();
        AddBug("AER-9", "Nightly run failing: Runner image", closedAt: _clock.GetUtcNow() - TimeSpan.FromHours(3));
        Forge(Run(7, age: TimeSpan.FromHours(1)));
        Marks(7);
        NightlyMarks(7, "Runner image\nnew failure");

        await SweepAsync();

        var request = Assert.Single(Filed());
        Assert.Equal("Nightly run failing: Runner image", request.Title);
    }

    [Fact]
    public async Task A_restarted_sweep_repeats_nothing_for_an_open_or_a_closed_bug_the_board_already_holds()
    {
        SetupNightly();
        AddBug(
            "AER-9", "Nightly run failing: Runner image",
            specification: "Run: https://example.test/repo/actions/runs/7\n\nfirst failure");
        AddBug("AER-10", "Nightly run failing: Disk full", closedAt: _clock.GetUtcNow());
        Forge(Run(7, age: TimeSpan.FromHours(1)));
        Marks(7);
        NightlyMarks(7, "Runner image\nfirst failure", "Disk full\nold");

        var fresh = new SecondTrySweep();
        await fresh.SweepAsync(Runtime, _complained.Add, default);

        Assert.Empty(Filed());
        Assert.Empty(CommentsOn("AER-9"));
        Assert.Empty(CommentsOn("AER-10"));
    }

    [Fact]
    public async Task A_project_with_second_tries_off_still_files_a_nightly_bug_and_posts_no_second_try()
    {
        SetupNightly();
        _h.Wire.Replace("GET", Projects, HttpStatusCode.OK, Json(new[] { Project(filesSecondTries: false) }));
        Forge(Run(7));
        Marks(7, "A.B.Case");
        NightlyMarks(7, "Runner image\nfailure");

        await SweepAsync();

        Assert.Empty(Posted());
        var request = Assert.Single(Filed());
        Assert.Equal("Nightly run failing: Runner image", request.Title);
    }

    [Fact]
    public async Task A_404_on_second_tries_still_files_a_nightly_bug()
    {
        SetupNightly();
        Forge(Run(7));
        Marks(7, "A.B.Case");
        NightlyMarks(7, "Runner image\nfailure");
        _h.Wire.Replace("POST", Route, HttpStatusCode.NotFound, "");

        await SweepAsync();

        var request = Assert.Single(Filed());
        Assert.Equal("Nightly run failing: Runner image", request.Title);
        Assert.Single(_h.Say.Complained, l => l.Contains("second try", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_board_error_while_filing_a_nightly_bug_is_one_line_and_the_next_look_files()
    {
        SetupNightly();
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nfailure");
        _h.Wire.Replace("GET", Issues, HttpStatusCode.BadRequest, "no");

        await SweepAsync();

        Assert.Empty(Filed());
        Assert.Single(_complained);
        Assert.Contains("could not report a failed nightly run", _complained[0], StringComparison.Ordinal);

        RefreshBugs();
        Later(SecondTrySweep.Every);
        await SweepAsync();

        var request = Assert.Single(Filed());
        Assert.Equal("Nightly run failing: Runner image", request.Title);
    }

    [Fact]
    public async Task Two_names_in_one_run_file_two_bugs()
    {
        SetupNightly();
        Forge(Run(7));
        Marks(7);
        NightlyMarks(7, "Runner image\nfirst", "Disk full\nsecond");

        await SweepAsync();

        Assert.Equal(["Nightly run failing: Runner image", "Nightly run failing: Disk full"], Filed().Select(f => f.Title));
    }
}
