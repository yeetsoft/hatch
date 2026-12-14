namespace Hatch.Cli.Tests;

/// <summary>
/// <c>known-failure</c> - a project's known failures, listed, recorded and retired.
/// </summary>
public sealed class KnownFailureCommandTests
{
    private const string Route = "/api/projects/3/known-failures";

    private static ProjectDto AProject(int id, string key) =>
        new(id, key, key, 0, DateTimeOffset.UtcNow, null, null, [], null, [], false, false);

    private static KnownFailureDto AFailure(
        int id, string name = "flaky clock test", string? where = "windows", DateTimeOffset? retiredAt = null) =>
        new(id, name, "times out on a slow disk", where, "failed on the trunk at abc123",
            "Zimm-runner", new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.FromHours(-5)),
            retiredAt is null ? null : "Nathan", retiredAt, retiredAt is null ? null : "fixed in #12");

    private static CliHarness OneProject()
    {
        var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(3, "AER") });
        return h;
    }

    private static Task<int> Run(CliHarness h, params string[] args) =>
        new KnownFailureCommand(h.Cli).RunAsync(args, default);

    [Fact]
    public async Task Listing_asks_for_the_active_ones_and_draws_each_block()
    {
        using var h = OneProject();
        h.Wire.Json("GET", Route, new List<KnownFailureDto> { AFailure(7), AFailure(8, "second", null) });

        Assert.Equal(0, await Run(h));

        Assert.Contains("retired=false", h.Wire.To("GET", Route).Single().Query);
        Assert.Contains("#7  flaky clock test  (windows)", h.Said);
        Assert.Contains("times out on a slow disk", h.Said);
        Assert.Contains("confirmed by Zimm-runner on 2026-12-15", h.Said);
        Assert.Contains("failed on the trunk at abc123", h.Said);
        Assert.Contains("#8  second", h.Said);
        Assert.DoesNotContain("#8  second  (", h.Said);
    }

    [Fact]
    public async Task All_asks_for_every_one_and_marks_the_retired()
    {
        using var h = OneProject();
        h.Wire.Json("GET", Route, new List<KnownFailureDto> { AFailure(7, retiredAt: new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero)) });

        Assert.Equal(0, await Run(h, "--all"));

        Assert.Contains("retired=all", h.Wire.To("GET", Route).Single().Query);
        Assert.Contains("[retired]", h.Said);
        Assert.Contains("retired by Nathan on 2026-12-15: fixed in #12", h.Said);
    }

    [Fact]
    public async Task Nothing_recorded_says_so_naming_the_project()
    {
        using var h = OneProject();
        h.Wire.Json("GET", Route, new List<KnownFailureDto>());

        Assert.Equal(0, await Run(h));

        Assert.Equal("no known failures on AER", h.Said.Trim());
    }

    [Fact]
    public async Task Project_is_resolved_by_key_without_regard_to_case()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(2, "OTH"), AProject(3, "AER") });
        h.Wire.Json("GET", Route, new List<KnownFailureDto>());

        Assert.Equal(0, await Run(h, "--project", "aer"));

        Assert.Single(h.Wire.To("GET", Route));
    }

    [Fact]
    public async Task An_unknown_project_is_named_and_nothing_else_is_called()
    {
        using var h = OneProject();

        Assert.Equal(1, await Run(h, "--project", "NOPE"));

        Assert.Contains("there is no project NOPE", h.Complained);
        Assert.Single(h.Wire.Calls);
    }

    [Fact]
    public async Task Several_visible_projects_are_refused_without_project()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(2, "OTH"), AProject(3, "AER") });

        Assert.Equal(1, await Run(h));

        Assert.Contains("--project", h.Complained);
        Assert.Single(h.Wire.Calls);
    }

    [Fact]
    public async Task Add_sends_the_trimmed_request_and_prints_the_id()
    {
        using var h = OneProject();
        h.Wire.Json("POST", Route, AFailure(9));

        Assert.Equal(0, await Run(
            h, "add", "  flaky clock test ", "--summary", " times out ", "--evidence", " failed on trunk ", "--where", " windows "));

        var sent = h.Wire.To("POST", Route).Single().Read<KnownFailureRequest>();
        Assert.Equal(new KnownFailureRequest("flaky clock test", "times out", "windows", "failed on trunk"), sent);
        Assert.Equal("recorded known failure #9", h.Said.Trim());
    }

    [Fact]
    public async Task Add_without_where_sends_none()
    {
        using var h = OneProject();
        h.Wire.Json("POST", Route, AFailure(9));

        Assert.Equal(0, await Run(h, "add", "n", "--summary", "s", "--evidence", "e"));

        Assert.Null(h.Wire.To("POST", Route).Single().Read<KnownFailureRequest>().Where);
    }

    [Theory]
    [InlineData("--evidence")]
    [InlineData("--summary")]
    public async Task Add_without_summary_or_evidence_is_refused_with_no_call(string given)
    {
        using var h = OneProject();

        Assert.Equal(1, await Run(h, "add", "n", given, "x"));

        Assert.Contains(given == "--summary" ? "--evidence" : "--summary", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("name", KnownFailureRequest.MaxName)]
    [InlineData("--summary", KnownFailureRequest.MaxSummary)]
    [InlineData("--where", KnownFailureRequest.MaxWhere)]
    [InlineData("--evidence", KnownFailureRequest.MaxEvidence)]
    public async Task An_over_length_field_is_refused_saying_limit_and_length_with_no_call(string field, int limit)
    {
        using var h = OneProject();
        var args = new Dictionary<string, string> { ["name"] = "n", ["--summary"] = "s", ["--evidence"] = "e", ["--where"] = "w" };
        args[field] = new string('x', limit + 1);

        Assert.Equal(1, await Run(h, "add", args["name"], "--summary", args["--summary"], "--evidence", args["--evidence"], "--where", args["--where"]));

        Assert.Contains($"is {limit + 1} characters; the limit is {limit}", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_multi_line_name_an_unknown_flag_and_a_second_argument_are_refused()
    {
        using var h = OneProject();

        Assert.Equal(1, await Run(h, "add", "a\nb", "--summary", "s", "--evidence", "e"));
        Assert.Equal(1, await Run(h, "add", "n", "--summary", "s", "--evidence", "e", "--bogus"));
        Assert.Equal(1, await Run(h, "add", "n", "second", "--summary", "s", "--evidence", "e"));
        Assert.Equal(1, await Run(h, "--bogus"));
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Retire_posts_the_note_to_the_failures_own_path()
    {
        using var h = OneProject();
        h.Wire.Json("POST", $"{Route}/7/retire", AFailure(7, retiredAt: DateTimeOffset.UtcNow));

        Assert.Equal(0, await Run(h, "retire", "7", "  fixed in #12 "));

        Assert.Equal("fixed in #12", h.Wire.To("POST", $"{Route}/7/retire").Single().Read<KnownFailureRetireRequest>().Note);
        Assert.Equal("retired known failure #7", h.Said.Trim());
    }

    [Fact]
    public async Task Retire_without_a_note_sends_none()
    {
        using var h = OneProject();
        h.Wire.Json("POST", $"{Route}/7/retire", AFailure(7, retiredAt: DateTimeOffset.UtcNow));

        Assert.Equal(0, await Run(h, "retire", "7"));

        Assert.Null(h.Wire.To("POST", $"{Route}/7/retire").Single().Read<KnownFailureRetireRequest>().Note);
    }

    [Theory]
    [InlineData("seven")]
    [InlineData("-3")]
    [InlineData("7.5")]
    public async Task Retire_with_a_non_integer_id_is_refused_with_no_call(string id)
    {
        using var h = OneProject();

        Assert.Equal(1, await Run(h, "retire", id));

        Assert.Contains("whole number", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_note_over_the_limit_is_refused_with_no_call()
    {
        using var h = OneProject();

        Assert.Equal(1, await Run(h, "retire", "7", new string('x', KnownFailureRetireRequest.MaxNote + 1)));

        Assert.Contains($"the limit is {KnownFailureRetireRequest.MaxNote}", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }
}
