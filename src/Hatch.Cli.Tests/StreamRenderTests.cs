using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary>
/// The CLI's events, read back: the two facts a caller needs out of a run, and
/// the block a session is asked to end with.
/// </summary>
public sealed class StreamRenderTests
{
    private static (RunFacts Facts, List<string> Lines) Play(params string[] events)
    {
        var facts = new RunFacts();
        var render = new StreamRender("/tmp/checkout", facts);
        var lines = events.SelectMany(render.Read).ToList();
        return (facts, lines);
    }

    [Fact]
    public void A_run_has_started_once_init_arrives_and_not_before()
    {
        Assert.False(Play("not json at all").Facts.Started);
        Assert.False(Play(Fixtures.ToolUse("Bash", "ls")).Facts.Started);
        Assert.True(Play(Fixtures.Init()).Facts.Started);
    }

    [Fact]
    public void A_quiet_runs_lone_result_event_counts_as_started()
    {
        Assert.True(Play(Fixtures.Result()).Facts.Started);
    }

    [Fact]
    public void The_session_id_arrives_first_and_is_how_a_run_is_rejoined()
    {
        var (facts, lines) = Play(Fixtures.Init("abc-123"));

        Assert.Equal("abc-123", facts.SessionId);
        Assert.Contains(lines, l => l == "hatch: session abc-123");
        Assert.Contains(lines, l => l.Contains("claude --resume abc-123", StringComparison.Ordinal));
    }

    [Fact]
    public void A_tool_call_is_one_line_naming_the_field_worth_a_line()
    {
        var (_, lines) = Play(Fixtures.ToolUse("Bash", "make test-api"));
        Assert.Contains(lines, l => l == "  ⏺ Bash  make test-api");
    }

    [Fact]
    public void A_path_in_this_tree_is_said_the_way_the_repository_says_it()
    {
        var (_, lines) = Play(
            """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Read","input":{"file_path":"/tmp/checkout/src/Hatch.Cli/Claim.cs"}}]}}""");

        Assert.Contains(lines, l => l == "  ⏺ Read  src/Hatch.Cli/Claim.cs");
    }

    [Fact]
    public void Only_failed_tool_results_are_drawn()
    {
        var (_, quiet) = Play(
            """{"type":"user","message":{"content":[{"type":"tool_result","is_error":false,"content":"fine"}]}}""");
        Assert.Empty(quiet);

        var (_, loud) = Play(
            """{"type":"user","message":{"content":[{"type":"tool_result","is_error":true,"content":[{"text":"it went wrong"}]}]}}""");
        Assert.Contains(loud, l => l == "  ✗ it went wrong");
    }

    [Fact]
    public void Thinking_is_a_pulse_rather_than_a_transcript()
    {
        var (_, lines) = Play(
            """{"type":"system","subtype":"thinking_tokens","estimated_tokens":500}""",
            """{"type":"system","subtype":"thinking_tokens","estimated_tokens":1200}""",
            """{"type":"system","subtype":"thinking_tokens","estimated_tokens":3100}""",
            """{"type":"system","subtype":"thinking_tokens","estimated_tokens":3200}""",
            """{"type":"system","subtype":"thinking_tokens","estimated_tokens":6400}""");

        Assert.Equal(["  ✻ thinking… 3k tokens", "  ✻ thinking… 6k tokens"], lines);
    }

    [Fact]
    public void The_result_carries_the_bill_in_Hatch_names_rather_than_the_CLI_ones()
    {
        var (facts, lines) = Play(Fixtures.Result(cost: 2.25m, turns: 31, said: "```work-log\nA title\n\nA summary.\n```"));

        Assert.NotNull(facts.Result);
        Assert.Equal(2.25m, facts.CostUsd);
        Assert.Equal(31, facts.Result.Turns);
        Assert.Equal(65_000, facts.Result.DurationMs);

        var model = Assert.Single(facts.Result.Models!);
        Assert.Equal("claude-opus-5", model.Model);
        Assert.Equal(300, model.CacheCreationTokens);
        Assert.Equal(400, model.CacheReadTokens);
        Assert.Equal(2.25m, model.CostUsd);

        Assert.Contains(lines, l => l.Contains("done in 1m05s, 31 turns, $2.25", StringComparison.Ordinal));
    }

