using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The board's choice of driver, read as one walk of named tests that keeps
/// the test each runner stopped at. The first test here is the one that
/// matters most: the walk elects exactly whom the election always did.
/// </summary>
public class DriverWalkTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private const string RemoteOne = "https://example.com/o/one";
    private const string RemoteTwo = "https://example.com/o/two";

    // ---- The election, unchanged ----

    [Fact]
    public async Task ElectionUnchanged_TheFourReadsAnswerWhatTheyAlwaysDid()
    {
        var rig = await Rig.NewAsync();
        var a = await rig.PersonAsync(PersonScopeMode.All);
        var b = await rig.PersonAsync(PersonScopeMode.Some);

        var p1 = await rig.ProjectAsync("ONE");
        var p2 = await rig.ProjectAsync("TWO", remotes: [RemoteOne]);
        var p3 = await rig.ProjectAsync("TRE", remotes: [RemoteTwo]);
        var p4 = await rig.ProjectAsync("FOR");
        await rig.ScopeAsync(b, p1);
        await rig.MemberAsync(p2, a, ProjectMemberRole.Owner);
        await rig.PassOverAsync(p1, "alpha");

        // The runners that are elected somewhere.
        await rig.BeatAsync("alpha", Now.AddDays(-10), owner: a, remotes: [RemoteOne]);
        await rig.BeatAsync("bravo", Now.AddDays(-5), owner: b);
        var golf = await rig.KeyAsync("golf", a);
        await rig.SessionAsync(golf, Now.AddDays(-3), remotes: [RemoteTwo], standing: false);
        await rig.SessionAsync(golf, Now.AddDays(-1));
        var kilo = await rig.KeyAsync("kilo", null);
        await rig.SessionAsync(kilo, Now.AddDays(-2));

        // The runners that are not elected anywhere, each for its own reason.
        await rig.BeatAsync("charlie", Now.AddDays(-9), owner: a, retired: true);
        await rig.BeatAsync("delta", Now.AddDays(-9), owner: a, kind: EfHatchRunner.OnceKind);
        await rig.BeatAsync("echo", Now.AddDays(-9), owner: a, agentDownUntil: Now.AddMinutes(5));
        await rig.BeatAsync("hotel", Now.AddDays(-9), owner: a, lastSeen: Now.AddHours(-3));
        await rig.BeatAsync("foxtrot", Now.AddDays(-20), owner: a);
        var foxtrot = await rig.KeyAsync("foxtrot", a);
        await rig.SessionAsync(foxtrot, Now.AddDays(-2), forge: RunnerForge.Fails);
        await rig.BeatAsync("juliet", Now.AddDays(-15), owner: a);
        var juliet = await rig.KeyAsync("juliet", a);
        await rig.SessionAsync(juliet, Now.AddDays(-2), forge: RunnerForge.Fails, agentDownUntil: Now.AddMinutes(5));
        var india = await rig.KeyAsync("india", a);
        await rig.SessionAsync(india, Now.AddDays(-2), endedAt: Now.AddMinutes(-1));

        await using var db = rig.Open();
        var runners = rig.Runners(wall: true);

        var drivers = await runners.DriversAsync(db, rig.Keys, Now, default);
        Assert.Equal(["alpha", "bravo", "golf", "kilo"], drivers.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([p2, p4], drivers["alpha"].Select(rig.IdOf).Order());
        Assert.Equal([p1], drivers["bravo"].Select(rig.IdOf));
        Assert.Equal([p3], drivers["golf"].Select(rig.IdOf));
        Assert.Empty(drivers["kilo"]);

        var roster = await runners.ProjectRosterAsync(db, rig.Keys, Now, default);
        Assert.Equal(["bravo", "kilo", "golf"], roster[p1].Select(r => r.Name));
        Assert.Equal(["alpha"], roster[p2].Select(r => r.Name));
        Assert.Equal(["golf"], roster[p3].Select(r => r.Name));
        Assert.Equal(["alpha", "kilo", "golf"], roster[p4].Select(r => r.Name));
        Assert.Equal(Now, roster[p1][0].LastSeenAt);

        var elected = await runners.ProjectDriversAsync(db, rig.Keys, Now, default);
        Assert.Equal(
            [(p1, "bravo"), (p2, "alpha"), (p3, "golf"), (p4, "alpha")],
            elected.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value.Name)));

        var eligible = await runners.EligibleNamesAsync(db, rig.Keys, Now, default);

        // Compared as sets: the old read answered in candidate order (beats, then
        // sessions) where the walk answers in election order, and both callers
        // only ask whether a name is in it. EligibleNames_AreInElectionOrder pins the order.
        Assert.Equal(["alpha", "bravo", "golf", "kilo"], eligible[p1].Order(StringComparer.Ordinal));
        Assert.Equal(["alpha"], eligible[p2]);
        Assert.Equal(["golf"], eligible[p3]);
        Assert.Equal(["alpha", "golf", "kilo"], eligible[p4].Order(StringComparer.Ordinal));
        Assert.Equal(4, eligible.Count);
    }

    [Fact]
    public async Task EligibleNames_AreInElectionOrder_OldestSurvivingRowFirst_ThenName()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("zulu", Now.AddDays(-9));
        await rig.BeatAsync("yankee", Now.AddDays(-9));
        await rig.BeatAsync("x-ray", Now.AddDays(-1));
        var whiskey = await rig.KeyAsync("whiskey", null);
        await rig.SessionAsync(whiskey, Now.AddDays(-4));

        await using var db = rig.Open();
        var names = await rig.Runners(wall: false).EligibleNamesAsync(db, rig.Keys, Now, default);

        Assert.Equal(["yankee", "zulu", "whiskey", "x-ray"], names[one]);
    }

    // ---- Each test, failing first: the ones before it passed, the ones after it are not reached ----

    [Fact]
    public async Task Heard_ABeatPastTheHorizon_FailsFirst()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-2), lastSeen: Now.AddHours(-3));

        var alpha = await rig.OneAsync("alpha", one);

        AssertStopsAt(alpha, DriverWalk.Heard, DriverWalk.NotHeard);
        Assert.Equal(Now.AddDays(-2), alpha.RunningSince);
        Assert.Equal(Now.AddHours(-3), alpha.LastHeardAt);
        Assert.False(alpha.Drives);
    }

    [Fact]
    public async Task Heard_AnEndedSession_IsARowThatWasNotHeard()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var key = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(key, Now.AddDays(-2), endedAt: Now.AddMinutes(-1));

        var alpha = await rig.OneAsync("alpha", one);

        AssertStopsAt(alpha, DriverWalk.Heard, DriverWalk.NotHeard);
        Assert.NotNull(alpha.LastHeardAt);
    }

    [Fact]
    public async Task Heard_AKeyThatNeverBeat_IsARunnerThatWasNeverHeard()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.KeyAsync("alpha", null);

        var alpha = await rig.OneAsync("alpha", one);

        AssertStopsAt(alpha, DriverWalk.Heard, DriverWalk.NeverHeard);
        Assert.Null(alpha.LastHeardAt);
        Assert.Null(alpha.RunningSince);

        await using var db = rig.Open();
        Assert.False((await rig.Runners(wall: true).DriversAsync(db, rig.Keys, Now, default)).ContainsKey("alpha"));
    }

    [Fact]
    public async Task Loop_ARetiredBeat_AndAOnceRunner_FailBothButForDifferentCauses()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-2), retired: true);
        await rig.BeatAsync("bravo", Now.AddDays(-2), kind: EfHatchRunner.OnceKind);

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.Loop, DriverWalk.Retired);
        AssertStopsAt(await rig.OneAsync("bravo", one), DriverWalk.Loop, DriverWalk.NotLoop);
    }

    [Fact]
    public async Task Agent_APausedAgent_IsNotElected()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-2), agentDownUntil: Now.AddMinutes(5));
        await rig.BeatAsync("bravo", Now.AddDays(-2), agentDownUntil: Now);

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.Agent, DriverWalk.AgentDown);
        Assert.True((await rig.OneAsync("bravo", one)).Drives);
    }

    [Fact]
    public async Task Forge_OneFailingSession_KnocksOutTheNameThoughItsBeatIsFine_EvenWithItsAgentDown()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-5));
        var key = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(key, Now.AddDays(-1), forge: RunnerForge.Fails, agentDownUntil: Now.AddMinutes(5));

        var alpha = await rig.OneAsync("alpha", one);

        AssertStopsAt(alpha, DriverWalk.Forge, DriverWalk.ForgeFails);
        Assert.Equal(Now.AddDays(-5), alpha.RunningSince);
    }

    [Fact]
    public async Task Forge_AFailingSessionThatEnded_OrASaysItWorks_IsNoObjection()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-5));
        var ended = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(ended, Now.AddDays(-1), forge: RunnerForge.Fails, endedAt: Now.AddMinutes(-1));
        await rig.BeatAsync("bravo", Now.AddDays(-4));
        var works = await rig.KeyAsync("bravo", null);
        await rig.SessionAsync(works, Now.AddDays(-1), forge: RunnerForge.Works);

        Assert.True((await rig.OneAsync("alpha", one)).Drives);
        Assert.False((await rig.OneAsync("bravo", one)).Drives);
        Assert.Null((await rig.OneAsync("bravo", one)).FailedTest);
    }

    [Fact]
    public async Task Checkout_ARunnerHoldingNoneOfTheBoundRepositories_FailsWithTheCountBound()
    {
        var rig = await Rig.NewAsync();
        var two = await rig.ProjectAsync("TWO", remotes: [RemoteOne, RemoteTwo]);
        var none = await rig.ProjectAsync("NON");
        await rig.BeatAsync("alpha", Now.AddDays(-2), remotes: ["https://example.com/o/other"]);
        await rig.BeatAsync("bravo", Now.AddDays(-2), standing: false);

        var alpha = await rig.OneAsync("alpha", two);
        AssertStopsAt(alpha, DriverWalk.Checkout, DriverWalk.NoCheckout);
        Assert.Equal(2, alpha.Bound);

        var bravo = await rig.OneAsync("bravo", none);
        AssertStopsAt(bravo, DriverWalk.Checkout, DriverWalk.NoCheckout);
        Assert.Equal(0, bravo.Bound);
    }

    [Fact]
    public async Task Merge_AnOwnerScopedOutOfTheProject_FailsSees()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var other = await rig.ProjectAsync("OTH");
        var person = await rig.PersonAsync(PersonScopeMode.Some);
        await rig.ScopeAsync(person, other);
        await rig.BeatAsync("alpha", Now.AddDays(-2), owner: person);

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.Merge, DriverWalk.Sees);
        Assert.True((await rig.OneAsync("alpha", other)).Drives);
    }

    [Fact]
    public async Task Merge_ARunnerForSomebodyWhoDoesNotOwnTheProject_FailsOwns_AnAdminToo()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var owner = await rig.PersonAsync(PersonScopeMode.All);
        var approver = await rig.PersonAsync(PersonScopeMode.All);
        var admin = await rig.PersonAsync(PersonScopeMode.All);
        await rig.MemberAsync(one, owner, ProjectMemberRole.Owner);
        await rig.MemberAsync(one, approver, ProjectMemberRole.Approver);
        await rig.BeatAsync("alpha", Now.AddDays(-5), owner: owner);
        await rig.BeatAsync("bravo", Now.AddDays(-4), owner: approver);
        await rig.BeatAsync("charlie", Now.AddDays(-3), owner: admin);
        await rig.BeatAsync("delta", Now.AddDays(-2), owner: null);

        Assert.True((await rig.OneAsync("alpha", one)).Drives);
        Assert.Null((await rig.OneAsync("bravo", one)).FailedTest);
        AssertStopsAt(await rig.OneAsync("charlie", one), DriverWalk.Merge, DriverWalk.Owns);
        AssertStopsAt(await rig.OneAsync("delta", one), DriverWalk.Merge, DriverWalk.Owns);
    }

    [Fact]
    public async Task Merge_AKeyOwnedByNobody_FailsOwnsOnAnOwnedProject_ThroughItsSession()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var owner = await rig.PersonAsync(PersonScopeMode.All);
        await rig.MemberAsync(one, owner, ProjectMemberRole.Owner);
        var key = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(key, Now.AddDays(-2));

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.Merge, DriverWalk.Owns);
    }

    [Fact]
    public async Task Merge_WithTheWallDown_NeitherSeesNorOwnsIsAsked()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var person = await rig.PersonAsync(PersonScopeMode.None);
        var owner = await rig.PersonAsync(PersonScopeMode.All);
        await rig.MemberAsync(one, owner, ProjectMemberRole.Owner);
        await rig.BeatAsync("alpha", Now.AddDays(-2), owner: person);
        await rig.BeatAsync("bravo", Now.AddDays(-1), owner: null);

        var wallDown = await rig.OneAsync("alpha", one, wall: false);
        Assert.True(wallDown.Drives);
        Assert.Null((await rig.OneAsync("bravo", one, wall: false)).FailedTest);
        AssertStopsAt(await rig.OneAsync("alpha", one, wall: true), DriverWalk.Merge, DriverWalk.Sees);
    }

    // ---- Several rows under one name ----

    [Fact]
    public async Task TwoSessionsUnderOneName_AreOneRunner_ElectedOnTheOlderOneThatHoldsTheCheckout()
    {
        var rig = await Rig.NewAsync();
        var two = await rig.ProjectAsync("TWO", remotes: [RemoteTwo]);
        var one = await rig.ProjectAsync("ONE");
        var key = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(key, Now.AddDays(-3), remotes: [RemoteTwo], standing: false, lastSeen: Now.AddSeconds(-30));
        await rig.SessionAsync(key, Now.AddDays(-1));
        await rig.BeatAsync("bravo", Now.AddDays(-2));

        await using var db = rig.Open();
        var runners = rig.Runners(wall: true);

        var onTwo = await rig.OneAsync("alpha", two);
        Assert.True(onTwo.Drives);
        Assert.Equal(Now.AddDays(-3), onTwo.RunningSince);

        // On the project that binds nothing only the newer session stands.
        var onOne = await rig.OneAsync("alpha", one);
        Assert.Equal(Now.AddDays(-1), onOne.RunningSince);

        var roster = await runners.ProjectRosterAsync(db, rig.Keys, Now, default);
        Assert.Equal([("alpha", Now.AddSeconds(-30))], roster[two]);
        Assert.Equal(["bravo", "alpha"], roster[one].Select(r => r.Name));
        Assert.Equal(["alpha", "bravo"], (await runners.DriversAsync(db, rig.Keys, Now, default)).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ABeatAndASessionWithDifferentCheckouts_AreEachJudgedOnTheirOwn()
    {
        var rig = await Rig.NewAsync();
        var two = await rig.ProjectAsync("TWO", remotes: [RemoteTwo]);
        await rig.BeatAsync("alpha", Now.AddDays(-10), remotes: [RemoteOne], standing: false);
        var key = await rig.KeyAsync("alpha", null);
        await rig.SessionAsync(key, Now.AddDays(-2), remotes: [RemoteTwo], standing: false);
        await rig.BeatAsync("bravo", Now.AddDays(-5), remotes: [RemoteTwo], standing: false);

        var alpha = await rig.OneAsync("alpha", two);
        Assert.Null(alpha.FailedTest);

        // The beat, the older row, holds no checkout of TWO: the session's age is what counts.
        Assert.Equal(Now.AddDays(-2), alpha.RunningSince);
        Assert.False(alpha.Drives);
        Assert.True((await rig.OneAsync("bravo", two)).Drives);
    }

    // ---- Passed over ----

    [Fact]
    public async Task PassedOver_StandsAsideWhileAnotherCouldDrive_AndTheDriverLeadsTheList()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.BeatAsync("bravo", Now.AddDays(-1));
        await rig.PassOverAsync(one, "alpha");

        await using var db = rig.Open();
        var election = (await rig.Runners(wall: true).ElectionAsync(db, rig.Keys, Now, default))[one];

        Assert.Equal(["bravo", "alpha"], election.Select(r => r.Name));
        Assert.True(election[0].Drives);
        AssertStopsAt(election[1], DriverWalk.PassedOver, DriverWalk.TrainStalled);
        Assert.False(election[1].Drives);

        // Eligible still: it is passed over on this project only.
        Assert.Equal(["alpha", "bravo"], (await rig.Runners(wall: true).EligibleNamesAsync(db, rig.Keys, Now, default))[one]);
    }

    [Fact]
    public async Task PassedOver_WithNobodyElseAbleToDrive_PassesAndDrives()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.BeatAsync("bravo", Now.AddDays(-1), retired: true);
        await rig.BeatAsync("charlie", Now.AddDays(-1), lastSeen: Now.AddHours(-3));
        await rig.PassOverAsync(one, "alpha");

        var alpha = await rig.OneAsync("alpha", one);

        Assert.True(alpha.Drives);
        Assert.Null(alpha.FailedTest);
        Assert.All(alpha.Tests, t => Assert.Equal(WalkResult.Passed, t.Result));
    }

    // ---- Rate limited ----

    private static async Task<EfApiKey> LoopAsync(Rig rig, string name, DateTimeOffset startedAt, DateTimeOffset? limitedUntil = null)
    {
        var key = await rig.KeyAsync(name, null);
        await rig.SessionAsync(
            key, startedAt,
            forge: limitedUntil is null ? RunnerForge.Works : RunnerForge.Limited, forgeUntil: limitedUntil);
        return key;
    }

    [Fact]
    public async Task Limited_IsPassedOverWhileAnotherRunnerIsNot_AndTheOtherDrives()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-9), limitedUntil: Now.AddMinutes(40));
        await LoopAsync(rig, "bravo", Now.AddDays(-1));

        await using var db = rig.Open();
        var election = (await rig.Runners(wall: true).ElectionAsync(db, rig.Keys, Now, default))[one];

        Assert.Equal(["bravo", "alpha"], election.Select(r => r.Name));
        Assert.True(election[0].Drives);
        AssertStopsAt(election[1], DriverWalk.PassedOver, DriverWalk.ForgeLimited);
        Assert.Equal(Now.AddMinutes(40), election[1].LimitedUntil);
        Assert.Null(election[0].LimitedUntil);

        // Eligible still: a limit is not a failure of any test.
        Assert.Equal(["alpha", "bravo"], (await rig.Runners(wall: true).EligibleNamesAsync(db, rig.Keys, Now, default))[one]);
    }

    [Fact]
    public async Task Limited_WithNobodyElseAbleToDrive_StillDrives()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-9), limitedUntil: Now.AddMinutes(40));
        await LoopAsync(rig, "bravo", Now.AddDays(-1), limitedUntil: Now.AddMinutes(10));

        var alpha = await rig.OneAsync("alpha", one);

        Assert.True(alpha.Drives);
        Assert.Null(alpha.FailedTest);
        Assert.Equal(Now.AddMinutes(40), alpha.LimitedUntil);
        Assert.False((await rig.OneAsync("bravo", one)).Drives);
    }

    [Fact]
    public async Task Limited_OnceItsTimeIsPast_DrivesAgain()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-9), limitedUntil: Now.AddMinutes(-1));
        await LoopAsync(rig, "bravo", Now.AddDays(-1));

        var alpha = await rig.OneAsync("alpha", one);

        Assert.True(alpha.Drives);
        Assert.Null(alpha.LimitedUntil);
    }

    [Fact]
    public async Task Limited_BesideAStalledRunner_TheStalledOneDrives()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-1));
        await LoopAsync(rig, "bravo", Now.AddDays(-9), limitedUntil: Now.AddMinutes(40));
        await rig.PassOverAsync(one, "alpha");

        Assert.True((await rig.OneAsync("alpha", one)).Drives);
        AssertStopsAt(await rig.OneAsync("bravo", one), DriverWalk.PassedOver, DriverWalk.ForgeLimited);
    }

    [Fact]
    public async Task Limited_AndStalled_GivesWayToARunnerThatIsNeither()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-9), limitedUntil: Now.AddMinutes(40));
        await LoopAsync(rig, "bravo", Now.AddDays(-1));
        await rig.PassOverAsync(one, "alpha");

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.PassedOver, DriverWalk.ForgeLimited);
        Assert.True((await rig.OneAsync("bravo", one)).Drives);
    }

    [Fact]
    public async Task Limited_AndStalled_WithTheOtherLimitedToo_ReadsAsAStall()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await LoopAsync(rig, "alpha", Now.AddDays(-9), limitedUntil: Now.AddMinutes(40));
        await LoopAsync(rig, "bravo", Now.AddDays(-1), limitedUntil: Now.AddMinutes(10));
        await rig.PassOverAsync(one, "alpha");

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.PassedOver, DriverWalk.TrainStalled);
        Assert.True((await rig.OneAsync("bravo", one)).Drives);
    }

    // ---- Set aside ----

    [Fact]
    public async Task SetAside_StopsAtItsOwnTest_AndTheNextRunnerDrives()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.BeatAsync("bravo", Now.AddDays(-1));
        await rig.AsideAsync(one, "alpha");

        await using var db = rig.Open();
        var runners = rig.Runners(wall: true);
        var election = (await runners.ElectionAsync(db, rig.Keys, Now, default))[one];

        Assert.Equal(["bravo", "alpha"], election.Select(r => r.Name));
        Assert.True(election[0].Drives);
        AssertStopsAt(election[1], DriverWalk.SetAside, DriverWalk.SetAside);
        Assert.False(election[1].Drives);

        // Not eligible, so neither the roster nor the eligible names count it.
        Assert.Equal(["bravo"], (await runners.EligibleNamesAsync(db, rig.Keys, Now, default))[one]);
        Assert.Equal(["bravo"], (await runners.ProjectRosterAsync(db, rig.Keys, Now, default))[one].Select(r => r.Name));
    }

    [Fact]
    public async Task SetAside_WithNobodyElseAbleToDrive_LeavesTheProjectWithNoDriver_EvenWhenItWasPassedOver()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.BeatAsync("bravo", Now.AddDays(-1), retired: true);
        await rig.PassOverAsync(one, "alpha");
        await rig.AsideAsync(one, "alpha");

        await using var db = rig.Open();
        var runners = rig.Runners(wall: true);

        Assert.False((await rig.OneAsync("alpha", one)).Drives);
        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.SetAside, DriverWalk.SetAside);
        Assert.Empty((await runners.ProjectRosterAsync(db, rig.Keys, Now, default)).GetValueOrDefault(one) ?? []);
        Assert.DoesNotContain(one, (await runners.EligibleNamesAsync(db, rig.Keys, Now, default)).Keys);
        Assert.Empty((await runners.ProjectDriversAsync(db, rig.Keys, Now, default)).Keys.Where(k => k == one));
    }

    [Fact]
    public async Task SetAside_IsOnOneProjectOnly_TheRunnerStillDrivesTheOthers()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var two = await rig.ProjectAsync("TWO");
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.AsideAsync(one, "alpha");

        Assert.False((await rig.OneAsync("alpha", one)).Drives);
        Assert.True((await rig.OneAsync("alpha", two)).Drives);

        await using var db = rig.Open();
        var drivers = await rig.Runners(wall: true).DriversAsync(db, rig.Keys, Now, default);
        Assert.Equal([two], drivers["alpha"].Select(rig.IdOf));
    }

    [Fact]
    public async Task SetAside_ARunnerThatFailsAnEarlierTest_KeepsThatTestsCause()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        await rig.BeatAsync("alpha", Now.AddDays(-9), retired: true);
        await rig.AsideAsync(one, "alpha");

        AssertStopsAt(await rig.OneAsync("alpha", one), DriverWalk.Loop, DriverWalk.Retired);
    }

    [Fact]
    public async Task EveryRunnerOnEveryProject_HasOneResultForEachTest_InOrder()
    {
        var rig = await Rig.NewAsync();
        var one = await rig.ProjectAsync("ONE");
        var two = await rig.ProjectAsync("TWO", remotes: [RemoteOne]);
        await rig.BeatAsync("alpha", Now.AddDays(-9));
        await rig.KeyAsync("bravo", null);

        await using var db = rig.Open();
        var election = await rig.Runners(wall: true).ElectionAsync(db, rig.Keys, Now, default);

        Assert.Equal([one, two], election.Keys.Order());
        foreach (var runners in election.Values)
        {
            Assert.Equal(["alpha", "bravo"], runners.Select(r => r.Name));
            Assert.All(runners, r => Assert.Equal(
                ["heard", "loop", "agent", "forge", "checkout", "merge", "set-aside", "passed-over"], r.Tests.Select(t => t.Id)));
        }

        Assert.True(election[one][0].Drives);
        AssertStopsAt(election[two][0], DriverWalk.Checkout, DriverWalk.NoCheckout);
    }

    private static void AssertStopsAt(ElectedRunner runner, string failed, string cause)
    {
        Assert.Equal(failed, runner.FailedTest);
        Assert.Equal(cause, runner.Cause);

        var at = DriverWalk.TestIds.ToList().IndexOf(failed);
        Assert.Equal(
            DriverWalk.TestIds.Select((_, i) => i < at ? WalkResult.Passed : i == at ? WalkResult.Failed : WalkResult.NotReached),
            runner.Tests.Select(t => t.Result));
    }

    // ---- Rig ----

    private sealed class Rig
    {
        public required DbContextOptions<HatchContext> Options { get; init; }

        private readonly Dictionary<string, int> ids = [];
        private readonly StubHatchRevision revision = new();

        public IAuthService Keys { get; } = new AuthService(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
            Microsoft.Extensions.Options.Options.Create(new AuthOptions()), new FakeTimeProvider(Now), NullLogger<AuthService>.Instance);

        public static Task<Rig> NewAsync() => Task.FromResult(new Rig
        {
            Options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        });

        public HatchContext Open() => new(Options);

        public Runners Runners(bool wall) =>
            new(Microsoft.Extensions.Options.Options.Create(new HatchOptions()),
                Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = wall }), revision);

        /// <summary>The id of the project a driver list names by key.</summary>
        public int IdOf(string projectKey) => ids[projectKey];

        /// <summary>One runner's record on one project, from the whole election.</summary>
        public async Task<ElectedRunner> OneAsync(string name, int project, bool wall = true)
        {
            await using var db = Open();
            var election = await Runners(wall).ElectionAsync(db, Keys, Now, default);
            return election[project].Single(r => r.Name == name);
        }

        public async Task<int> ProjectAsync(string key, string[]? remotes = null)
        {
            await using var db = Open();
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            foreach (var remote in remotes ?? [])
                project.Repositories.Add(new EfHatchProjectRepository
                {
                    Remote = remote, Canonical = RemoteIdentity.Canonical(remote).Canonical!, CreatedAt = Now,
                });
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            ids[key] = project.Id;
            return project.Id;
        }

        public async Task<Guid> PersonAsync(string mode)
        {
            await using var db = Open();
            var id = Guid.NewGuid();
            db.PersonScopes.Add(new EfHatchPersonScope { PersonId = id, Mode = mode, UpdatedBy = "test", UpdatedAt = Now });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task ScopeAsync(Guid person, params int[] projects)
        {
            await using var db = Open();
            db.PersonScopeProjects.AddRange(projects.Select(p => new EfHatchPersonScopeProject { PersonId = person, ProjectId = p }));
            await db.SaveChangesAsync();
        }

        public async Task MemberAsync(int project, Guid person, string role)
        {
            await using var db = Open();
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project, PersonId = person, Role = role, CreatedAt = Now });
            await db.SaveChangesAsync();
        }

        public async Task PassOverAsync(int project, string driver)
        {
            await using var db = Open();
            (await db.Projects.SingleAsync(p => p.Id == project)).TrainStalledDriver = driver;
            await db.SaveChangesAsync();
        }

        public async Task AsideAsync(int project, string runner)
        {
            await using var db = Open();
            db.ProjectRunnerAsides.Add(new EfHatchProjectRunnerAside { ProjectId = project, Runner = runner, SetBy = "Ada", SetAt = Now.AddHours(-1) });
            await db.SaveChangesAsync();
        }

        public async Task<EfApiKey> KeyAsync(string name, Guid? owner) =>
            (await Keys.CreateApiKeyAsync(name, owner, default))!.Key;

        public async Task BeatAsync(
            string name, DateTimeOffset firstSeen, Guid? owner = null, string[]? remotes = null, bool standing = true,
            bool retired = false, string kind = EfHatchRunner.LoopKind, DateTimeOffset? agentDownUntil = null,
            DateTimeOffset? lastSeen = null)
        {
            await using var db = Open();
            db.LegacyRunners.Add(new EfHatchRunner
            {
                Name = name,
                Kind = kind,
                FirstSeenAt = firstSeen,
                LastSeenAt = lastSeen ?? Now,
                State = EfHatchRunner.Running,
                Standing = standing,
                Remotes = remotes is null ? null : string.Join('\n', remotes),
                ForPersonId = owner,
                RetiredAt = retired ? Now : null,
                AgentDownUntil = agentDownUntil,
            });
            await db.SaveChangesAsync();
        }

        public async Task SessionAsync(
            EfApiKey key, DateTimeOffset startedAt, string[]? remotes = null, bool standing = true, string? forge = null,
            DateTimeOffset? agentDownUntil = null, DateTimeOffset? endedAt = null, DateTimeOffset? lastSeen = null,
            string kind = EfHatchRunner.LoopKind, DateTimeOffset? forgeUntil = null)
        {
            await using var db = Open();
            db.RunnerSessions.Add(new EfHatchRunnerSession
            {
                ApiKeyId = key.Id,
                Kind = kind,
                State = EfHatchRunner.Running,
                StartedAt = startedAt,
                LastSeenAt = lastSeen ?? Now,
                EndedAt = endedAt,
                Standing = standing,
                Remotes = remotes is null ? null : string.Join('\n', remotes),
                Forge = forge,
                ForgeUntil = forgeUntil,
                AgentDownUntil = agentDownUntil,
            });
            await db.SaveChangesAsync();
        }
    }
}
