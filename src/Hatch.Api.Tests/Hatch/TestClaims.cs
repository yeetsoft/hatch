using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The claim rule, for a test that only needs one to exist. Most of these
/// harnesses have nothing to say about leases and want the default TTL; the
/// ones that do say something take it as an argument.
/// </summary>
internal static class TestClaims
{
    /// <summary>The TTL every harness here uses unless it is testing expiry - five minutes, the shipped default.</summary>
    public const int Ttl = 300;

    /// <summary>The stall lapse window every harness here uses unless it is testing the lapse itself - five minutes, the shipped default.</summary>
    public const int StallLapseMinutes = 5;

    /// <summary>The stall resume window every harness here uses unless it is testing the resume itself - fifteen minutes, the shipped default.</summary>
    public const int StallResumeMinutes = 15;

    /// <summary>The stall resume limit every harness here uses unless it is testing the limit itself - three, the shipped default.</summary>
    public const int StallResumeLimit = 3;

    public static IssueClaims With(
        int ttlSeconds = Ttl, int stallLapseMinutes = StallLapseMinutes,
        int stallResumeMinutes = StallResumeMinutes, int stallResumeLimit = StallResumeLimit,
        int runnerPauseAfter = 3, int runnerPauseMinutes = 60, int humanWorkAskAfterRecusals = 3, int runnerPauseClaims = 20) =>
        new(Options.Create(new HatchOptions
        {
            ClaimTtlSeconds = ttlSeconds, StallLapseMinutes = stallLapseMinutes,
            StallResumeMinutes = stallResumeMinutes, StallResumeLimit = stallResumeLimit,
            RunnerPauseAfter = runnerPauseAfter, RunnerPauseMinutes = runnerPauseMinutes,
            HumanWorkAskAfterRecusals = humanWorkAskAfterRecusals, RunnerPauseClaims = runnerPauseClaims,
        }));

    /// <summary>
    /// A <see cref="Preemption"/> for a harness with nothing to say about it -
    /// <see cref="IssueClaimController"/> now takes one, and most call sites
    /// here are testing something else entirely. Built on <paramref name="db"/>
    /// itself rather than a connection of its own, the way DI hands a request
    /// the same scoped context for both.
    /// </summary>
    /// <summary>The done horizon every harness here uses unless it is testing the fold itself - 48 hours, the shipped default.</summary>
    public static DoneHorizon DoneHorizon(int hours = 48) =>
        new(Options.Create(new HatchOptions { DoneHorizonHours = hours }));

    /// <summary>The runner horizon rule at its shipped default, for a harness with nothing to say about it.</summary>
    public static Runners Runners() =>
        new(Options.Create(new HatchOptions()), Options.Create(new global::Hatch.Api.Services.Auth.AuthOptions()), new StubHatchRevision());

    public static Preemption Preemption(
        HatchContext db, TimeProvider time, IssueClaims? claims = null, IActorDirectory? actors = null,
        Runners? runners = null, IAuthService? keys = null)
    {
        var rule = claims ?? With();
        return new Preemption(
            db,
            new Dispatch(db, actors ?? new StubActorDirectory(), rule, time),
            rule,
            runners ?? Runners(),
            time,
            keys);
    }
}

/// <summary>
/// An <see cref="IRunnerBuilds"/> holding exactly the builds it is handed, with no disk and no hash - and a count
/// of how often it was asked, since a lookup is what hashes the real file.
/// </summary>
internal sealed class StubRunnerBuilds(params RunnerBuild[] builds) : IRunnerBuilds
{
    public int Lookups { get; private set; }

    public Task<IReadOnlyList<RunnerBuild>> ListAsync() => Task.FromResult<IReadOnlyList<RunnerBuild>>(builds);

    public Task<RunnerBuild?> FindAsync(string rid)
    {
        Lookups++;
        return Task.FromResult(builds.FirstOrDefault(b => b.Rid == rid));
    }
}

/// <summary>An <see cref="IHatchRevision"/> for a harness with nothing to say about build drift - unstamped, so every <see cref="RunnerBoardDrift"/> it computes reads <see cref="RunnerBoardDrift.Unknown"/>.</summary>
internal sealed class StubHatchRevision : IHatchRevision
{
    public string Revision => "dev";
    public int Sequence => 0;
    public DateTimeOffset? BuiltAt => null;
    public bool IsDevelopment => true;
}