    [Fact]
    public void A_session_woken_by_a_wait_sums_duration_and_turns_over_every_result()
    {
        var (facts, _) = Play(
            Fixtures.Result(turns: 10, durationMs: 60_000),
            Fixtures.Result(turns: 3, durationMs: 5_000));

        Assert.Equal(13, facts.Result!.Turns);
        Assert.Equal(65_000, facts.Result.DurationMs);
    }

    [Fact]
    public void A_run_that_ended_badly_says_so_rather_than_saying_done()
    {
        var (_, lines) = Play(Fixtures.Result(error: true));
        Assert.Contains(lines, l => l.Contains("ended with an error", StringComparison.Ordinal));
    }

    // ---- The block a session is asked to end with ----

    [Fact]
    public void The_first_non_empty_line_is_the_title_and_the_rest_is_the_summary()
    {
        var (title, summary) = StreamRender.WorkLog("""
            Some prose first.

            ```work-log

            The runner claims, heartbeats and lets go

            It does the thing, and then the other thing.
            ```
            """);

        Assert.Equal("The runner claims, heartbeats and lets go", title);
        Assert.Equal("It does the thing, and then the other thing.", summary);
    }

    [Fact]
    public void The_last_block_wins_so_quoting_the_format_costs_nothing()
    {
        var (title, _) = StreamRender.WorkLog("""
            I was asked to end with:

            ```work-log
            A title naming what this session did

            The summary, under 100 words.
            ```

            ...and here is mine:

            ```work-log
            What I actually did
            ```
            """);

        Assert.Equal("What I actually did", title);
    }

    private const string MiddleFence = "```work-log\nMiddle title\n\nMiddle body.\n```";

    [Fact]
    public void A_fence_in_a_middle_message_describes_the_row_when_the_final_message_has_none()
    {
        var (facts, _) = Play(
            Fixtures.Init(),
            Fixtures.AssistantText(MiddleFence),
            Fixtures.ToolUse("Bash", "hatch pr HA-1 https://example.test/pull/1"),
            Fixtures.AssistantText("Done."),
            Fixtures.Result(said: "Done."));

        Assert.Equal("Middle title", facts.Result!.Title);
        Assert.Equal("Middle body.", facts.Result.Summary);
    }

    [Fact]
    public void A_fence_in_the_result_text_beats_one_in_a_middle_message()
    {
        var (facts, _) = Play(
            Fixtures.AssistantText(MiddleFence),
            Fixtures.ToolUse("Bash", "make test-api"),
            Fixtures.Result(said: "```work-log\nFinal title\n```"));

        Assert.Equal("Final title", facts.Result!.Title);
    }

    [Fact]
    public void An_empty_final_fence_does_not_erase_a_middle_one()
    {
        var (facts, _) = Play(
            Fixtures.AssistantText(MiddleFence),
            Fixtures.Result(said: "```work-log\n\n```"));

        Assert.Equal("Middle title", facts.Result!.Title);
    }

    [Fact]
    public void A_fence_only_a_sub_agent_wrote_is_not_the_sessions()
    {
        var (facts, _) = Play(
            Fixtures.AssistantText(MiddleFence, parentToolUseId: "toolu_1"),
            Fixtures.Result(said: "Done."));

        Assert.Null(facts.Result!.Title);
    }

    [Fact]
    public void A_session_that_writes_a_title_label_does_not_keep_it()
    {
        var (title, summary) = StreamRender.WorkLog("```work-log\nTitle: Did the thing\n```");

        Assert.Equal("Did the thing", title);

        // A block with a title and nothing under it is a row with no summary,
        // which is a mark the page draws rather than an entry lost.
        Assert.Null(summary);
    }

    [Fact]
    public void No_block_and_an_empty_one_both_leave_the_row_undescribed()
    {
        Assert.Equal((null, null), StreamRender.WorkLog("It went fine, thanks."));
        Assert.Equal((null, null), StreamRender.WorkLog("```work-log\n\n\n```"));
    }

    [Fact]
    public void No_release_note_block_and_an_empty_one_are_both_null()
    {
        Assert.Null(StreamRender.ReleaseNote("It went fine, thanks."));
        Assert.Null(StreamRender.ReleaseNote("```release-note\n\n\n```"));
    }

    [Fact]
    public void The_last_release_note_block_wins()
    {
        var note = StreamRender.ReleaseNote("""
            I was asked to end with:

            ```release-note
            A note for the people who read the release notes.
            ```

            ...and here is mine:

            ```release-note
            Shipped it.
            ```
            """);

        Assert.Equal("Shipped it.", note);
    }

