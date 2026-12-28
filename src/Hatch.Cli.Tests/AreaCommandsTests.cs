namespace Hatch.Cli.Tests;

/// <summary><c>area list</c>, <c>add</c> and <c>edit</c>: a project's areas, each with its capabilities by level.</summary>
public sealed class AreaCommandsTests : RepoFixture
{
    private const string Areas = "/api/projects/3/areas";
    private const string Caps = "/api/projects/3/capabilities";

    private static ProjectDto AProject(int id, string key) =>
        new(id, key, key, 0, DateTimeOffset.UtcNow, null, null, [], null, [], false, false);

    private static AreaDto AArea(long id, int projectId, long? parentId, int position, string name) =>
        new(id, projectId, parentId, position, name, name, null, null, null, new int[9], "somebody",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    private static CapabilityDto Cap(long id, string name, long? areaId, int? level, string state = "not_checked") =>
        new(id, null, name, "Look", name, name, "somebody", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            state, null, [], 3, null, areaId, areaId is null ? null : "Area", level);

    private static void WireProject(CliHarness h, string key = "HA") =>
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(3, key) });

    private static Task<int> Area(CliHarness h, params string[] args) =>
        new AreaCommands(h.Cli).RunAsync(args, default);

    private static readonly AreaDto[] ThreeAreas =
    [
        AArea(1, 3, null, 1, "Alerts"),
        AArea(2, 3, 1, 1, "Email alerts"),
        AArea(3, 3, null, 2, "Stations"),
    ];

    private static readonly CapabilityDto[] SomeCaps =
    [
        Cap(14, "Quiet hours", 1, 6),
        Cap(15, "Digest by email", 2, 4, "holds"),
        Cap(12, "Page the on-call", 1, 5, "holds"),
        Cap(40, "Loose one", null, null),
    ];

    private const string Block =
        """
        HA areas
        Alerts  #1
          level 5  #12  holds  Page the on-call
          level 6  #14  not_checked  Quiet hours
          Email alerts  #2
            level 4  #15  holds  Digest by email
        Stations  #3  (no capabilities)
        """;

    [Fact]
    public async Task List_prints_each_area_with_its_capabilities_by_level()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("GET", Areas, ThreeAreas);
        h.Wire.Json("GET", Caps, SomeCaps);

        Assert.Equal(0, await Area(h, "list"));

        Assert.Equal(Block.ReplaceLineEndings("\n"), h.Said);
    }

    [Fact]
    public async Task List_with_project_names_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(3, "HA"), AProject(4, "PYC") });
        h.Wire.Json("GET", Areas, ThreeAreas);
        h.Wire.Json("GET", Caps, SomeCaps);

        Assert.Equal(0, await Area(h, "list", "--project", "ha"));

        Assert.Equal(Block.ReplaceLineEndings("\n"), h.Said);
    }

    [Fact]
    public async Task A_project_with_no_area_says_so_and_never_asks_for_capabilities()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("GET", Areas, Array.Empty<AreaDto>());

        Assert.Equal(0, await Area(h, "list"));

        Assert.Equal("HA has no areas", h.Said);
        Assert.Empty(h.Wire.To("GET", Caps));
    }

    [Fact]
    public async Task A_project_nobody_has_is_said_so()
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Area(h, "list", "--project", "NOPE"));

        Assert.Contains("there is no project NOPE", h.Complained);
        Assert.Empty(h.Wire.To("GET", Areas));
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public async Task Help_prints_the_usage(string flag)
    {
        using var h = new CliHarness();

        Assert.Equal(0, await Area(h, flag));
        Assert.Contains("hatch area list", h.Said);

        using var h2 = new CliHarness();
        Assert.Equal(0, await Area(h2, "list", flag));
        Assert.Contains("hatch area list", h2.Said);
        Assert.Empty(h2.Wire.Calls);
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("move")]
    [InlineData("remove")]
    [InlineData("order")]
    public async Task A_write_is_not_a_verb(string verb)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Area(h, verb, "Alerts"));

        Assert.Contains($"area does not do {verb}", h.Complained);
        Assert.Contains("hatch area list", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Add_posts_the_name_the_parent_and_the_summary_and_says_the_id()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("POST", Areas, AArea(9, 3, 1, 1, "Invoices") with { FullName = "Billing › Invoices" });

        Assert.Equal(0, await Area(h, "add", "Invoices", "--under", "1", "--summary", "what it is"));

        var sent = h.Wire.To("POST", Areas).Single().Body;
        Assert.Contains("\"name\":\"Invoices\"", sent);
        Assert.Contains("\"parentId\":1", sent);
        Assert.Contains("\"summary\":\"what it is\"", sent);
        Assert.DoesNotContain("position", sent);
        Assert.Equal("HA: added area Billing › Invoices  #9", h.Said);
    }

    [Fact]
    public async Task Add_with_no_under_sends_no_parent()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("POST", Areas, AArea(9, 3, null, 3, "Reports"));

        Assert.Equal(0, await Area(h, "add", "Reports"));

        var sent = h.Wire.To("POST", Areas).Single().Body;
        Assert.DoesNotContain("parentId", sent);
        Assert.Equal("HA: added area Reports  #9", h.Said);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("add", "Reports", "--under", "top")]
    [InlineData("add", "Reports", "--under", "0")]
    [InlineData("add", "Reports", "--under")]
    [InlineData("add", "Reports", "Again")]
    [InlineData("add", "Reports", "--position", "1")]
    public async Task Add_refused_for_a_bad_call_calls_nothing(params string[] args)
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Area(h, args));

        Assert.Contains("hatch area add", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Edit_sends_the_name_and_the_summary_and_never_a_parent()
    {
        using var h = new CliHarness();
        h.Wire.Json("PATCH", "/api/areas/4", AArea(4, 3, null, 1, "Paging"));

        Assert.Equal(0, await Area(h, "edit", "4", "--name", "Paging", "--summary", "who gets woken"));

        var sent = h.Wire.To("PATCH", "/api/areas/4").Single().Body;
        Assert.Contains("\"name\":\"Paging\"", sent);
        Assert.Contains("\"summary\":\"who gets woken\"", sent);
        Assert.DoesNotContain("parentId", sent);
        Assert.Equal("edited area Paging  #4", h.Said);
    }

    [Fact]
    public async Task Edit_with_an_empty_summary_sends_it_to_clear_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("PATCH", "/api/areas/4", AArea(4, 3, null, 1, "Alerts"));

        Assert.Equal(0, await Area(h, "edit", "4", "--summary", ""));

        var sent = h.Wire.To("PATCH", "/api/areas/4").Single().Body;
        Assert.Contains("\"summary\":\"\"", sent);
        Assert.DoesNotContain("\"name\"", sent);
        Assert.DoesNotContain("parentId", sent);
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("edit", "4")]
    [InlineData("edit", "four", "--name", "x")]
    [InlineData("edit", "0", "--name", "x")]
    [InlineData("edit", "4", "--parent", "1")]
    [InlineData("edit", "4", "--name")]
    public async Task Edit_refused_for_a_bad_call_calls_nothing(params string[] args)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Area(h, args));

        Assert.Contains("hatch area edit", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public void The_usage_says_a_key_adds_and_renames_and_no_longer_says_it_is_refused()
    {
        var usage = string.Join(' ', AreaCommands.AreaUsage);

        Assert.DoesNotContain("refused", usage);
        Assert.Contains("hatch area add", usage);
        Assert.Contains("hatch area edit", usage);
    }

    [Fact]
    public void Draw_groups_and_sorts_capabilities_itself_and_folds_a_name()
    {
        var lines = AreaCommands.Draw(
            [AArea(1, 3, null, 1, "Alerts")],
            [Cap(9, "Late", 1, 5), Cap(7, "Two\nlines", 1, 5), Cap(8, "Early", 1, 2)]);

        Assert.Equal(
            [
                "Alerts  #1",
                "  level 2  #8  not_checked  Early",
                "  level 5  #7  not_checked  Two lines",
                "  level 5  #9  not_checked  Late",
            ],
            lines);
    }
}
