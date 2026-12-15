using Hatch.Contracts;

namespace Hatch.Cli.Tests;

/// <summary>
/// What a runner does about a declared dependency it lacks: the installer and the detection both faked, so
/// nothing is downloaded and no machine is read.
/// </summary>
public sealed class ProvisionTests
{
    private readonly Transcript _say = new();
    private readonly List<string> _installs = [];
    private int _detections;

    private static DeclaredDependency Dep(string id, string? version = null) => new(id, version);

    private static Detection Detected(params (string Id, string? Version)[] present) =>
        new(
        [
            .. present.Select(p => new DetectorResult(p.Id, true, p.Version, null)),
            .. new[] { "dotnet", "docker", "make" }
                .Where(id => present.All(p => p.Id != id))
                .Select(id => new DetectorResult(id, false, null, $"{id} did not answer")),
        ]);

    /// <summary>A provision whose installer succeeds, and whose next detection finds everything installed so far.</summary>
    private Provision Make(
        Detection? start = null, bool off = false, bool container = false, Func<string, (bool Ok, string Line)>? installs = null,
        IReadOnlyList<string>? declared = null)
    {
        var found = new List<(string Id, string? Version)>();
        return new Provision(_say, declared ?? [], start ?? Detected())
        {
            Off = off,
            InContainer = () => container,
            Install = (arg, _) =>
            {
                _installs.Add(arg);
                var result = installs?.Invoke(arg) ?? (true, $"hatch: installed {arg}");
                if (result.Ok)
                {
                    var at = arg.IndexOf('@');
                    found.Add(at < 0 ? (arg, null) : (arg[..at], arg[(at + 1)..]));
                }

                return Task.FromResult(result);
            },
            Redetect = _ =>
            {
                _detections++;
                return Task.FromResult(Detected(found.ToArray()));
            },
        };
    }

    private string Complained => string.Join("\n", _say.Complained);

    [Fact]
    public async Task An_unmet_dotnet_is_installed_at_the_version_declared()
    {
        var provision = Make();

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);