    [Fact]
    public void A_message_with_both_blocks_yields_each_from_its_own_fence()
    {
        var said = "```release-note\nShipped it.\n```\n```work-log\nDid a thing\n\nIn detail.\n```";

        Assert.Equal("Shipped it.", StreamRender.ReleaseNote(said));
        Assert.Equal(("Did a thing", "In detail."), StreamRender.WorkLog(said));
    }

    [Fact]
    public void A_release_note_keeps_its_title_line_and_body_trimmed()
    {
        var note = StreamRender.ReleaseNote("```release-note\n\n  A headline\n\nThe body.\n\n```");

        Assert.Equal("A headline\n\nThe body.", note);
    }

    [Fact]
    public void A_release_note_is_clipped_to_what_the_route_takes()
    {
        var note = StreamRender.ReleaseNote($"```release-note\n{new string('x', ReleaseNoteRequest.MaxLength + 500)}\n```");

        Assert.Equal(ReleaseNoteRequest.MaxLength, note!.Length);
    }

    [Fact]
    public void The_result_event_carries_the_release_note_into_the_facts()
    {
        var (facts, _) = Play(Fixtures.Result(said: "```release-note\nShipped it.\n```\n```work-log\nA title\n```"));

        Assert.Equal("Shipped it.", facts.ReleaseNote);
        Assert.Equal("A title", facts.Result!.Title);
    }

    [Fact]
    public void A_fence_line_may_name_the_issue_the_note_is_for()
    {
        var said = "```release-note AER-12\nShipped it.\n```";

        Assert.Equal("Shipped it.", StreamRender.ReleaseNote(said));
        Assert.Equal("AER-12", StreamRender.ReleaseNoteTarget(said));
    }

    [Fact]
    public void A_plain_block_names_no_issue()
    {
        Assert.Null(StreamRender.ReleaseNoteTarget("```release-note\nShipped it.\n```"));
        Assert.Null(StreamRender.ReleaseNoteTarget("```release-note some words\nShipped it.\n```"));
        Assert.Null(StreamRender.ReleaseNoteTarget("nothing here"));
    }

    [Fact]
    public void The_last_release_note_block_decides_both_the_note_and_the_issue()
    {
        var said = "```release-note AER-12\nFirst.\n```\n```release-note\nSecond.\n```";
        Assert.Equal("Second.", StreamRender.ReleaseNote(said));
        Assert.Null(StreamRender.ReleaseNoteTarget(said));

        var reversed = "```release-note\nFirst.\n```\n```release-note AER-12\nSecond.\n```";
        Assert.Equal("Second.", StreamRender.ReleaseNote(reversed));
        Assert.Equal("AER-12", StreamRender.ReleaseNoteTarget(reversed));
    }

    [Fact]
    public void The_result_event_carries_the_named_issue_into_the_facts()
    {
        var (facts, _) = Play(Fixtures.Result(said: "```release-note AER-12\nShipped it.\n```\n```work-log\nA title\n```"));

        Assert.Equal("Shipped it.", facts.ReleaseNote);
        Assert.Equal("AER-12", facts.ReleaseNoteFor);
    }

    [Fact]
    public void Anything_that_is_not_an_event_is_stepped_over()
    {
        // The CLI is entitled to say something on stdout that is not an event -
        // a warning, an update notice - and a log that ended on one would be a
        // log lost for a line nobody needed.
        var (facts, lines) = Play("npm notice: a new version is available", "{not json", Fixtures.Init());

        Assert.Equal("s-1", facts.SessionId);
        Assert.Contains(lines, l => l.StartsWith("hatch: session", StringComparison.Ordinal));
    }

    // ---- Live tokens, for the readout ----

