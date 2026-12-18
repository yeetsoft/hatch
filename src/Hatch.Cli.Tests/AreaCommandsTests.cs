namespace Hatch.Cli.Tests;

/// <summary><c>area list</c>: a project's areas, each with its capabilities by level.</summary>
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
    [InlineData("add")]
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
