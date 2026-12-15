using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// What a runner does about a dependency a repository declares and it lacks: installs it where this host
/// has a recipe, says how to by hand where it has none, and detects again so the next beat advertises the
/// new set.
/// </summary>
/// <remarks>
/// <para>Called with a repository's declared entries at the start of <c>go-to-work</c>, <c>do-my-work</c> and
/// <c>work</c>, and again whenever the poll reports a declaration, so a declaration that changes mid-night
/// is met without a restart. Nothing here is fatal: a failed install is one line, and the board's own fold
/// still keeps the runner off the step it cannot run.</para>
///
/// <para>Each (id, version) is attempted at most once per process, so a download that failed is not repeated
/// every poll; a declaration that changes is a new attempt. Every line is said once.</para>
/// </remarks>
public sealed class Provision
{
    /// <summary>The state a dependency file row holds when its declaration was read and understood.</summary>
    public const string ParsedState = "parsed";

    private readonly Terminal _say;
    private readonly IReadOnlyList<string> _declared;
    private readonly HashSet<string> _attempted = new(StringComparer.Ordinal);
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);
    private readonly Lazy<bool> _inContainer;
    private readonly Dictionary<string, DeclaredDependency> _standing = new(StringComparer.Ordinal);
    private Detection _detection;

    /// <param name="say">Where the lines go.</param>
    /// <param name="declared">What this machine declares itself: <c>HATCH_HAS</c> and the image's baked set.</param>
    /// <param name="detection">The detection run this runner started with.</param>
    public Provision(Terminal say, IReadOnlyList<string> declared, Detection detection)
    {
        _say = say;
        _declared = declared;
        _detection = detection;
        Has = detection.Merge(declared);
        Install = new InstallCommand(say).InstallOneAsync;
        Redetect = ct => DetectAsync(Environment, ct);
        _inContainer = new Lazy<bool>(() => InContainer());
    }

    /// <summary>What this runner advertises now: the detected set merged with what it declares.</summary>
    public IReadOnlyList<string> Has { get; private set; }

    /// <summary>Where each attempted install's result is recorded for the next beat. The process shares one.</summary>
    public InstallSlot Installs { get; init; } = new();

    /// <summary>Whether <c>HATCH_INSTALL</c> is off here.</summary>
    public bool Off { get; init; }

    /// <summary>Whether this process runs inside a container image, which is built from its declaration instead. A seam.</summary>
    public Func<bool> InContainer { get; init; } = InstallCommand.InRealContainer;

    /// <summary>The process environment <see cref="Redetect"/> puts the toolchain directory on the <c>PATH</c> of.</summary>
    public IDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    /// <summary>Installs <c>id</c> or <c>id@version</c> and answers how it went. A seam, because a test has no installer.</summary>
    public Func<string, CancellationToken, Task<(bool Ok, string Line)>> Install { get; init; }

    /// <summary>Detects again, after an install put something new on the <c>PATH</c>. A seam, because a test has no machine.</summary>
    public Func<CancellationToken, Task<Detection>> Redetect { get; init; }

    /// <summary>Told the new set whenever an install changed it, so the board's reads and the next beat carry it.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; init; }

    /// <summary>
    /// Meets what <paramref name="wanted"/> declares that <see cref="Has"/> lacks, in the order a recipe needs
    /// its requirements. Never throws except for cancellation.
    /// </summary>
    public async Task EnsureAsync(IEnumerable<DeclaredDependency> wanted, CancellationToken ct)
    {
        if (_inContainer.Value) return;

        var closure = DependencyRecipes.Closure(wanted.ToList());
        var unmet = Unmet(closure);
        var unmetIds = unmet.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);

        // Every id the closure declares that is already met is fine, whether it
        // was always fine or this call is what cleared it: this is what ends a
        // Failing row on a restart that finds the tool already there, and what a
        // tool fine from the start was always missing.
        foreach (var entry in closure)
        {
            if (unmetIds.Contains(entry.Id)) continue;
            Installs.Record(InstallSlot.Declared, entry.Id, null);
            _standing.Remove(entry.Id);
        }

        if (unmet.Count == 0) return;

        foreach (var entry in unmet) _standing[entry.Id] = entry;

        var installed = false;
        var refused = new List<string>();

        foreach (var entry in unmet)
        {
            ct.ThrowIfCancellationRequested();

            if (InstallCommand.ManualHint(entry.Id) is { } hint)
            {
                Once($"hatch: {entry.Id} not detected - {Why(entry)}; install it by hand: {hint}");
                continue;
            }

            if (Off)
            {
                refused.Add(entry.Id);
                continue;
            }

            if (!_attempted.Add($"{entry.Id}@{entry.Version}")) continue;

            var arg = entry.Version is null ? entry.Id : $"{entry.Id}@{entry.Version}";
            (bool Ok, string Line) result;
            try
            {
                result = await Install(arg, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                result = (false, $"hatch: could not install {arg} - {e.Message}");
            }

            Installs.Record(InstallSlot.Declared, entry.Id, result.Ok ? null : result.Line);

            if (result.Ok)
            {
                _say.Line(result.Line);
                installed = true;
                _standing.Remove(entry.Id);
            }
            else Once(result.Line);
        }

        if (refused.Count > 0)
        {
            Once(
                $"hatch: HATCH_INSTALL=off - not installing {string.Join(", ", refused.Distinct(StringComparer.Ordinal))}; " +
                "turn it on with `hatch config --install on`");
        }

        if (!installed) return;

        try
        {
            _detection = await Redetect(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Once($"hatch: could not detect again after installing - {e.Message}");
            return;
        }

        Has = _detection.Merge(_declared);
        OnChange?.Invoke(Has);
    }

    /// <summary>
    /// Looks again for every id still standing unmet from an earlier <see cref="EnsureAsync"/>, with
    /// no install attempt - so a tool installed by hand mid-run ends its row within one poll, with no
    /// restart and no declaration change. Does nothing when nothing is standing, or in a container.
    /// </summary>
    public async Task RecheckAsync(CancellationToken ct)
    {
        if (_inContainer.Value || _standing.Count == 0) return;

        try
        {
            _detection = await Redetect(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Once($"hatch: could not detect again - {e.Message}");
            return;
        }

        Has = _detection.Merge(_declared);
        OnChange?.Invoke(Has);

        var unmetIds = Unmet(_standing.Values.ToList()).Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var id in _standing.Keys.ToList())
        {
            if (unmetIds.Contains(id)) continue;
            Installs.Record(InstallSlot.Declared, id, null);
            _standing.Remove(id);
        }
    }

    /// <summary>
    /// The entries <paramref name="closure"/> declares that <see cref="Has"/> does not meet, one per id: the
    /// highest version unmet, since a version is a minimum and installing it meets the lower ones too.
    /// Keeps the closure's order.
    /// </summary>
    private List<DeclaredDependency> Unmet(IReadOnlyList<DeclaredDependency> closure)
    {
        var held = Has.Select(entry => entry.Split('@', 2))
            .Select(parts => (Id: parts[0], Version: parts.Length > 1 ? parts[1] : null))
            .ToList();

        var unmet = new List<DeclaredDependency>();
        foreach (var group in closure.GroupBy(entry => entry.Id, StringComparer.Ordinal))
        {
            var lacking = group.Where(entry =>
                !held.Any(h => h.Id == entry.Id && DependencyVersion.Satisfies(entry.Version, h.Version))).ToList();
            if (lacking.Count == 0) continue;

            var highest = lacking[0];
            foreach (var candidate in lacking.Skip(1))
            {
                if (DependencyVersion.Satisfies(highest.Version, candidate.Version)) highest = candidate;
            }

            unmet.Add(highest);
        }

        return unmet;
    }

    private string Why(DeclaredDependency entry)
    {
        var seen = _detection.Results.FirstOrDefault(result => result.Id == entry.Id);
        if (seen is { Present: false, Why: { } absent }) return absent;
        if (seen is { Present: true }) return $"found {seen.Version ?? "no version"}, and the repository declares {entry.Version}";
        return "this machine does not have it";
    }

    private void Once(string line)
    {
        if (_said.Add(line)) _say.Complain(line);
    }

    private static Task<Detection> DetectAsync(IDictionary<string, string?> environment, CancellationToken ct)
    {
        // The folder an install made may not have existed when this process started.
        Detect.ToolchainDirectories = Toolchain.ApplyToProcess(environment);
        return Detect.RunAsync(
            System.Environment.GetEnvironmentVariable("PATH"), Detect.CurrentOs(), Detect.Lookup(environment),
            Detect.RealProbe, ct);
    }
}
