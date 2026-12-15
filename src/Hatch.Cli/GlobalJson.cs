using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// What a <c>global.json</c> at the root of a checkout says about the .NET SDK, and whether this
/// machine has it: the pin is met when <c>dotnet --version</c> run in that directory answers.
/// </summary>
/// <remarks>
/// <para>The declaration in <c>.hatch/dependencies.json</c> is a minimum, and the .NET muxer
/// refuses a build when the band a <c>global.json</c> pins is missing whatever the roll-forward
/// rule says - so the muxer is the judge, asked rather than parsed. An unmet pin is installed
/// through <see cref="InstallCommand"/>, which puts the SDK in the folder Hatch owns.</para>
///
/// <para>One instance lives as long as the process: each (checkout, pin) is attempted at most
/// once, so a download that failed is not retried on every increment. A changed
/// <c>global.json</c> names a different pin and is a new attempt.</para>
/// </remarks>
public sealed class GlobalJson(Terminal say)
{
    /// <summary>The file, at the root of a checkout.</summary>
    public const string FileName = "global.json";

    /// <summary>How long <c>dotnet --version</c> gets: longer than a detection probe, since the muxer's first run is slow.</summary>
    public static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(30);

    /// <summary>What the check found in one checkout.</summary>
    public enum Outcome
    {
        /// <summary>There was nothing to say: no pin, a pin met, or one already dealt with.</summary>
        Nothing,

        /// <summary>The pin was unmet and the install made it met.</summary>
        Installed,

        /// <summary>The pin was unmet, and is still.</summary>
        Unmet,

        /// <summary>The pin is unmet and nothing was installed, because this machine does not install.</summary>
        Refused,
    }

    /// <summary>The outcome, the pinned version, and the sentence for the ticket where there is one.</summary>
    public sealed record Verdict(Outcome Outcome, string Version, string? Comment)
    {
        /// <summary><c>dotnet --version</c> answered for a pin without anything being installed.</summary>
        public bool PinMet { get; init; }

        /// <summary>
        /// Why an earlier install failed, where the pin is still unmet and was not tried again. The
        /// outcome is <see cref="Outcome.Nothing"/>, since there is nothing new to say.
        /// </summary>
        public string? Standing { get; init; }
    }

    /// <summary>Runs <c>dotnet --version</c> in a directory. A seam, so no test needs an SDK.</summary>
    public Func<string, CancellationToken, Task<ProbeResult>> DotnetVersion { get; init; } =
        (directory, ct) => Detect.ProbeIn("dotnet", ["--version"], VersionTimeout, ct, directory);

    /// <summary>
    /// Installs <c>dotnet@&lt;version&gt;</c>, as <c>hatch install</c> does: the sentence it ends
    /// with and whether it worked. A seam.
    /// </summary>
    public Func<string, CancellationToken, Task<(bool Ok, string Line)>> Install { get; init; } =
        (argument, ct) => new InstallCommand(say).InstallOneAsync(argument, ct);

    /// <summary>
    /// Why nothing may be installed here - <c>HATCH_INSTALL</c> is off, or this is a container
    /// image - or null where it may. A seam.
    /// </summary>
    public Func<string?> Refusal { get; init; } = () => null;

    /// <summary>
    /// The refusal for this machine: <c>HATCH_INSTALL=off</c>, or a container image, which is built
    /// from the declaration instead.
    /// </summary>
    public static Func<string?> RefusalFor(Settings settings) => () =>
        settings.RefusesInstall ? "installing is off on this machine (HATCH_INSTALL=off)"
        : InstallCommand.InRealContainer() ? "this runner is inside a container image, which is built from its declaration"
        : null;

    /// <summary>The folder an install lands in, for the sentence on the ticket. A seam.</summary>
    public Func<string> InstallDirectory { get; init; } = () => Toolchain.Folder(Toolchain.Root(), "dotnet");

    /// <summary>
    /// Puts the toolchain folder first on this process's <c>PATH</c> again after an install, since it
    /// may not have existed when the process started. A seam.
    /// </summary>
    public Action AfterInstall { get; init; } = ReapplyToolchain;

    /// <summary>
    /// The pin: <c>sdk.version</c> in the file at <paramref name="path"/>, or null where the file
    /// names none. <paramref name="problem"/> is the sentence when the file is not JSON.
    /// Comments and trailing commas are read, as the .NET host reads them.
    /// </summary>
    public static string? Pin(string path, out string? problem)
    {
        problem = null;

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            return document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("sdk", out var sdk) && sdk.ValueKind == JsonValueKind.Object
                && sdk.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
                && version.GetString() is { Length: > 0 } pinned
                    ? pinned.Trim()
                    : null;
        }
        catch (JsonException e)
        {
            problem = e.Message;
            return null;
        }
    }

    private readonly HashSet<string> _seen = [];
    private readonly Dictionary<string, string> _failures = [];
    private readonly object _gate = new();

    /// <summary>
    /// Looks in <paramref name="directory"/> for a pin this machine cannot meet, and installs it
    /// where it may. Never throws for a pin: whatever goes wrong is in the verdict.
    /// </summary>
    public async Task<Verdict> CheckAsync(string directory, CancellationToken ct)
    {
        var none = new Verdict(Outcome.Nothing, "", null);
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return none;

        var pin = Pin(path, out var problem);
        if (problem is not null)
        {
            if (Once($"unreadable|{path}"))
                say.Complain($"hatch: {path} is not JSON ({problem}) - leaving it alone");
            return none;
        }

        if (pin is null) return none;

        if (Met(await DotnetVersion(directory, ct))) return none with { Version = pin, PinMet = true };

        // One attempt per pin per checkout: the answer was given, on the ticket or on stderr.
        var attempt = $"pin|{path}|{pin}";
        if (!Once(attempt)) return none with { Version = pin, Standing = Failure(attempt) };

        if (Refusal() is { } why)
        {
            say.Complain(
                $"hatch: {path} pins .NET SDK {pin} and `dotnet --version` fails there - not installing it, because {why}");
            return new Verdict(Outcome.Refused, pin, null);
        }

        var (ok, line) = await Install($"dotnet@{pin}", ct);
        if (!ok) return Unmet(attempt, pin, line);

        AfterInstall();

        var after = await DotnetVersion(directory, ct);
        if (Met(after))
            return new Verdict(
                Outcome.Installed, pin,
                $"Installed .NET SDK {pin} to {InstallDirectory()}, which this repository's global.json pins.");

        return Unmet(
            attempt, pin,
            $"hatch: could not install dotnet {pin} - {LastLine(after.Output) ?? "dotnet --version still fails after the install"}");
    }

    private Verdict Unmet(string attempt, string pin, string line)
    {
        lock (_gate) _failures[attempt] = line;
        return new Verdict(Outcome.Unmet, pin, line);
    }

    private string? Failure(string attempt)
    {
        lock (_gate) return _failures.GetValueOrDefault(attempt);
    }

    private static bool Met(ProbeResult result) => result is { Completed: true, ExitCode: 0 };

    private bool Once(string key)
    {
        lock (_gate) return _seen.Add(key);
    }

    private static string? LastLine(string output) =>
        output.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0);

    private static void ReapplyToolchain()
    {
        var environment = Environment.GetEnvironmentVariables()
            .Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => e.Value as string);

        Detect.ToolchainDirectories = Toolchain.ApplyToProcess(environment);
    }
}