    [Fact]
    public void TokensSoFar_SumsTheFourCountsOverEveryMessageSeen()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 30, cacheRead: 40)).ToList();
        render.Read(Fixtures.AssistantUsage("msg-2", input: 1, output: 2, cacheCreate: 3, cacheRead: 4)).ToList();

        Assert.Equal(110, render.TokensSoFar);
    }

    [Fact]
    public void ModelsSoFar_BreaksTheFourCountsDownByModel_FallingBackToTheSpawnModel()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts(), spawnModel: "sonnet");

        render.Read(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 30, cacheRead: 40, model: "opus")).ToList();
        render.Read(Fixtures.AssistantUsage("msg-2", input: 1, output: 2, cacheCreate: 3, cacheRead: 4, model: "haiku")).ToList();
        render.Read(Fixtures.AssistantUsage("msg-3", input: 5, output: 6, cacheCreate: 7, cacheRead: 8)).ToList();
        render.Read(Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 30, cacheRead: 40, model: "opus")).ToList();
        render.Read(Fixtures.AssistantUsage("msg-4", input: 0, output: 0, cacheCreate: 0, cacheRead: 0, model: "opus")).ToList();

        Assert.Equal(
            new[]
            {
                new WorkLogModelUseDto("opus", 10, 20, 30, 40, null),
                new WorkLogModelUseDto("haiku", 1, 2, 3, 4, null),
                new WorkLogModelUseDto("sonnet", 5, 6, 7, 8, null),
            },
            render.ModelsSoFar);
    }

    [Fact]
    public void TokensSoFar_CountsOneMessageOnceHoweverManyTimesItsUsageIsRepeated()
    {
        // A message with a thinking block and two tool calls carries the same
        // usage on every content block - three copies of one message, and one
        // message's worth of tokens.
        var render = new StreamRender("/tmp/checkout", new RunFacts());
        var repeated = Fixtures.AssistantUsage("msg-1", input: 10, output: 20, cacheCreate: 0, cacheRead: 0);

        render.Read(repeated).ToList();
        render.Read(repeated).ToList();
        render.Read(repeated).ToList();

        Assert.Equal(30, render.TokensSoFar);
    }

    [Fact]
    public void Requests_CountsOneMessageOnceHoweverManyTimesItsUsageIsRepeated()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());
        var repeated = Fixtures.AssistantUsage("msg-1", input: 10, output: 20);

        render.Read(repeated).ToList();
        render.Read(repeated).ToList();
        render.Read(Fixtures.AssistantUsage("msg-2", input: 5, output: 5)).ToList();

        Assert.Equal(2, render.Requests);
    }

    [Fact]
    public void PeakContextTokens_IsTheLargestInputPlusCacheAcrossMessages_AndIgnoresOutput()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.AssistantUsage("msg-1", input: 10, output: 1_000, cacheCreate: 5, cacheRead: 5)).ToList();
        render.Read(Fixtures.AssistantUsage("msg-2", input: 100, output: 1, cacheCreate: 50, cacheRead: 50)).ToList();
        render.Read(Fixtures.AssistantUsage("msg-3", input: 1, output: 0, cacheCreate: 1, cacheRead: 1)).ToList();

        Assert.Equal(200, render.PeakContextTokens);
    }

    // ---- What the session read ----

    private static List<(string Path, int Count)> ReadsOf(params string[] events)
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());
        events.SelectMany(render.Read).ToList();
        return render.Reads.Select(r => (r.Path, r.Count)).ToList();
    }

    [Fact]
    public void Reads_CountsAReadFileAsItsRepoRelativePath()
    {
        var reads = ReadsOf(Fixtures.ToolUse("Read", new { file_path = "/tmp/checkout/src/Hatch.Cli/Claim.cs" }));

        Assert.Equal([("src/Hatch.Cli/Claim.cs", 1)], reads);
    }

    [Fact]
    public void Reads_CountsTheSameFileReadTwiceAsTwo()
    {
        var read = Fixtures.ToolUse("Read", new { file_path = "/tmp/checkout/a.cs" });

        Assert.Equal([("a.cs", 2)], ReadsOf(read, read));
    }

    [Fact]
    public void Reads_CountsAGrepOrGlobByItsPath_AndTheWholeTreeWhenItNamesNone()
    {
        var reads = ReadsOf(
            Fixtures.ToolUse("Grep", new { pattern = "TODO", path = "/tmp/checkout/src" }),
            Fixtures.ToolUse("Grep", new { pattern = "TODO" }),
            Fixtures.ToolUse("Glob", new { pattern = "**/*.cs" }));

        Assert.Equal([(".", 2), ("src", 1)], reads);
    }

    [Fact]
    public void Reads_CountsAFetchedUrlWithoutItsQueryOrFragment()
    {
        var reads = ReadsOf(Fixtures.ToolUse("WebFetch", new { url = "https://example.test/docs/page?token=x#frag", prompt = "summarise" }));

        Assert.Equal([("https://example.test/docs/page", 1)], reads);
        Assert.DoesNotContain(reads, r => r.Path.Contains("token", StringComparison.Ordinal));
    }

    [Fact]
    public void Reads_CountsAHatchApiCallByItsEndpointAlone()
    {
        var reads = ReadsOf(Fixtures.ToolUse("Bash", "hatch api GET /api/issues/HA-1186/events?a=b"));

        Assert.Equal([("/api/issues/HA-1186/events", 1)], reads);
    }

    [Fact]
    public void Reads_FoldsEveryTicketKeyOfAVerbIntoOneBucket()
    {
        var reads = ReadsOf(
            Fixtures.ToolUse("Bash", "./scripts/hatch.sh show HA-1186"),
            Fixtures.ToolUse("Bash", "hatch show HA-9"));

        Assert.Equal([("hatch show", 2)], reads);
    }

    [Fact]
    public void Reads_LeavesAGenericShellReadAndEveryOtherToolUncounted()
    {
        var reads = ReadsOf(
            Fixtures.ToolUse("Bash", "cat secrets.txt"),
            Fixtures.ToolUse("Edit", new { file_path = "/tmp/checkout/a.cs", old_string = "x", new_string = "y" }),
            Fixtures.ToolUse("Write", new { file_path = "/tmp/checkout/b.cs", content = "x" }),
            Fixtures.ToolUse("WebSearch", new { query = "a secret thing" }),
            Fixtures.ToolUse("Agent", new { description = "look around", prompt = "read everything" }));

        Assert.Empty(reads);
    }

    [Fact]
    public void Reads_CountsASubAgentsReadsToo()
    {
        var reads = ReadsOf(Fixtures.ToolUse("Read", new { file_path = "/tmp/checkout/a.cs" }, parentToolUseId: "toolu_1"));

        Assert.Equal([("a.cs", 1)], reads);
    }

    // ---- The account's usage windows, for the readout and the closing banner ----

    [Fact]
    public void ARateLimitEvent_DrawsNoLineButUpdatesUsage()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        var lines = render.Read(Fixtures.RateLimitEvent(("five_hour", 0.63, 1790657400), ("seven_day", 0.39, 1791032400))).ToList();

        Assert.Empty(lines);
        Assert.Equal(2, render.Usage.Count);
        Assert.Contains(render.Usage, w => w.Window == "session" && w.Label == "Session" && w.Utilization == 0.63);
        Assert.Contains(render.Usage, w => w.Window == "weekly" && w.Label == "Weekly" && w.Utilization == 0.39);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1790657400), render.Usage.First(w => w.Label == "Session").ResetsAt);
    }

    [Fact]
    public void ARateLimitEvent_StampsUsageReadAt()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.RateLimitEvent(("five_hour", 0.63, null))).ToList();

        Assert.NotNull(render.UsageReadAt);
    }

    [Fact]
    public void AWindowTheSourceHasNoNameFor_IsLabelledWeeklyModel_AndKeyedWeeklyModel()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.RateLimitEvent(("seven_day_opus", 0.2, null))).ToList();

        var window = Assert.Single(render.Usage);
        Assert.Equal("Weekly (model)", window.Label);
        Assert.Equal("weeklyModel", window.Window);
    }

    [Fact]
    public void ALaterReading_ReplacesTheEarlierOneRatherThanAddingToIt()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.RateLimitEvent(("five_hour", 0.1, null))).ToList();
        render.Read(Fixtures.RateLimitEvent(("five_hour", 0.9, null))).ToList();

        Assert.Equal(0.9, Assert.Single(render.Usage).Utilization);
    }

    /// <summary>The call a session is inside of: the newest still open, back to the older one when it returns, none when all have.</summary>
    [Fact]
    public void Open_is_the_newest_call_that_has_not_returned()
    {
        var facts = new RunFacts();
        var render = new StreamRender("/tmp/checkout", facts);
        Assert.Null(render.Open);

        render.Read(Fixtures.ToolUse("Bash", "make one", "t1")).ToList();
        Assert.Equal(new OpenCall("t1", "Bash  make one"), render.Open);

        // Parallel: the newer call is the one named, until it returns.
        render.Read(Fixtures.ToolUse("Bash", "make two", "t2")).ToList();
        Assert.Equal("t2", render.Open!.Id);

        render.Read(Fixtures.ToolResult("t2")).ToList();
        Assert.Equal("t1", render.Open!.Id);

        render.Read(Fixtures.ToolResult("t1")).ToList();
        Assert.Null(render.Open);
    }

    /// <summary>Not enumerating an event's lines must not leave a call open or closed wrongly.</summary>
    [Fact]
    public void Open_is_current_the_moment_Read_returns_whether_or_not_its_lines_are_enumerated()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        _ = render.Read(Fixtures.ToolUse("Bash", "make", "t1"));
        Assert.NotNull(render.Open);

        _ = render.Read(Fixtures.ToolResult("t1"));
        Assert.Null(render.Open);
    }

    [Fact]
    public void A_call_that_failed_is_closed_too()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.ToolUse("Bash", "make", "t1")).ToList();
        render.Read(Fixtures.ToolResult("t1", "boom", isError: true)).ToList();

        Assert.Null(render.Open);
    }

    [Fact]
    public void The_end_of_the_session_clears_every_open_call()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.ToolUse("Bash", "make", "t1")).ToList();
        render.Read(Fixtures.Result()).ToList();

        Assert.Null(render.Open);
    }

    [Fact]
    public void Open_names_the_call_and_never_its_output()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());

        render.Read(Fixtures.ToolUse("Bash", "make", "t1")).ToList();
        render.Read(Fixtures.AssistantText("SECRET-PROSE")).ToList();

        Assert.DoesNotContain("SECRET", render.Open!.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_recorded_background_wait_sums_duration_and_turns_but_the_last_result_wins_the_rest()
    {
        var facts = new RunFacts();
        var render = new StreamRender("/tmp/checkout", facts);
        var results = new List<JsonElement>();

        foreach (var line in StreamFile("claude-background-wait.jsonl"))
        {
            render.Read(line).ToList();

            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.GetProperty("type").GetString() != "result") continue;

            results.Add(doc.RootElement.Clone());
            Assert.Null(render.Open);
        }

        // The first turn ends and the session is woken twice: once for the
        // background command finishing, once for the monitor on it ending.
        Assert.Equal(3, results.Count);
        Assert.Null(render.Open);

        var last = results[^1];
        Assert.Equal(last.GetProperty("result").GetString(), facts.ResultText);

        var totalDuration = results.Sum(r => r.GetProperty("duration_ms").GetInt64());
        var totalTurns = results.Sum(r => r.GetProperty("num_turns").GetInt64());
        Assert.Equal(totalDuration, facts.Result!.DurationMs);
        Assert.Equal(totalTurns, facts.Result.Turns);
    }

    [Fact]
    public void A_fresh_reader_has_not_ended_a_turn()
    {
        Assert.False(new StreamRender("/tmp/checkout", new RunFacts()).TurnEnded);
    }

    /// <summary>
    /// Lines 1-14 are the first turn, 15 its result, 16-18 the background
    /// task finishing, 19 the second turn opening, 24 its result, 25 the third
    /// turn opening and 27 its result.
    /// </summary>
    private static readonly (int Lines, bool TurnEnded)[] BackgroundWaitTurns =
        [(14, false), (4, true), (5, false), (1, true), (2, false), (1, true)];

    [Fact]
    public void A_recorded_background_wait_ends_a_turn_at_each_result_and_reopens_at_the_next_init()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());
        var seen = new List<bool>();

        foreach (var line in StreamFile("claude-background-wait.jsonl"))
        {
            render.Read(line).ToList();
            seen.Add(render.TurnEnded);
        }

        Assert.Equal(ExpandTurns(), seen);
    }

    [Fact]
    public void TurnEnded_is_current_the_moment_Read_returns_whether_or_not_its_lines_are_enumerated()
    {
        var render = new StreamRender("/tmp/checkout", new RunFacts());
        var seen = new List<bool>();

        foreach (var line in StreamFile("claude-background-wait.jsonl"))
        {
            _ = render.Read(line);
            seen.Add(render.TurnEnded);
        }

        Assert.Equal(ExpandTurns(), seen);
    }

    private static List<bool> ExpandTurns() =>
        BackgroundWaitTurns.SelectMany(t => Enumerable.Repeat(t.TurnEnded, t.Lines)).ToList();

    private static string[] StreamFile(string name)
    {
        const string relative = "src/Hatch.Cli.Tests/Streams";

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar), name);
            if (File.Exists(candidate)) return File.ReadAllLines(candidate).Where(l => l.Length > 0).ToArray();
        }

        throw new FileNotFoundException($"Could not find {relative}/{name} above {AppContext.BaseDirectory}.");
    }
}
