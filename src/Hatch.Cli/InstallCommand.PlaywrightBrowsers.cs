namespace Hatch.Cli;

/// <summary>
/// The <c>playwright-browsers</c> recipe of <see cref="InstallCommand"/>: <c>npm ci</c> and <c>npx playwright
/// install</c> run inside a checkout, so the browsers match whatever version that checkout's own
/// <c>package-lock.json</c> pins.
/// </summary>
/// <remarks>
/// This is the one recipe that runs inside a repository rather than from a vendor archive - the version has
/// to come from the checkout, not a declaration, since that is the version the tests there were written
/// against. <c>node</c> installs first, through its own recipe, when this host has none, the way
/// <c>src/Hatch.Contracts/DependencyRecipes.cs</c> requires it of an image build.
/// </remarks>
public sealed partial record InstallCommand
{
    private string NodeFile => Os == "windows" ? "node.exe" : "node";

    private string NpmFile => Os == "windows" ? "npm.cmd" : "npm";

    private string NpxFile => Os == "windows" ? "npx.cmd" : "npx";

    private async Task<(bool Ok, string Line)> InstallPlaywrightBrowsersAsync(string name, string? version, CancellationToken ct)
    {
        string Failed(string why) => $"hatch: could not install {name} - {why}";

        if (version is not null)
            return (false, Failed("the version comes from the checkout's own package-lock.json, not one given here"));

        var checkout = CheckoutRoot();
        if (checkout is null) return (false, Failed("needs a checkout, and this is not one"));

        var node = await Run(NodeFile, ["--version"], checkout, new Dictionary<string, string?>(), ct);
        if (node is not { Completed: true, ExitCode: 0 })
        {
            var (ok, line) = await InstallNodeAsync("node", null, ct);
            if (!ok) return (false, line);

            Say.Line(line);
            ReapplyToolchain(Root);
        }

        if (File.Exists(Path.Combine(checkout, "package-lock.json")))
        {
            var ci = await Run(NpmFile, ["ci"], checkout, new Dictionary<string, string?>(), ct);
            if (!ci.Completed)
                return (false, Failed($"npm ci did not finish within {InstallTimeout.TotalMinutes:0} minutes, or would not start"));
            if (ci.ExitCode != 0)
                return (false, Failed(LastLine(ci.Output) ?? $"npm ci exited with code {ci.ExitCode}"));
        }

        var install = await Run(NpxFile, ["playwright", "install"], checkout, new Dictionary<string, string?>(), ct);
        if (!install.Completed)
            return (false, Failed($"npx playwright install did not finish within {InstallTimeout.TotalMinutes:0} minutes, or would not start"));
        if (install.ExitCode != 0)
        {
            var why = LastLine(install.Output) ?? $"npx playwright install exited with code {install.ExitCode}";
            if (Os == "linux") why += " - `npx playwright install-deps` needs an administrator";
            return (false, Failed(why));
        }

        return (true, $"hatch: installed playwright-browsers in {checkout}");
    }
}
