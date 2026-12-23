namespace Hatch.Cli.Tests;

/// <summary>
/// <c>hatch render</c> and the <see cref="Chromium"/> lookup under it. The tests
/// that take a real picture need the Playwright browsers and are skipped where
/// the machine has none.
/// </summary>
public sealed class RenderCommandTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("hatch-render-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string Temp => Path.Combine(root, "temp");

    private string Page(string html = "<html><body style='margin:0'><h1>Hello</h1></body></html>", string name = "page.html")
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, html);
        return path;
    }

    private static Func<string, string?> Env(params (string, string)[] pairs)
    {
        var map = pairs.ToDictionary(p => p.Item1, p => p.Item2);
        return name => map.GetValueOrDefault(name);
    }

    /// <summary>A cache for <paramref name="os"/> holding the given browsers, as (folder, path inside it).</summary>
    private string Cache(string os, params (string Folder, string Executable)[] browsers)
    {
        var cache = Path.Combine(root, "cache-" + os, "ms-playwright");
        Directory.CreateDirectory(cache);
        foreach (var (folder, executable) in browsers)
        {
            var path = Path.Combine(cache, folder, executable);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "not a browser");
        }

        return cache;
    }

    private static (string Os, string Shell, string Full) Layout(string os) => os switch
    {
        "windows" => (os, "chrome-headless-shell-win64/chrome-headless-shell.exe", "chrome-win64/chrome.exe"),
        "macos" => (os, "chrome-headless-shell-mac-arm64/chrome-headless-shell", "chrome-mac/Chromium.app/Contents/MacOS/Chromium"),
        _ => (os, "chrome-linux/headless_shell/chrome-headless-shell", "chrome-linux/chrome"),
    };

    private static Func<string, string?> Pointing(string cache) => Env(("PLAYWRIGHT_BROWSERS_PATH", cache));

    private RenderCommand Command(Transcript say, Func<string, string?>? env = null) =>
        new(say, env ?? Env(("PLAYWRIGHT_BROWSERS_PATH", Path.Combine(root, "no-cache"))), Temp);

    private static async Task<(int Exit, Transcript Say)> RunAsync(Func<Transcript, RenderCommand> Make, params string[] args)
    {
        var say = new Transcript();
        return (await Make(say).RunAsync(args, CancellationToken.None), say);
    }

    // ----------------------------------------------------------------- refusal

    [Fact]
    public async Task With_no_chromium_it_refuses_in_one_sentence_and_writes_nothing()
    {
        var say = new Transcript();
        Directory.CreateDirectory(Path.Combine(root, "no-cache"));

        var exit = await Command(say).RunAsync([Page()], CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Empty(say.Said);
        var sentence = Assert.Single(say.Complained);
        Assert.Contains("playwright-browsers", sentence);
        Assert.Contains("hatch install playwright-browsers", sentence);
        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task A_cache_kept_in_node_modules_finds_no_chromium()
    {
        var say = new Transcript();

        var exit = await new RenderCommand(say, Env(("PLAYWRIGHT_BROWSERS_PATH", "0")), Temp).RunAsync([Page()], CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Contains("no Chromium found", Assert.Single(say.Complained));
        Assert.False(Directory.Exists(Temp));
    }

    // ------------------------------------------------------------ Chromium.Find

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    [InlineData("linux")]
    public void The_headless_shell_wins_over_full_chromium(string os)
    {
        var (_, shell, full) = Layout(os);
        var cache = Cache(os, ("chromium-1100", full), ("chromium_headless_shell-1100", shell));

        var found = Chromium.Find(os, Pointing(cache));

        Assert.NotNull(found);
        Assert.EndsWith(Path.GetFileName(shell), found);
        Assert.Contains("chromium_headless_shell-1100", found);
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    [InlineData("linux")]
    public void Full_chromium_is_used_when_there_is_no_headless_shell(string os)
    {
        var (_, _, full) = Layout(os);
        var cache = Cache(os, ("chromium-1100", full));

        var found = Chromium.Find(os, Pointing(cache));

        Assert.NotNull(found);
        Assert.EndsWith(Path.GetFileName(full), found);
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    [InlineData("linux")]
    public void The_highest_build_wins(string os)
    {
        var (_, shell, _) = Layout(os);
        var cache = Cache(os, ("chromium_headless_shell-999", shell), ("chromium_headless_shell-1243", shell), ("chromium_headless_shell-1100", shell));

        var found = Chromium.Find(os, Pointing(cache));

        Assert.Contains("chromium_headless_shell-1243", found);
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    [InlineData("linux")]
    public void Browsers_kept_in_node_modules_are_not_found(string os)
    {
        Cache(os, ("chromium-1100", Layout(os).Full));

        Assert.Null(Chromium.Find(os, Env(("PLAYWRIGHT_BROWSERS_PATH", "0"))));
    }

    [Fact]
    public void A_missing_or_unrelated_cache_finds_nothing()
    {
        var cache = Cache("linux", ("firefox-1400", "firefox/firefox"), ("chromium-1100", "readme.txt"));

        Assert.Null(Chromium.Find("linux", Pointing(cache)));
        Assert.Null(Chromium.Find("linux", Pointing(Path.Combine(root, "nowhere"))));
    }

    // ---------------------------------------------------------------- arguments

    [Theory]
    [InlineData("--width", "abc")]
    [InlineData("--width", "0")]
    [InlineData("--width", "-5")]
    [InlineData("--width", "1.5")]
    [InlineData("--height", "20000")]
    [InlineData("--height", "abc")]
    public async Task A_size_that_is_not_a_whole_number_in_range_is_refused(string flag, string value)
    {
        var (exit, say) = await RunAsync(s => Command(s), Page(), flag, value);

        Assert.Equal(1, exit);
        Assert.Contains($"hatch: {flag} takes a whole number", say.Complained[0]);
        Assert.Contains(say.Complained, l => l.StartsWith("usage: hatch render"));
        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task The_arguments_it_cannot_use_are_refused_with_the_usage_block()
    {
        var page = Page();
        foreach (var (args, what) in new (string[], string)[]
        {
            ([], "render takes"),
            ([page, page], "render takes"),
            ([page, "--bogus"], "render does not take --bogus"),
            ([page, "--out"], "--out needs a value"),
            ([page, "--width"], "--width needs a value"),
            ([page, "--width", "1", "--width", "2"], "--width is said twice"),
            ([page, "--full-page", "--full-page"], "--full-page is said twice"),
            ([Path.Combine(root, "missing.html")], "missing.html is not a file"),
        })
        {
            var (exit, say) = await RunAsync(s => Command(s), args);

            Assert.Equal(1, exit);
            Assert.Contains(what, say.Complained[0]);
            Assert.Empty(say.Said);
        }

        Assert.False(Directory.Exists(Temp));
    }

    [Fact]
    public async Task Help_prints_the_usage_on_standard_output()
    {
        var (exit, say) = await RunAsync(s => Command(s), "--help");

        Assert.Equal(0, exit);
        Assert.Equal(RenderCommand.RenderUsage, say.Said);
    }

    [Fact]
    public void An_address_is_kept_as_given_and_a_path_is_not_one()
    {
        Assert.True(RenderCommand.IsUrl("https://example.test/a"));
        Assert.True(RenderCommand.IsUrl("HTTP://example.test/a"));
        Assert.True(RenderCommand.IsUrl("file:///tmp/a.html"));
        Assert.False(RenderCommand.IsUrl(@"C:\mockups\a.html"));
        Assert.False(RenderCommand.IsUrl("mockups/a.html"));
    }

    [Fact]
    public void The_picture_is_named_for_the_page_file_or_page()
    {
        Assert.Equal("login.png", RenderCommand.PictureName("mockups/login.html"));
        Assert.Equal("login.png", RenderCommand.PictureName(@"C:\mockups\login.htm"));
        Assert.Equal("page.png", RenderCommand.PictureName("https://example.test/login.html"));
        Assert.Equal("page.png", RenderCommand.PictureName("file:///tmp/login.html"));
    }

    [Fact]
    public void The_browser_is_started_headless_at_the_size_with_its_own_profile()
    {
        var plain = RenderCommand.BrowserArguments("/p", "file:///a.html", 600, 300, "/o.png", privileged: false);

        Assert.Equal(
            ["--headless", "--use-mock-keychain", "--disable-gpu", "--hide-scrollbars", "--window-size=600,300", "--screenshot=/o.png", "--user-data-dir=/p", "file:///a.html"],
            plain);

        var root = RenderCommand.BrowserArguments("/p", "about:blank", 1280, 800, null, privileged: true);
        Assert.Contains("--no-sandbox", root);
        Assert.Contains("--use-mock-keychain", root);
        Assert.Contains("--remote-debugging-port=0", root);
        Assert.DoesNotContain(root, a => a.StartsWith("--screenshot"));
        Assert.Equal("about:blank", root[^1]);
    }

    // ------------------------------------------------------ real renders (skipped)

    private static string? Browser() => Chromium.Find(Detect.CurrentOs(), Environment.GetEnvironmentVariable);

    private static (int Width, int Height) Size(string png)
    {
        var bytes = File.ReadAllBytes(png);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], bytes[..8]);
        static int Be(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
        return (Be(bytes, 16), Be(bytes, 20));
    }

    private RenderCommand Real(Transcript say) => new(say, Environment.GetEnvironmentVariable, Temp);

    [SkippableFact]
    public async Task A_page_renders_at_1280_by_800_under_the_temporary_directory()
    {
        Skip.If(Browser() is null, "no Playwright browser on this machine");
        var say = new Transcript();

        var exit = await Real(say).RunAsync([Page()], CancellationToken.None);

        Assert.True(exit == 0, string.Join("\n", say.Complained));
        var path = Assert.Single(say.Said);
        Assert.StartsWith(Path.Combine(Temp, "hatch-renders"), path);
        Assert.Equal("page.png", Path.GetFileName(path));
        Assert.Equal((1280, 800), Size(path));
        Assert.DoesNotContain(Directory.EnumerateDirectories(Temp), d => Path.GetFileName(d).StartsWith("hatch-render-profile-"));
    }

    [SkippableFact]
    public async Task Width_and_height_set_the_size_and_out_names_a_directory()
    {
        Skip.If(Browser() is null, "no Playwright browser on this machine");
        var into = Directory.CreateDirectory(Path.Combine(root, "into")).FullName;
        var say = new Transcript();

        var exit = await Real(say).RunAsync([Page(name: "login.html"), "--width", "600", "--height", "300", "--out", into], CancellationToken.None);

        Assert.True(exit == 0, string.Join("\n", say.Complained));
        var path = Assert.Single(say.Said);
        Assert.Equal(Path.Combine(into, "login.png"), path);
        Assert.Equal((600, 300), Size(path));
        Assert.False(Directory.Exists(Temp) && Directory.EnumerateDirectories(Temp, "hatch-renders").Any());
    }

    [SkippableFact]
    public async Task Out_naming_a_file_makes_its_folder()
    {
        Skip.If(Browser() is null, "no Playwright browser on this machine");
        var target = Path.Combine(root, "made", "deep", "shot.png");
        var say = new Transcript();

        var exit = await Real(say).RunAsync([Page(), "--out", target], CancellationToken.None);

        Assert.True(exit == 0, string.Join("\n", say.Complained));
        Assert.Equal(target, Assert.Single(say.Said));
        Assert.Equal((1280, 800), Size(target));
    }

    [SkippableFact]
    public async Task Full_page_makes_the_picture_as_tall_as_the_page()
    {
        Skip.If(Browser() is null, "no Playwright browser on this machine");
        var tall = Page("<html><body style='margin:0'><div style='height:2000px;background:#369'></div></body></html>", "tall.html");
        var say = new Transcript();

        var exit = await Real(say).RunAsync([tall, "--full-page"], CancellationToken.None);

        Assert.True(exit == 0, string.Join("\n", say.Complained));
        Assert.Equal((1280, 2000), Size(Assert.Single(say.Said)));
    }
}
