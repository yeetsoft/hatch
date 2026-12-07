namespace Hatch.Cli.Tests;

/// <summary>
/// <c>global.json</c> - the SDK a checkout pins, judged by what <c>dotnet --version</c> answers
/// there, with the muxer and the installer both faked so no test needs an SDK.
/// </summary>
public sealed class GlobalJsonTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hatch-globaljson-test-").FullName;
    private readonly Transcript _say = new();
    private readonly List<string> _installs = [];
    private int _probes;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string text) => File.WriteAllText(Path.Combine(_dir, "global.json"), text);

    private const string Pinned = """{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" } }""";

    private static ProbeResult Fails(string output = "A compatible .NET SDK was not found.") => new(true, 145, output);

    private static ProbeResult Answers() => new(true, 0, "10.0.100");

    /// <param name="probes">What <c>dotnet --version</c> answers, call by call; the last answer repeats.</param>
    private GlobalJson Check(
        IReadOnlyList<ProbeResult> probes, string? refusal = null, (bool Ok, string Line)? install = null)
    {
        _probes = 0;
        return new GlobalJson(_say)
        {
            DotnetVersion = (_, _) => Task.FromResult(probes[Math.Min(_probes++, probes.Count - 1)]),
            Install = (argument, _) =>
            {
                _installs.Add(argument);
                return Task.FromResult(install ?? (true, "hatch: installed dotnet 10.0.100"));
            },
            Refusal = () => refusal,
            InstallDirectory = () => "/toolchains/dotnet",
            AfterInstall = () => { },
        };
    }

    [Fact]
    public async Task A_checkout_with_no_global_json_is_left_alone_and_nothing_is_asked()
    {
        var check = Check([Fails()]);

        var verdict = await check.CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Nothing, verdict.Outcome);
        Assert.Equal(0, _probes);
        Assert.Empty(_installs);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "sdk": {} }""")]
    [InlineData("""{ "sdk": { "rollForward": "latestMajor" } }""")]
    [InlineData("""{ "sdk": { "version": 10 } }""")]
    [InlineData("""{ "sdk": "10.0.100" }""")]
    [InlineData("[]")]
    public async Task A_global_json_that_names_no_sdk_version_is_left_alone(string text)
    {
        Write(text);

        var verdict = await Check([Fails()]).CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Nothing, verdict.Outcome);
        Assert.Equal(0, _probes);
        Assert.Empty(_installs);
        Assert.Empty(_say.Complained);
    }

    [Fact]
    public void A_pin_is_read_through_comments_and_a_trailing_comma()
    {
        Write("""
            {
              // what the build wants
              "sdk": {
                "version": "10.0.100", /* the band */
                "rollForward": "latestFeature",
              },
            }
            """);

        Assert.Equal("10.0.100", GlobalJson.Pin(Path.Combine(_dir, "global.json"), out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public async Task A_global_json_that_is_not_json_is_reported_once_and_left_alone()
    {
        Write("this is not { json");
        var check = Check([Fails()]);

        var first = await check.CheckAsync(_dir, default);
        var second = await check.CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Nothing, first.Outcome);
        Assert.Equal(GlobalJson.Outcome.Nothing, second.Outcome);
        Assert.Equal(0, _probes);
        Assert.Empty(_installs);

        var said = Assert.Single(_say.Complained);
        Assert.Contains("is not JSON", said, StringComparison.Ordinal);
        Assert.Contains("global.json", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pin_the_muxer_answers_runs_no_install()
    {
        Write(Pinned);

        var verdict = await Check([Answers()]).CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Nothing, verdict.Outcome);
        Assert.Null(verdict.Comment);
        Assert.Equal(1, _probes);
        Assert.Empty(_installs);
    }

    [Fact]
    public async Task An_unmet_pin_is_installed_once_asked_again_and_reported_as_installed()
    {
        Write(Pinned);

        var verdict = await Check([Fails(), Answers()]).CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Installed, verdict.Outcome);
        Assert.Equal("10.0.100", verdict.Version);
        Assert.Equal(
            "Installed .NET SDK 10.0.100 to /toolchains/dotnet, which this repository's global.json pins.",
            verdict.Comment);
        Assert.Equal(["dotnet@10.0.100"], _installs);
        Assert.Equal(2, _probes);
    }

    [Fact]
    public async Task An_install_that_fails_answers_the_failed_install_sentence_and_is_not_asked_again()
    {
        Write(Pinned);

        var verdict = await Check(
            [Fails()], install: (false, "hatch: could not install dotnet 10.0.100 - the download answered 404"))
            .CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Unmet, verdict.Outcome);
        Assert.Equal("hatch: could not install dotnet 10.0.100 - the download answered 404", verdict.Comment);
        Assert.Equal(1, _probes);
    }

    [Fact]
    public async Task A_pin_still_unmet_after_the_install_says_what_dotnet_last_said()
    {
        Write(Pinned);

        var verdict = await Check([Fails("first line\nA compatible .NET SDK was not found.\n")]).CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Unmet, verdict.Outcome);
        Assert.Equal(
            "hatch: could not install dotnet 10.0.100 - A compatible .NET SDK was not found.", verdict.Comment);
        Assert.Equal(["dotnet@10.0.100"], _installs);
    }

    [Theory]
    [InlineData("installing is off on this machine (HATCH_INSTALL=off)")]
    [InlineData("this runner is inside a container image, which is built from its declaration")]
    public async Task Where_installing_is_refused_the_pin_is_reported_on_stderr_and_nothing_is_installed(string refusal)
    {
        Write(Pinned);

        var verdict = await Check([Fails()], refusal).CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Refused, verdict.Outcome);
        Assert.Null(verdict.Comment);
        Assert.Empty(_installs);

        var said = Assert.Single(_say.Complained);
        Assert.Contains("10.0.100", said, StringComparison.Ordinal);
        Assert.Contains(refusal, said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_same_pin_in_the_same_checkout_is_attempted_once()
    {
        Write(Pinned);
        var check = Check(
            [Fails()], install: (false, "hatch: could not install dotnet 10.0.100 - no network"));

        var first = await check.CheckAsync(_dir, default);
        var second = await check.CheckAsync(_dir, default);

        Assert.Equal(GlobalJson.Outcome.Unmet, first.Outcome);
        Assert.Equal(GlobalJson.Outcome.Nothing, second.Outcome);
        Assert.Single(_installs);
    }

    [Fact]
    public async Task A_changed_pin_is_a_new_attempt()
    {
        Write(Pinned);
        var check = Check([Fails()], install: (false, "hatch: could not install dotnet 10.0.100 - no network"));
        await check.CheckAsync(_dir, default);

        Write("""{ "sdk": { "version": "10.0.200" } }""");
        await check.CheckAsync(_dir, default);

        Assert.Equal(["dotnet@10.0.100", "dotnet@10.0.200"], _installs);
    }
}