        Assert.Equal(["dotnet@10.0.100"], _installs);
        Assert.Contains("hatch: installed dotnet@10.0.100", _say.Said);
        Assert.Empty(_say.Complained);
    }

    [Fact]
    public async Task A_bare_declaration_is_passed_through_bare_and_the_installers_own_refusal_is_one_line()
    {
        var provision = Make(installs: arg => (false, $"hatch: could not install {arg} - a version is needed, like dotnet@10"));

        await provision.EnsureAsync([Dep("dotnet")], default);
        await provision.EnsureAsync([Dep("dotnet")], default);

        Assert.Equal(["dotnet"], _installs);
        Assert.Equal("hatch: could not install dotnet - a version is needed, like dotnet@10", Complained);
    }

    [Fact]
    public async Task A_met_entry_is_not_installed()
    {
        var provision = Make(Detected(("dotnet", "10.0.103")));

        await provision.EnsureAsync([Dep("dotnet", "10.0.100"), Dep("dotnet", "10"), Dep("dotnet")], default);

        Assert.Empty(_installs);
        Assert.Equal(0, _detections);
    }

    [Fact]
    public async Task A_version_above_what_is_held_is_unmet()
    {
        var provision = Make(Detected(("dotnet", "9.0.300")));

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);

        Assert.Equal(["dotnet@10.0.100"], _installs);
    }

    [Fact]
    public async Task Two_declared_versions_install_the_highest_once()
    {
        var provision = Make();

        await provision.EnsureAsync([Dep("dotnet", "9.0.300"), Dep("dotnet", "10.0.100")], default);

        Assert.Equal(["dotnet@10.0.100"], _installs);
    }

    [Fact]
    public async Task An_entry_with_no_host_recipe_is_not_attempted_and_says_how_to_install_it_by_hand_once()
    {
        var provision = Make();

        await provision.EnsureAsync([Dep("docker")], default);
        await provision.EnsureAsync([Dep("docker")], default);

        Assert.Empty(_installs);
        Assert.Equal(
            "hatch: docker not detected - docker did not answer; install it by hand: " +
            InstallCommand.ManualHint("docker"),
            Complained);
    }

    [Fact]
    public async Task A_failed_install_says_the_tools_last_line_once_and_is_not_retried()
    {
        var provision = Make(installs: arg => (false, $"hatch: could not install {arg} - the installer exited with code 1"));

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);
        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);

        Assert.Equal(["dotnet@10.0.100"], _installs);
        Assert.Equal("hatch: could not install dotnet@10.0.100 - the installer exited with code 1", Complained);
        Assert.Equal(0, _detections);
    }

    [Fact]
    public async Task A_changed_declaration_is_a_new_attempt()
    {
        var provision = Make(installs: arg => (false, $"hatch: could not install {arg} - no"));

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);
        await provision.EnsureAsync([Dep("dotnet", "10.0.200")], default);

        Assert.Equal(["dotnet@10.0.100", "dotnet@10.0.200"], _installs);
    }

    [Fact]
    public async Task An_installer_that_throws_is_a_failure_line_and_the_runner_carries_on()
    {
        var provision = new Provision(_say, [], Detected())
        {
            InContainer = () => false,
            Install = (_, _) => throw new IOException("disk full"),
        };

        await provision.EnsureAsync([Dep("dotnet", "10")], default);

        Assert.Equal("hatch: could not install dotnet@10 - disk full", Complained);
    }

    [Fact]
    public async Task Install_off_installs_nothing_and_names_the_variable_once()
    {
        var provision = Make(off: true);

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);
        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);

        Assert.Empty(_installs);
        var line = Assert.Single(_say.Complained);
        Assert.Contains("HATCH_INSTALL=off", line, StringComparison.Ordinal);
        Assert.Contains("dotnet", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Install_off_says_nothing_when_nothing_is_lacking()
    {
        var provision = Make(Detected(("dotnet", "10.0.103")), off: true);

        await provision.EnsureAsync([Dep("dotnet", "10")], default);

        Assert.Empty(_say.Complained);
    }

    [Fact]
    public async Task A_container_runner_does_nothing_and_says_nothing()
    {
        var provision = Make(container: true);

        await provision.EnsureAsync([Dep("dotnet", "10"), Dep("docker")], default);

        Assert.Empty(_installs);
        Assert.Empty(_say.Complained);
        Assert.Equal(0, _detections);
    }

    [Fact]
    public async Task After_an_install_detection_runs_again_and_the_set_is_merged_with_what_is_declared()
    {
        var changed = new List<IReadOnlyList<string>>();
        var found = new List<(string, string?)>();
        var provision = new Provision(_say, ["postgres"], Detected())
        {
            InContainer = () => false,
            Install = (arg, _) =>
            {
                found.Add(("dotnet", "10.0.103"));
                return Task.FromResult((true, "hatch: installed"));
            },
            Redetect = _ =>
            {
                _detections++;
                return Task.FromResult(Detected(found.ToArray()));
            },
            OnChange = changed.Add,
        };

        Assert.Equal(["postgres"], provision.Has);

        await provision.EnsureAsync([Dep("dotnet", "10")], default);

        Assert.Equal(1, _detections);
        Assert.Equal(["dotnet@10.0.103", "postgres"], provision.Has);
        Assert.Equal(["dotnet@10.0.103", "postgres"], Assert.Single(changed));
    }

    [Fact]
    public async Task A_second_ensure_for_what_was_just_installed_is_a_no_op()
    {
        var provision = Make();

        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);
        await provision.EnsureAsync([Dep("dotnet", "10.0.100")], default);

        Assert.Single(_installs);
        Assert.Equal(1, _detections);
    }

    [Fact]
    public async Task A_failed_detection_after_an_install_is_a_line_and_keeps_the_old_set()
    {
        var provision = new Provision(_say, [], Detected())
        {
            InContainer = () => false,
            Install = (_, _) => Task.FromResult((true, "hatch: installed")),
            Redetect = _ => throw new IOException("no shell"),
        };

        await provision.EnsureAsync([Dep("dotnet", "10")], default);

        Assert.Empty(provision.Has);
        Assert.Contains("could not detect again", Complained, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_install_is_not_swallowed()
    {
        using var cancel = new CancellationTokenSource();
        var provision = new Provision(_say, [], Detected())
        {
            InContainer = () => false,
            Install = (_, ct) =>
            {
                cancel.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult((true, ""));
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provision.EnsureAsync([Dep("dotnet", "10")], cancel.Token));
    }

    // ---- HA-3189: what the next beat says about installing ----

    [Fact]
    public async Task A_failed_install_stays_reported_past_another_ids_success_until_its_own()
    {
        var provision = Make(installs: arg => arg == "dotnet@10.0.100"
            ? (false, "hatch: could not install dotnet 10.0.100 - no network\nmore")
            : (true, $"hatch: installed {arg}"));

        await provision.EnsureAsync([Dep("dotnet", "10.0.100"), Dep("node", "22")], default);

        Assert.Equal(["dotnet@10.0.100", "node@22"], _installs);
        Assert.Equal(("dotnet", "hatch: could not install dotnet 10.0.100 - no network"), provision.Installs.Answer());

        // A changed declaration is a new attempt, and this one works.
        await provision.EnsureAsync([Dep("dotnet", "10.0.200")], default);

        Assert.Equal(("dotnet", (string?)null), provision.Installs.Answer());
    }

    [Fact]
    public async Task An_install_that_throws_is_reported_and_one_never_attempted_is_not()
    {
        var provision = Make(installs: _ => throw new IOException("disk full"));

        await provision.EnsureAsync([Dep("docker")], default);
        Assert.Null(provision.Installs.Answer());

        await provision.EnsureAsync([Dep("dotnet", "10")], default);
        Assert.Equal(("dotnet", "hatch: could not install dotnet@10 - disk full"), provision.Installs.Answer());
    }

    [Fact]
    public async Task A_closure_already_fully_met_still_records_fine_so_a_restart_ends_a_stale_row()
    {
        var provision = Make(Detected(("dotnet", "10.0.103")));

        await provision.EnsureAsync([Dep("dotnet", "10")], default);

        Assert.Empty(_installs);
        Assert.Equal(("dotnet", (string?)null), provision.Installs.Answer());
    }

    // ---- HA-3191: a tool installed by hand, with no restart ----

    [Fact]
    public async Task A_standing_unmet_id_found_present_on_recheck_clears_with_no_install_attempt()
    {
        var present = Array.Empty<(string Id, string? Version)>();
        var provision = new Provision(_say, [], Detected())
        {
            InContainer = () => false,
            Install = (_, _) => throw new InvalidOperationException("docker has no recipe to install"),
            Redetect = _ =>
            {
                _detections++;
                return Task.FromResult(Detected(present));
            },
        };

        await provision.EnsureAsync([Dep("docker")], default);
        Assert.Equal(0, _detections);
        Assert.Null(provision.Installs.Answer());

        present = [("docker", "27.0.0")];
        await provision.RecheckAsync(default);

        Assert.Equal(1, _detections);
        Assert.Equal(("docker", (string?)null), provision.Installs.Answer());
        Assert.Equal(["docker@27.0.0"], provision.Has);
    }

    [Fact]
    public async Task Nothing_standing_means_recheck_never_redetects()
    {
        var provision = Make(Detected(("dotnet", "10.0.103")));

        await provision.EnsureAsync([Dep("dotnet", "10")], default);
        await provision.RecheckAsync(default);

        Assert.Equal(0, _detections);
    }

    [Fact]
    public async Task A_standing_unmet_id_still_absent_on_recheck_stays_standing()
    {
        var provision = Make();

        await provision.EnsureAsync([Dep("docker")], default);

        await provision.RecheckAsync(default);
        Assert.Equal(1, _detections);
        Assert.Null(provision.Installs.Answer());

        await provision.RecheckAsync(default);
        Assert.Equal(2, _detections);
    }
}
