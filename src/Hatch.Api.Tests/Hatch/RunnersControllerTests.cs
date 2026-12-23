using System.Net;
using System.Text.Json;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Models.Auth;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The runners: what a heartbeat writes and what it must never overwrite, what
/// the read says about a runner that has stopped answering, and the one
/// property the control surface rests on - that an agent cannot raise its own
/// bounds.
/// </summary>
public class RunnersControllerTests
{
    private const string Runner = "here:/checkouts/one";

    // ---- Saying hello ----

    [Fact]
    public async Task AHeartbeat_PutsTheRunnerOnTheBoard()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Line: "reading the board"));

        var runner = Assert.Single(await h.ListAsync());
        Assert.Equal(Runner, runner.Name);
        Assert.Equal("loop", runner.Kind);
        Assert.Equal("running", runner.State);
        Assert.Equal("reading the board", runner.Line);
        Assert.Equal(Now, runner.FirstSeenAt);
        Assert.Equal(Now, runner.LastSeenAt);
        Assert.Null(runner.ClaimKey);
    }

    [Fact]
    public async Task TheHeartbeatAnswer_NamesWhoTheRunnerWorksFor()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal("Nathan", instruction.For);
    }

    [SkippableFact]
    public async Task AKeyWithNoOwner_FallsBackToTheKeysOwnName()
    {
        var h = await NewAsync(program: true, connectionString: await ConnectAsync());

        // The stub key is called "hatch", and nobody has set it an owner - the
        // directory's principal is null, the same as an admin never having
        // visited the API Keys page. A key-bearing beat lands as a session now
        // (HA-2166), which is why this needs a real Postgres.
        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal("hatch", instruction.For);
    }

    [Fact]
    public async Task ASecondHeartbeat_MovesTheClockAndNotTheFirstSighting()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        h.Time.Advance(TimeSpan.FromMinutes(4));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var runner = Assert.Single(await h.ListAsync());
        Assert.Equal(Now, runner.FirstSeenAt);
        Assert.Equal(Now.AddMinutes(4), runner.LastSeenAt);
    }

    [Fact]
    public async Task AnEscapedName_IsTheNameTheRunnerCallsItself()
    {
        var h = await NewAsync();

        // Kestrel leaves %2F encoded in the path on purpose, so a runner whose
        // name is a path arrives here still carrying them.
        await h.BeatAsync("here:%2Fcheckouts%2Fone", new RunnerHeartbeatRequest(Kind: "loop"));

        var runner = Assert.Single(await h.ListAsync());
        Assert.Equal(Runner, runner.Name);
    }

    [Fact]
    public async Task ANamelessRunner_IsRefused()
    {
        var h = await NewAsync();

        var refusal = await h.Runners.Heartbeat("   ", new RunnerHeartbeatRequest(), default);

        Assert.Contains("a runner names itself", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWideLine_IsTruncatedRatherThanEndingTheNight()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: new string('x', 900)));

        var runner = Assert.Single(await h.ListAsync());
        Assert.Equal(EfHatchRunner.MaxLineLength, runner.Line!.Length);
    }

    [Fact]
    public async Task AnEmptyLine_ClearsItAndAnAbsentOneLeavesItAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: "waiting"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal("waiting", (await h.OneAsync()).Line);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: ""));
        Assert.Null((await h.OneAsync()).Line);
    }

    // ---- What it serves ----

    [Fact]
    public async Task AFirstHeartbeatNamingRemotes_StoresTheCanonicalForm()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: ["git@example.com:owner/repo.git"]));

        var runner = await h.OneAsync();
        Assert.Equal(["example.com/owner/repo"], runner.Repositories);
    }

    [Fact]
    public async Task ALaterHeartbeat_OverwritesTheRepositoriesAPriorOneReported()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: ["git@example.com:owner/repo.git"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: ["git@example.com:owner/other.git"]));

        Assert.Equal(["example.com/owner/other"], (await h.OneAsync()).Repositories);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: []));
        Assert.Empty((await h.OneAsync()).Repositories);
    }

    [Fact]
    public async Task ABeatWithNoRemotes_LeavesAPreviouslyReportedRowUntouched()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: ["git@example.com:owner/repo.git"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Equal(["example.com/owner/repo"], (await h.OneAsync()).Repositories);
    }

    [Fact]
    public async Task AnInvalidRemote_CanonicalisesToNullAndIsDroppedRatherThanRefusingTheHeartbeat()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Remotes: ["not a url"]));

        Assert.Empty((await h.OneAsync()).Repositories);
    }

    [Fact]
    public async Task Clones_IsSeededOverwrittenAndLeftAloneTheSameWayRemotesIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Clones: true));
        Assert.True((await h.OneAsync()).Clones);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Clones: false));
        Assert.False((await h.OneAsync()).Clones);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.False((await h.OneAsync()).Clones);
    }

    /// <summary>Whether this runner was started with do-my-work or --mine, on the same terms Clones is.</summary>
    [Fact]
    public async Task Mine_IsSeededOverwrittenAndLeftAloneTheSameWayCloneIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Mine: true));
        Assert.True((await h.OneAsync()).Mine);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Mine: false));
        Assert.False((await h.OneAsync()).Mine);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.False((await h.OneAsync()).Mine);
    }

    [Fact]
    public async Task Standing_IsSeededOverwrittenAndLeftAloneTheSameWayMineIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Standing: true));
        Assert.True((await h.OneAsync()).Standing);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Standing: false));
        Assert.False((await h.OneAsync()).Standing);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.False((await h.OneAsync()).Standing);
    }

    // ---- Models ----

    [Fact]
    public async Task AFirstHeartbeatNamingModels_StoresThemInTheOrderGiven()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: ["haiku", "sonnet"]));

        Assert.Equal(["haiku", "sonnet"], (await h.OneAsync()).Models);
    }

    [Fact]
    public async Task ALaterHeartbeat_OverwritesTheModelsAPriorOneReported()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: ["haiku", "sonnet"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: ["opus"]));

        Assert.Equal(["opus"], (await h.OneAsync()).Models);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: []));
        Assert.Empty((await h.OneAsync()).Models);
    }

    [Fact]
    public async Task ABeatWithNoModels_LeavesAPreviouslyReportedRowUntouched()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: ["haiku", "sonnet"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Equal(["haiku", "sonnet"], (await h.OneAsync()).Models);
    }

    [Fact]
    public async Task ARowThatNeverReportedModels_ReadsThemEmpty()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Empty((await h.OneAsync()).Models);
    }

    [Fact]
    public async Task AModelOfAnotherAgent_IsRefusedBeforeAnythingOnTheRowChanges()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Agent: "claude", Models: ["haiku"]));
        var seenAt = (await h.RowAsync()).LastSeenAt;
        h.Time.Advance(TimeSpan.FromSeconds(10));

        // Not BeatAsync: it throws on anything but a value, and this refusal
        // is the assertion.
        var refusal = await h.Runners.Heartbeat(
            Runner, new RunnerHeartbeatRequest(Agent: "claude", Models: ["gpt-6-luna"]), default);

        var owner = ModelFamilies.Default.AgentOf("gpt-6-luna");
        Assert.Contains(
            $"\"gpt-6-luna\" is a {owner} model - this runner's agent is claude",
            Reason(refusal.Result), StringComparison.Ordinal);
        var row = await h.RowAsync();
        Assert.Equal("haiku", row.Models);
        Assert.Equal(seenAt, row.LastSeenAt);
    }

    [Fact]
    public async Task AModelThatIsNoKnownAliasOrId_IsRefusedWithTheRulesSentenceAndLeavesTheRowAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Models: ["haiku"]));

        var refusal = await h.Runners.Heartbeat(Runner, new RunnerHeartbeatRequest(Models: ["nonsense"]), default);

        Assert.Equal(ModelFamilies.Default.Refusal("nonsense"), Reason(refusal.Result));
        Assert.Equal("haiku", (await h.RowAsync()).Models);
    }

    [Fact]
    public async Task ARefusedFirstBeat_CreatesNoRow()
    {
        var h = await NewAsync();

        var refusal = await h.Runners.Heartbeat(Runner, new RunnerHeartbeatRequest(Models: ["nonsense"]), default);

        Assert.Equal(ModelFamilies.Default.Refusal("nonsense"), Reason(refusal.Result));
        Assert.Empty(await h.Db.LegacyRunners.ToListAsync());
    }

    // ---- Has ----

    [Fact]
    public async Task AFirstHeartbeatNamingDependencies_StoresThemInTheOrderGiven()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["dotnet@10.0.100", "node@22.11.0"]));

        Assert.Equal(["dotnet@10.0.100", "node@22.11.0"], (await h.OneAsync()).Has);
    }

    [Fact]
    public async Task ALaterHeartbeat_OverwritesTheDependenciesAPriorOneReported()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["dotnet@10.0.100", "node@22.11.0"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["make"]));

        Assert.Equal(["make"], (await h.OneAsync()).Has);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: []));
        Assert.Empty((await h.OneAsync()).Has);
    }

    [Fact]
    public async Task ABeatWithNoHas_LeavesAPreviouslyReportedRowUntouched()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["dotnet@10.0.100", "node@22.11.0"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Equal(["dotnet@10.0.100", "node@22.11.0"], (await h.OneAsync()).Has);
    }

    [Fact]
    public async Task ARowThatNeverReportedHas_ReadsThemEmpty()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Empty((await h.OneAsync()).Has);
    }

    [Fact]
    public async Task ADependencyInAnyCase_IsStoredLowercased()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["Dotnet@10.0.100"]));

        Assert.Equal(["dotnet@10.0.100"], (await h.OneAsync()).Has);
        Assert.Equal("dotnet@10.0.100", (await h.RowAsync()).Has);
    }

    [Theory]
    [InlineData("cobol")]
    [InlineData("dotnet@x")]
    public async Task ABadDependency_IsRefusedWithTheRulesSentenceAndLeavesTheRowAlone(string entry)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Has: ["make"]));
        var seenAt = (await h.RowAsync()).LastSeenAt;
        h.Time.Advance(TimeSpan.FromSeconds(10));

        // Not BeatAsync: it throws on anything but a value, and this refusal
        // is the assertion.
        var refusal = await h.Runners.Heartbeat(Runner, new RunnerHeartbeatRequest(Has: [entry]), default);

        var sentence = DependencySet.Normalise([entry], out _);
        Assert.NotNull(sentence);
        Assert.Equal(sentence, Reason(refusal.Result));
        var row = await h.RowAsync();
        Assert.Equal("make", row.Has);
        Assert.Equal(seenAt, row.LastSeenAt);
    }

    [Fact]
    public async Task ARefusedFirstBeatNamingDependencies_CreatesNoRow()
    {
        var h = await NewAsync();

        var refusal = await h.Runners.Heartbeat(Runner, new RunnerHeartbeatRequest(Has: ["cobol"]), default);

        Assert.Equal(DependencySet.Normalise(["cobol"], out _), Reason(refusal.Result));
        Assert.Empty(await h.Db.LegacyRunners.ToListAsync());
    }

    // ---- Image ----

    [Fact]
    public async Task AFirstHeartbeatNamingAnImage_StoresAndProjectsIt()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Image: "ghcr.io/o/r/hatch-runner:abc123"));

        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", (await h.OneAsync()).Image);
        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", (await h.RowAsync()).Image);
    }

    [Fact]
    public async Task ABeatWithNoImage_LeavesAPreviouslyReportedRowUntouched()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Image: "ghcr.io/o/r/hatch-runner:abc123"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", (await h.OneAsync()).Image);
    }

    [Fact]
    public async Task ARowThatNeverReportedAnImage_ReadsItNull()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Null((await h.OneAsync()).Image);
    }

    [Fact]
    public async Task AFreshLoopBeatNamingNoImage_ClearsAPreviouslyReportedOne()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Image: "ghcr.io/o/r/hatch-runner:abc123"));

        // A restart onto the generic image: the new process never heard of
        // the old one's reference, and the fresh beat must not keep it.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true));

        Assert.Null((await h.OneAsync()).Image);
    }

    [Fact]
    public async Task ALaterLoopBeatWithNoFreshAndNoImage_LeavesThePriorOneAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Image: "ghcr.io/o/r/hatch-runner:abc123"));

        // A supervisor restart carries night state forward and is never
        // marked Fresh - it must not look like a start onto the generic image.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", (await h.OneAsync()).Image);
    }

    [Fact]
    public async Task Image_PastItsLimit_IsTruncatedNotRefused()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Image: new string('i', EfHatchRunner.MaxImageLength + 20)));

        Assert.Equal(new string('i', EfHatchRunner.MaxImageLength), (await h.OneAsync()).Image);
    }

    // ---- Accelerator ----

    [Fact]
    public async Task AFreshBeatNamingTheAccelerator_StoresItOnTheRowAndProjectsItUnchanged()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));

        var row = await h.RowAsync();
        Assert.Equal(25_769_803_776L, row.AcceleratorMemoryBytes);
        Assert.Equal(2, row.AcceleratorDeviceCount);
        Assert.Equal("cuda", row.AcceleratorBackend);

        var runner = await h.OneAsync();
        Assert.Equal(25_769_803_776L, runner.AcceleratorMemoryBytes);
        Assert.Equal(2, runner.AcceleratorDeviceCount);
        Assert.Equal("cuda", runner.AcceleratorBackend);
    }

    [Fact]
    public async Task ALaterBeatUnderAConfigCeiling_StillProjectsTheAccelerator()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3"));

        // A config row makes the projection a hand-built copy of the beat's
        // row; a field that copy misses would read as never reported.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var runner = await h.OneAsync();
        Assert.Equal(3, runner.MaxRuns);
        Assert.Equal(25_769_803_776L, runner.AcceleratorMemoryBytes);
        Assert.Equal(2, runner.AcceleratorDeviceCount);
        Assert.Equal("cuda", runner.AcceleratorBackend);
    }

    [Fact]
    public async Task ALaterBeatNamingNoAccelerator_LeavesTheRowsAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var row = await h.RowAsync();
        Assert.Equal(25_769_803_776L, row.AcceleratorMemoryBytes);
        Assert.Equal(2, row.AcceleratorDeviceCount);
        Assert.Equal("cuda", row.AcceleratorBackend);
    }

    [Fact]
    public async Task AFreshLoopBeatNamingNoAccelerator_ClearsAPreviouslyReportedOne()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));

        // A restart onto a remote Ollama: the new process has no profile to
        // report, and the fresh beat must not keep the old one's.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true));

        var row = await h.RowAsync();
        Assert.Null(row.AcceleratorMemoryBytes);
        Assert.Null(row.AcceleratorDeviceCount);
        Assert.Null(row.AcceleratorBackend);
    }

    [Fact]
    public async Task AcceleratorBackend_PastItsLimit_IsTruncatedNotRefused()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AcceleratorBackend: new string('b', 200)));

        Assert.Equal(new string('b', EfHatchRunner.MaxAcceleratorBackendLength), (await h.OneAsync()).AcceleratorBackend);
    }

    // ---- Tags ----

    [Fact]
    public async Task ABeatCarryingTags_NeverWritesThem()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Tags: [" Fast ", "GPU"]));
        Assert.Null((await h.RowAsync()).Tags);

        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: ["gpu"]));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Tags: ["fast"]));

        Assert.Equal(["gpu"], (await h.OneAsync()).Tags);
    }

    [Fact]
    public async Task ABeatWithAMalformedTag_IsNotRefused()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Tags: ["has space"]));

        Assert.Null((await h.RowAsync()).Tags);
    }

    [Fact]
    public async Task GetRunners_AnswersTagsSortedRegardlessOfTheOrderAPatchNamedThemIn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: ["gpu", "fast"]));

        Assert.Equal(["fast", "gpu"], (await h.OneAsync()).Tags);
    }

    [Fact]
    public async Task APatchChangingAnUnrelatedField_LeavesTagsExactlyAsAPriorPatchLeftThem()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: ["fast"]));

        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal(["fast"], (await h.OneAsync()).Tags);
    }

    [Fact]
    public async Task APatchNamingTags_StoresThemTrimmedAndLowercased()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: ["GPU ", " linux"]));

        Assert.Equal(["gpu", "linux"], (await h.OneAsync()).Tags);
    }

    [Fact]
    public async Task APatchTagThatBreaksTheRule_IsRefused()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Tags: ["a b"]), default);

        Assert.Contains("a tag has no space or comma inside", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APatchWithNineTags_IsRefused()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var nine = Enumerable.Range(1, 9).Select(i => $"tag{i}").ToArray();
        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Tags: nine), default);

        Assert.Contains("a runner carries at most 8 tags", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APatchClearingTags_StoresEmptyAndAFollowingHeartbeatDoesNotReseedIt()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: ["fast"]));

        await h.PatchAsync(Runner, new RunnerPatchRequest(Tags: []));
        Assert.Equal("", (await h.RowAsync()).Tags);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Tags: ["gpu"]));
        Assert.Equal("", (await h.RowAsync()).Tags);
    }

    // ---- RefusesDangerous ----

    [Fact]
    public async Task ASecondBeatSayingFalseAfterTrue_ChangesRefusesDangerous()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(RefusesDangerous: true));
        Assert.True((await h.OneAsync()).RefusesDangerous);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(RefusesDangerous: false));
        Assert.False((await h.OneAsync()).RefusesDangerous);
    }

    [Fact]
    public async Task ABeatThatSaysNothingAboutRefusesDangerous_LeavesASetRowAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(RefusesDangerous: true));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.True((await h.OneAsync()).RefusesDangerous);
    }

    [Fact]
    public async Task ARowNeverToldRefusesDangerous_ReadsFalseOnTheDto()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Null((await h.RowAsync()).RefusesDangerous);
        Assert.False((await h.OneAsync()).RefusesDangerous);
    }

    [Fact]
    public async Task APatchBodyNamingRefusesDangerous_IsUnread()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(RefusesDangerous: true));

        var request = JsonSerializer.Deserialize<RunnerPatchRequest>(
            """{"refusesDangerous":false,"state":"paused"}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var patched = await h.PatchAsync(Runner, request);

        Assert.Equal(EfHatchRunner.Paused, patched.State);
        Assert.True(patched.RefusesDangerous);
    }

    [Fact]
    public async Task APatchChangingAnUnrelatedField_LeavesRefusesDangerousAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(RefusesDangerous: true));

        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.True((await h.OneAsync()).RefusesDangerous);
    }

    // ---- Projects ----

    [Fact]
    public async Task AFreshLoopBeat_StoresTheNormalisedProjectsInTheOrderGiven()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Projects: ["fil", " AER", "FIL"], Fresh: true));

        Assert.Equal("FIL\nAER", (await h.RowAsync()).Projects);
        Assert.Equal(["FIL", "AER"], (await h.OneAsync()).Projects);
    }

    [Fact]
    public async Task ANewRow_StoresTheProjectsItsFirstBeatNamed()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["aer"]));

        Assert.Equal(["AER"], (await h.OneAsync()).Projects);
    }

    [Fact]
    public async Task ABeatWithAnEmptyProjectsList_ClearsThem()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["AER"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: []));

        Assert.Null((await h.RowAsync()).Projects);
        Assert.Empty((await h.OneAsync()).Projects);
    }

    [Fact]
    public async Task ABeatWithNoProjects_LeavesThemAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["AER"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal(["AER"], (await h.OneAsync()).Projects);
    }

    [Fact]
    public async Task ASecondLoopBeat_ThatIsNotFresh_StillChangesProjects()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["AER"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["FIL"]));

        Assert.Equal(["FIL"], (await h.OneAsync()).Projects);
    }

    [Fact]
    public async Task AOnceBeat_ChangesProjectsToo()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Projects: ["AER"]));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Projects: ["FIL"]));

        Assert.Equal(["FIL"], (await h.OneAsync()).Projects);
    }

    // ---- Out of Claude usage ----

    [Fact]
    public async Task ExhaustedUntil_IsSetClearedAndLeftAloneTheSameWayMineIs()
    {
        var h = await NewAsync();
        var resetAt = Now.AddHours(2);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Exhausted: true, ExhaustedUntil: resetAt));
        Assert.Equal(resetAt, (await h.OneAsync()).ExhaustedUntil);

        // A loop heartbeat that says it is not out clears it at once.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Exhausted: false));
        Assert.Null((await h.OneAsync()).ExhaustedUntil);

        // And absent - an older CLI, or hatch work's single beat - leaves
        // whatever the row already said alone.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Exhausted: true, ExhaustedUntil: resetAt));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(resetAt, (await h.OneAsync()).ExhaustedUntil);
    }

    [Fact]
    public async Task ExhaustedUntil_IsSeededOnANewRow()
    {
        var h = await NewAsync();
        var resetAt = Now.AddHours(1);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Exhausted: true, ExhaustedUntil: resetAt));

        Assert.Equal(resetAt, (await h.OneAsync()).ExhaustedUntil);
    }

    [Fact]
    public async Task ExhaustedUntil_IsNotSomethingAPersonPatches()
    {
        // No field on the request at all - it is a fact a runner reports about
        // itself, never a person's to set from the page.
        Assert.DoesNotContain(
            typeof(RunnerPatchRequest).GetProperties(), p => p.Name == "ExhaustedUntil" || p.Name == "Exhausted");
    }

    // ---- The agent is not starting, or is signed out ----

    [Fact]
    public async Task AgentDownUntil_IsSetClearedAndLeftAloneTheSameWayExhaustedIs()
    {
        var h = await NewAsync();
        var checkAt = Now.AddHours(2);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AgentDown: true, AgentDownUntil: checkAt, AgentDownKind: "signed-out", AgentDownLine: "logged out"));
        var down = await h.OneAsync();
        Assert.Equal(checkAt, down.AgentDownUntil);
        Assert.Equal("signed-out", down.AgentDownKind);
        Assert.Equal("logged out", down.AgentDownLine);

        // A beat that says it is not down clears all three at once.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AgentDown: false));
        var cleared = await h.OneAsync();
        Assert.Null(cleared.AgentDownUntil);
        Assert.Null(cleared.AgentDownKind);
        Assert.Null(cleared.AgentDownLine);

        // And absent - an older CLI, or hatch work's single beat - leaves
        // whatever the row already said alone.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AgentDown: true, AgentDownUntil: checkAt, AgentDownKind: "not-starting"));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(checkAt, (await h.OneAsync()).AgentDownUntil);
    }

    [Fact]
    public async Task AgentDownUntil_IsSeededOnANewRow()
    {
        var h = await NewAsync();
        var checkAt = Now.AddHours(1);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AgentDown: true, AgentDownUntil: checkAt, AgentDownKind: "not-starting"));

        Assert.Equal(checkAt, (await h.OneAsync()).AgentDownUntil);
    }

    [Fact]
    public async Task AgentDownKind_NotOneOfTheTwoWords_IsStoredAsNotStarting()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(AgentDown: true, AgentDownUntil: Now.AddHours(1), AgentDownKind: "something-else"));

        Assert.Equal(RunnerAgentDownKinds.NotStarting, (await h.OneAsync()).AgentDownKind);
    }

    [Fact]
    public async Task AgentDownUntil_IsNotSomethingAPersonPatches()
    {
        Assert.DoesNotContain(
            typeof(RunnerPatchRequest).GetProperties(),
            p => p.Name == "AgentDownUntil" || p.Name == "AgentDown" || p.Name == "AgentDownKind" || p.Name == "AgentDownLine");
    }

    // ---- The account's usage reading, and who it works for ----

    [Fact]
    public async Task ABeatCarryingAReading_StoresItWithTheCallersOwnerId()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var readAt = Now.AddMinutes(-1);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 63, null)], UsageReadAt: readAt));

        var row = await h.RowAsync();
        Assert.Equal(nathan.Id, row.ForPersonId);
        Assert.Equal(readAt, row.UsageReadAt);
        Assert.Contains("63", row.Usage);
    }

    /// <summary>
    /// HA-173: a fourth window the session stream never carries, and a scoped
    /// weekly one named by the account - both kept exactly as the heartbeat
    /// sent them, the same as every window Hatch has never seen before.
    /// </summary>
    [Fact]
    public async Task ABeatCarryingExtraUsageAndANamedScopedWindow_KeepsBothAsSent()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage:
            [
                new RunnerUsageWindowDto("extra", "Extra usage", 12, null),
                new RunnerUsageWindowDto("weeklyModel", "Weekly (Opus 5)", 88, null),
            ],
            UsageReadAt: Now));

        var row = await h.RowAsync();
        Assert.Contains("\"extra\"", row.Usage);
        Assert.Contains("\"Extra usage\"", row.Usage);
        Assert.Contains("\"weeklyModel\"", row.Usage);
        Assert.Contains("\"Weekly (Opus 5)\"", row.Usage);
    }

    [Fact]
    public async Task ASecondBeatCarryingNoReading_LeavesTheStoredOneWhereItWas()
    {
        var h = await NewAsync();
        var readAt = Now.AddMinutes(-1);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 63, null)], UsageReadAt: readAt));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.RowAsync();
        Assert.Equal(readAt, row.UsageReadAt);
        Assert.Contains("63", row.Usage);
    }

    private static readonly RunnerUsageWindowDto[] OneWindow = [new("session", "Session", 63, null)];

    [Fact]
    public async Task ABeatSendingAReadingAndASource_StoresTheSourceAndProbeOff()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: OneWindow, UsageReadAt: Now, UsageSource: "stream", UsageProbeOff: "not signed in"));

        var row = await h.RowAsync();
        Assert.Equal("stream", row.UsageSource);
        Assert.Equal("not signed in", row.UsageProbeOff);
    }

    [Fact]
    public async Task ABeatWithAReadingAndNoSource_LeavesAStoredSourceAndReasonUntouched()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: OneWindow, UsageReadAt: Now, UsageSource: "stream", UsageProbeOff: "not signed in"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 70, null)], UsageReadAt: Now.AddMinutes(1)));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.RowAsync();
        Assert.Contains("70", row.Usage);
        Assert.Equal("stream", row.UsageSource);
        Assert.Equal("not signed in", row.UsageProbeOff);
    }

    [Fact]
    public async Task ABeatWithASourceAndNoProbeOff_ClearsAStoredReason()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: OneWindow, UsageReadAt: Now, UsageSource: "stream", UsageProbeOff: "not signed in"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: OneWindow, UsageReadAt: Now.AddMinutes(1), UsageSource: "probe"));

        var row = await h.RowAsync();
        Assert.Equal("probe", row.UsageSource);
        Assert.Null(row.UsageProbeOff);
    }

    [Fact]
    public async Task ASourceWithNoReading_IsNotStored_OnANewRowOrAnOldOne()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(UsageSource: "stream", UsageProbeOff: "off"));
        var fresh = await h.RowAsync();
        Assert.Null(fresh.UsageSource);
        Assert.Null(fresh.UsageProbeOff);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Usage: OneWindow, UsageReadAt: Now, UsageSource: "stream"));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(UsageSource: "probe", UsageProbeOff: "off"));
        var row = await h.RowAsync();
        Assert.Equal("stream", row.UsageSource);
        Assert.Null(row.UsageProbeOff);
    }

    /// <summary>
    /// HA-2536: freshness is judged on Hatch's own clock at the moment a
    /// reading actually changed, not the runner's word for when it read the
    /// account - so a beat resending the identical reading must not move it.
    /// </summary>
    [Fact]
    public async Task TwoBeatsCarryingTheIdenticalReading_LeaveUsageReceivedAtAtTheFirstBeat()
    {
        var h = await NewAsync();
        var readAt = Now.AddMinutes(-1);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 63, null)], UsageReadAt: readAt));
        var firstReceivedAt = (await h.RowAsync()).UsageReceivedAt;

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 63, null)], UsageReadAt: readAt));

        Assert.Equal(firstReceivedAt, (await h.RowAsync()).UsageReceivedAt);
    }

    [Fact]
    public async Task APercentPast100_IsClamped()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Usage: [new RunnerUsageWindowDto("session", "Session", 140, null)], UsageReadAt: Now));

        Assert.Contains("100", (await h.RowAsync()).Usage);
        Assert.DoesNotContain("140", (await h.RowAsync()).Usage);
    }

    [Fact]
    public async Task ForPersonId_IsWrittenOnEveryBeatLikeWhereAndRemotes()
    {
        var h = await NewAsync();
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        h.Actors.Principal = null;
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Null((await h.RowAsync()).ForPersonId);
    }

    // ---- What it reports of itself: runs, spent, host ----

    [Fact]
    public async Task RunsSpentAndHost_AreStoredAndReadBack()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Runs: 3, Spent: 1.25m, Host: "Fry", TokensUsed: 500_000, TokensLastHour: 50_000));

        var row = await h.OneAsync();
        Assert.Equal(3, row.Runs);
        Assert.Equal(1.25m, row.Spent);
        Assert.Equal("Fry", row.Host);
        Assert.Equal(500_000, row.TokensUsed);
        Assert.Equal(50_000, row.TokensLastHour);
    }

    [Fact]
    public async Task RunsSpentAndHost_AbsentOnALaterBeat_LeaveTheRowAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Runs: 3, Spent: 1.25m, Host: "Fry", TokensUsed: 500_000, TokensLastHour: 50_000));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.OneAsync();
        Assert.Equal(3, row.Runs);
        Assert.Equal(1.25m, row.Spent);
        Assert.Equal("Fry", row.Host);
        Assert.Equal(500_000, row.TokensUsed);
        Assert.Equal(50_000, row.TokensLastHour);
    }

    [Fact]
    public async Task RunsSpentAndHost_OnALaterBeat_OverwriteWithNoFresh()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Runs: 3, Spent: 1.25m, Host: "Fry", TokensUsed: 500_000, TokensLastHour: 50_000));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Runs: 4, Spent: 2.5m, Host: "Leela", TokensUsed: 900_000, TokensLastHour: 90_000));

        var row = await h.OneAsync();
        Assert.Equal(4, row.Runs);
        Assert.Equal(2.5m, row.Spent);
        Assert.Equal("Leela", row.Host);
        Assert.Equal(900_000, row.TokensUsed);
        Assert.Equal(90_000, row.TokensLastHour);
    }

    [Fact]
    public async Task ThrottledUntil_IsWrittenAndClearedByALoopBeat_AndLeftAloneByAOnceBeat()
    {
        var h = await NewAsync();
        var until = Now.AddMinutes(30);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", ThrottledUntil: until));
        Assert.Equal(until, (await h.RowAsync()).ThrottledUntil);

        // A `once` beat shares the loop's row name and must not clear the wait.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));
        Assert.Equal(until, (await h.RowAsync()).ThrottledUntil);

        // A loop beat that says it is not throttled clears it at once.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", ThrottledUntil: null));
        Assert.Null((await h.RowAsync()).ThrottledUntil);
    }

    [Fact]
    public async Task MergeInterval_IsWrittenByALoopBeat_AndLeftAloneByABeatWithoutItOrAOnceBeat()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MergeIntervalSeconds: 20));
        Assert.Equal(20, (await h.RowAsync()).MergeIntervalSeconds);
        Assert.Equal(20, Assert.Single(await h.ListAsync()).MergeIntervalSeconds);

        // An older CLI's loop beat omits it and must not clear what was reported.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(20, (await h.RowAsync()).MergeIntervalSeconds);

        // A `once` beat shares the loop's row name and never writes it.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", MergeIntervalSeconds: 7));
        Assert.Equal(20, (await h.RowAsync()).MergeIntervalSeconds);

        // A later loop beat that sends a new number replaces it.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MergeIntervalSeconds: 5));
        Assert.Equal(5, (await h.RowAsync()).MergeIntervalSeconds);
    }

    [SkippableFact]
    public async Task MergeInterval_OnTheSessionRoute_IsKeptOnTheSession_AndAnsweredOnTheRunnerAndItsSessions()
    {
        var (h, _) = await KeyedAsync();
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere, MergeIntervalSeconds: 20));
        Assert.Equal(20, (await OnlySessionAsync(h)).MergeIntervalSeconds);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere));
        Assert.Equal(20, (await OnlySessionAsync(h)).MergeIntervalSeconds);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: PausedWhere, MergeIntervalSeconds: 7));
        Assert.Equal(20, (await OnlySessionAsync(h)).MergeIntervalSeconds);

        // The keyed runner has no legacy row, so its own row answers from its newest live loop session.
        var runner = Assert.Single(await h.ListAsync());
        Assert.Equal(20, runner.MergeIntervalSeconds);
        Assert.Equal(20, Assert.Single(runner.Sessions).MergeIntervalSeconds);
    }

    [Fact]
    public async Task Pulling_IsWrittenAndClearedByALoopBeat_AndLeftAloneByAOnceBeat()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Pulling: true));
        Assert.True((await h.RowAsync()).Pulling);

        // A `once` beat shares the loop's row name and must not clear it.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));
        Assert.True((await h.RowAsync()).Pulling);

        // A loop beat that does not say it is pulling clears it at once.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.False((await h.RowAsync()).Pulling);
    }

    [Fact]
    public async Task Host_PastItsLimit_IsTruncatedNotRefused()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Host: new string('h', EfHatchRunner.MaxHostLength + 20)));

        Assert.Equal(new string('h', EfHatchRunner.MaxHostLength), (await h.OneAsync()).Host);
    }

    // ---- Where it runs ----

    [Fact]
    public async Task Where_IsStoredAndReadBack()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: "here:/checkouts/one"));

        Assert.Equal("here:/checkouts/one", (await h.OneAsync()).Where);
    }

    [Fact]
    public async Task ALiveRowAtAnotherWhere_Is409AndLeftUnchanged()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: "here:/checkouts/one"));

        var refusal = await h.Runners.Heartbeat(
            Runner, new RunnerHeartbeatRequest(Where: "elsewhere:/checkouts/two"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("here:/checkouts/one", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Contains("hatch config", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Equal("here:/checkouts/one", (await h.OneAsync()).Where);
    }

    [Fact]
    public async Task AGoneRowAtAnotherWhere_IsTakenOver()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: "here:/checkouts/one"));

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: "elsewhere:/checkouts/two"));

        Assert.Equal("elsewhere:/checkouts/two", (await h.OneAsync()).Where);
    }

    [Fact]
    public async Task ABeatWithNoWhere_IsNeverRefusedOnThatAccount()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: "here:/checkouts/one"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.NotNull(instruction);
        Assert.Equal("here:/checkouts/one", (await h.OneAsync()).Where);
    }

    // ---- Agent ----

    [Fact]
    public async Task Agent_IsStoredAndReadBack()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Agent: "claude"));

        Assert.Equal("claude", (await h.OneAsync()).Agent);
    }

    [Fact]
    public async Task ABeatWithNoAgent_IsNeverRefusedOnThatAccount()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Agent: "claude"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.NotNull(instruction);
        Assert.Equal("claude", (await h.OneAsync()).Agent);
    }

    // ---- Revision ----

    [Fact]
    public async Task Revision_IsSeededOverwrittenAndLeftAloneTheSameWayAgentIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "abc123"));
        Assert.Equal("abc123", (await h.OneAsync()).Revision);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "def456"));
        Assert.Equal("def456", (await h.OneAsync()).Revision);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal("def456", (await h.OneAsync()).Revision);
    }

    [Fact]
    public async Task Sequence_IsSeededOverwrittenAndLeftAloneTheSameWayAgentIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Sequence: 10));
        Assert.Equal(10, (await h.OneAsync()).Sequence);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Sequence: 20));
        Assert.Equal(20, (await h.OneAsync()).Sequence);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(20, (await h.OneAsync()).Sequence);
    }

    [Fact]
    public async Task BuiltAt_IsSeededOverwrittenAndLeftAloneTheSameWayAgentIs()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(BuiltAt: Now.AddDays(-1)));
        Assert.Equal(Now.AddDays(-1), (await h.OneAsync()).BuiltAt);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(BuiltAt: Now));
        Assert.Equal(Now, (await h.OneAsync()).BuiltAt);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(Now, (await h.OneAsync()).BuiltAt);
    }

    [Fact]
    public async Task BoardDrift_IsBehindWhenTheRunnersSequenceTrailsTheServers()
    {
        var h = await NewAsync(revision: new StubRevision("server-sha", 10));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "old-sha", Sequence: 5));

        Assert.Equal(RunnerBoardDrift.Behind, (await h.OneAsync()).BoardDrift);
    }

    [Fact]
    public async Task BoardDrift_IsCurrentWhenTheShasAgree()
    {
        var h = await NewAsync(revision: new StubRevision("server-sha", 10));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "server-sha", Sequence: 10));

        Assert.Equal(RunnerBoardDrift.Current, (await h.OneAsync()).BoardDrift);
    }

    [Fact]
    public async Task SourceDrift_IsBehindWhenTheRunnersBuildTrailsItsOwnCheckout()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "built-sha", Sequence: 5, SourceRevision: "newer-sha", SourceSequence: 8));

        Assert.Equal(RunnerBoardDrift.Behind, (await h.OneAsync()).SourceDrift);
    }

    [Fact]
    public async Task SourceDrift_IsCurrentWhenTheBuildMatchesItsOwnCheckout()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "built-sha", Sequence: 8, SourceRevision: "built-sha", SourceSequence: 8));

        Assert.Equal(RunnerBoardDrift.Current, (await h.OneAsync()).SourceDrift);
    }

    [Fact]
    public async Task SourceDrift_IsUnknownWhenTheRunnerNeverReportedASource()
    {
        var h = await NewAsync(revision: new StubRevision("server-sha", 10));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Revision: "old-sha", Sequence: 5));

        var runner = await h.OneAsync();
        Assert.Equal(RunnerBoardDrift.Behind, runner.BoardDrift);
        Assert.Equal(RunnerBoardDrift.Unknown, runner.SourceDrift);
    }

    // ---- Launcher behind ----

    [Fact]
    public async Task LauncherBehind_IsTrueWhenTheLauncherTrailsTheBoardsBuild()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(LauncherVersion: 0));

        var runner = await h.OneAsync();
        Assert.Equal(0, runner.LauncherVersion);
        Assert.True(runner.LauncherBehind);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(LauncherVersion.Current, false)]
    [InlineData(LauncherVersion.Current + 1, false)]
    public async Task LauncherBehind_IsTheBoardsOwnComparison(int version, bool behind)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(LauncherVersion: version));

        var runner = await h.OneAsync();
        Assert.Equal(version, runner.LauncherVersion);
        Assert.Equal(behind, runner.LauncherBehind);
    }

    [Fact]
    public async Task LauncherBehind_IsFalseForABeatThatNamesNoLauncher()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var runner = await h.OneAsync();
        Assert.Null(runner.LauncherVersion);
        Assert.False(runner.LauncherBehind);
    }

    [Fact]
    public async Task ALauncherVersion_IsStoredOnTheRow()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(LauncherVersion: 0));

        Assert.Equal(0, (await h.RowAsync()).LauncherVersion);
    }

    [Fact]
    public async Task ALaterBeatWithNoLauncher_LeavesThePriorVersionAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", LauncherVersion: 0));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var runner = await h.OneAsync();
        Assert.Equal(0, runner.LauncherVersion);
        Assert.True(runner.LauncherBehind);
    }

    [Fact]
    public async Task AFreshLoopBeatNamingNoLauncher_ClearsAPreviouslyReportedOne()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", LauncherVersion: 0));

        // A restart by a script, or by a launcher that no longer says: the new
        // process never heard of the old launcher, and must not keep its badge.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true));

        var runner = await h.OneAsync();
        Assert.Null(runner.LauncherVersion);
        Assert.False(runner.LauncherBehind);
    }

    [Fact]
    public async Task ALaterBeatUnderAConfigRow_StillProjectsTheLauncher()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, LauncherVersion: 0));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3"));

        // A config row makes the projection a hand-built copy of the beat's
        // row; a field that copy misses would read as never reported.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var runner = await h.OneAsync();
        Assert.Equal(3, runner.MaxRuns);
        Assert.Equal(0, runner.LauncherVersion);
        Assert.True(runner.LauncherBehind);
    }

    // ---- The board's build, on the reply ----

    private const string BoardSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static readonly RunnerBuild LinuxBuild =
        new("linux-x64", "Linux", "hatch", "/unused/hatch", new string('a', 64));

    private static RunnerHeartbeatRequest BeatOf(string? revision, int? sequence, string? rid = "linux-x64") =>
        new(Kind: "loop", Revision: revision, Sequence: sequence, Rid: rid);

    [Theory]
    [InlineData("old-sha", 5, "linux-x64", RunnerBuildComparisons.Behind, true)]
    [InlineData("new-sha", 15, "linux-x64", RunnerBuildComparisons.Ahead, true)]
    [InlineData("other-sha", 10, "linux-x64", RunnerBuildComparisons.Diverged, true)]
    [InlineData("old-sha", 5, null, RunnerBuildComparisons.Behind, false)]
    [InlineData("old-sha", 5, "freebsd-x64", RunnerBuildComparisons.Behind, false)]
    public void BoardBuild_NamesTheBoardsBuild_WhenTheRevisionsDiffer(
        string revision, int sequence, string? rid, string compare, bool published)
    {
        var part = global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(
            BoardSha, 10, BeatOf(revision, sequence, rid), published ? LinuxBuild : null);

        Assert.NotNull(part);
        Assert.Equal(BoardSha, part.Revision);
        Assert.Equal(10, part.Sequence);
        Assert.Equal(compare, part.Compare);
        Assert.Equal(published ? "/api/runner/download/linux-x64" : null, part.Download);
        Assert.Equal(published ? LinuxBuild.Sha256 : null, part.Sha256);
    }

    [Fact]
    public void BoardBuild_IsNull_WhenTheRevisionsMatch()
    {
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf(BoardSha, 10), LinuxBuild));
    }

    [Fact]
    public void BoardBuild_IsNull_WhenTheRunnerIsUnstamped()
    {
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf("dev", 5), LinuxBuild));
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf("old-sha", 0), LinuxBuild));
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf("old-sha", null), LinuxBuild));
    }

    [Fact]
    public void BoardBuild_IsNull_WhenTheBeatSentNoRevision()
    {
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf(null, null), LinuxBuild));
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 10, BeatOf(null, 5), LinuxBuild));
    }

    [Fact]
    public void BoardBuild_IsNull_WhenTheBoardIsUnstamped()
    {
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild("dev", 0, BeatOf("old-sha", 5), LinuxBuild));
        Assert.Null(global::Hatch.Api.Modules.Hatch.Runners.BoardBuild(BoardSha, 0, BeatOf("old-sha", 5), LinuxBuild));
    }

    [Fact]
    public async Task ANamedBeat_OnAnOlderBuild_IsToldTheBoardsBuildAndWhereToGetIt()
    {
        var builds = new StubRunnerBuilds(LinuxBuild);
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10), builds: builds);

        var first = await h.BeatAsync(Runner, BeatOf("old-sha", 5));
        var second = await h.BeatAsync(Runner, BeatOf("old-sha", 5));

        foreach (var reply in new[] { first, second })
        {
            Assert.NotNull(reply.BoardBuild);
            Assert.Equal(RunnerBuildComparisons.Behind, reply.BoardBuild.Compare);
            Assert.Equal(BoardSha, reply.BoardBuild.Revision);
            Assert.Equal(10, reply.BoardBuild.Sequence);
            Assert.Equal(LinuxBuild.Url, reply.BoardBuild.Download);
            Assert.Equal(LinuxBuild.Sha256, reply.BoardBuild.Sha256);
        }
    }

    [Fact]
    public async Task AOnceBeat_OnAnOlderBuild_IsToldToo()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10), builds: new StubRunnerBuilds(LinuxBuild));

        var reply = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Revision: "old-sha", Sequence: 5, Rid: "linux-x64"));

        Assert.Equal(RunnerBuildComparisons.Behind, reply.BoardBuild?.Compare);
    }

    [Fact]
    public async Task ANamedBeat_OnTheBoardsOwnBuild_IsToldNothing_AndNothingIsLookedUp()
    {
        var builds = new StubRunnerBuilds(LinuxBuild);
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10), builds: builds);

        var reply = await h.BeatAsync(Runner, BeatOf(BoardSha, 10));

        Assert.Null(reply.BoardBuild);
        Assert.Equal(0, builds.Lookups);
    }

    [Fact]
    public async Task ANamedBeat_WithNoPlatform_IsToldTheBuildWithNoDownload()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10), builds: new StubRunnerBuilds(LinuxBuild));

        var reply = await h.BeatAsync(Runner, BeatOf("old-sha", 5, rid: null));

        Assert.NotNull(reply.BoardBuild);
        Assert.Null(reply.BoardBuild.Download);
        Assert.Null(reply.BoardBuild.Sha256);
    }

    [Fact]
    public async Task TheDownloadAHeartbeatNames_IsTheOneTheRunnerPageLists()
    {
        var builds = new StubRunnerBuilds(LinuxBuild);
        var revision = new StubRevision(BoardSha, 10);
        var h = await NewAsync(revision: revision, builds: builds);

        var reply = await h.BeatAsync(Runner, BeatOf("old-sha", 5));
        var listed = (await new RunnerController(revision, builds).Get()).Downloads.Single(d => d.Rid == "linux-x64");

        Assert.Equal(listed.Url, reply.BoardBuild?.Download);
        Assert.Equal(listed.Sha256, reply.BoardBuild?.Sha256);
    }

    // Needs Postgres: HeartbeatSessionAsync's MarkGoneAsync runs a conditional
    // UPDATE the in-memory provider refuses - see SkippableFact's own.
    [SkippableFact]
    public async Task ASessionBeat_OnAnOlderBuild_IsToldTheBoardsBuild()
    {
        var builds = new StubRunnerBuilds(LinuxBuild);
        var h = await NewAsync(
            program: true, wall: true, connectionString: await ConnectAsync(),
            revision: new StubRevision(BoardSha, 10), builds: builds);
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;

        var reply = Value(await h.SessionBeatAsync(BeatOf("old-sha", 5) with { Where = "host:/one" }));
        var current = Value(await h.SessionBeatAsync(BeatOf(BoardSha, 10) with { Where = "host:/one" }));

        Assert.Equal(RunnerBuildComparisons.Behind, reply.BoardBuild?.Compare);
        Assert.Equal(LinuxBuild.Url, reply.BoardBuild?.Download);
        Assert.Equal(LinuxBuild.Sha256, reply.BoardBuild?.Sha256);
        Assert.Null(current.BoardBuild);
    }

    // ---- A beat carrying times at a non-UTC offset (HA-3772) ----

    private static readonly TimeSpan Minus5 = TimeSpan.FromHours(-5);

    private static DateTimeOffset At(int day) => new(2099, 1, day, 12, 0, 0, Minus5);

    private static RunnerHeartbeatRequest BeatAtMinusFive() =>
        new(Kind: "loop", Where: "host:/one",
            UntilAt: At(1), BuiltAt: At(2), ProcessStartedAt: At(3), ThrottledUntil: At(4),
            Exhausted: true, ExhaustedUntil: At(5),
            AgentDown: true, AgentDownUntil: At(6),
            Usage: [new RunnerUsageWindowDto(UtilizationWindows.Session, "Session", 10)],
            UsageReadAt: At(7));

    // TouchSession does not write UntilAt: a session takes it only when seeded, so an
    // existing session is checked on the other six.
    private static void AssertStoredAtUtc(EfHatchRunnerSession stored, bool seeded)
    {
        var sent = BeatAtMinusFive();
        foreach (var (expected, actual) in new (DateTimeOffset?, DateTimeOffset?)[]
        {
            (seeded ? sent.UntilAt : null, seeded ? stored.UntilAt : null),
            (sent.BuiltAt, stored.BuiltAt),
            (sent.ProcessStartedAt, stored.ProcessStartedAt),
            (sent.ThrottledUntil, stored.ThrottledUntil),
            (sent.ExhaustedUntil, stored.ExhaustedUntil),
            (sent.AgentDownUntil, stored.AgentDownUntil),
            (sent.UsageReadAt, stored.UsageReadAt),
        })
        {
            if (expected is null) continue;
            Assert.Equal(expected, actual);
            Assert.Equal(TimeSpan.Zero, actual!.Value.Offset);
        }
    }

    private async Task<Harness> NonUtcHarnessAsync()
    {
        var h = await NewAsync(program: true, wall: true, connectionString: await ConnectAsync());
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;
        return h;
    }

    [SkippableFact]
    public async Task ANewSession_BeatingTimesAtMinusFive_IsStoredAtTheSameInstants()
    {
        var h = await NonUtcHarnessAsync();

        Value(await h.SessionBeatAsync(BeatAtMinusFive()));

        AssertStoredAtUtc(await h.Db.RunnerSessions.AsNoTracking().SingleAsync(), seeded: true);
    }

    [SkippableFact]
    public async Task AnExistingSession_BeatingTimesAtMinusFive_IsStoredAtTheSameInstants()
    {
        var h = await NonUtcHarnessAsync();
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: "host:/one"));

        Value(await h.SessionBeatAsync(BeatAtMinusFive()));

        AssertStoredAtUtc(await h.Db.RunnerSessions.AsNoTracking().SingleAsync(), seeded: false);
    }

    // ---- The row reads the build of its live loops (HA-3368) ----

    private static EfHatchRunnerSession BuiltOn(Guid apiKeyId, string where, string? revision, int? sequence, DateTimeOffset? endedAt = null)
    {
        var session = NewSession(apiKeyId, Now, where);
        session.Revision = revision;
        session.Sequence = sequence;
        session.BuiltAt = Now.AddDays(-1);
        session.EndedAt = endedAt;
        return session;
    }

    [Fact]
    public async Task AKeyedRunner_WithOneLiveLoopOnAnOlderBuild_ReadsBehindTheBoard()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10));
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/a", "old-sha", 5));
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Equal("old-sha", runner.Revision);
        Assert.Equal(5, runner.Sequence);
        Assert.Equal(Now.AddDays(-1), runner.BuiltAt);
        Assert.Equal(RunnerBoardDrift.Behind, runner.BoardDrift);
    }

    [Fact]
    public async Task AKeyedRunner_WithACurrentLoopBesideAnOldOne_StillReadsBehind()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10));
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/a", "old-sha", 5));
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/b", BoardSha, 10));
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Equal("old-sha", runner.Revision);
        Assert.Equal(RunnerBoardDrift.Behind, runner.BoardDrift);
    }

    [Fact]
    public async Task AKeyedRunner_IgnoresAnEndedLoopOnAnOlderBuild()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10));
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/a", "old-sha", 5, endedAt: Now));
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/b", BoardSha, 10));
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Equal(BoardSha, runner.Revision);
        Assert.Equal(10, runner.Sequence);
        Assert.Equal(RunnerBoardDrift.Current, runner.BoardDrift);
    }

    [Fact]
    public async Task AKeyedRunner_WithNoLiveLoop_KeepsWhatItsRowSaid()
    {
        var h = await NewAsync(revision: new StubRevision(BoardSha, 10));
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(BuiltOn(key.Id, "here:/a", "old-sha", 5, endedAt: Now));
        await h.Db.SaveChangesAsync();

        var runner = Assert.Single(await h.ListAllAsync());

        Assert.Null(runner.Revision);
        Assert.Null(runner.Sequence);
        Assert.Equal(RunnerBoardDrift.Unknown, runner.BoardDrift);
    }

    // ---- What it is working ----

    [Fact]
    public async Task ARunnerHoldingATicket_SaysWhichOneAndWhatItIsDoing()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: "claimed a ticket", Where: Runner));

        var runner = await h.OneAsync();

        // Read off the issue at request time rather than copied onto the row:
        // an operator clearing a claim clears this too, on the next poll.
        Assert.Equal(issue.Key, runner.ClaimKey);
        Assert.Equal("inbox", runner.ClaimStatus);
        Assert.Equal("make test-api", runner.Line);
    }

    [Fact]
    public async Task AClaimThatWasCleared_LeavesTheRunnerIdleWithNoSecondCopyToTidy()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: "claimed a ticket", Where: Runner));

        await h.ReleaseAsync(issue.Key);

        var runner = await h.OneAsync();
        Assert.Null(runner.ClaimKey);
        Assert.Null(runner.ClaimStatus);
        Assert.Equal("claimed a ticket", runner.Line);
    }

    [Fact]
    public async Task AnExpiredClaim_IsNotSomethingARunnerIsStillWorking()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: Runner));

        // Past the lease, and the same arithmetic the board does: a claim
        // nothing has refreshed is not a claim.
        h.Time.Advance(TimeSpan.FromSeconds(TestClaims.Ttl + 1));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: Runner));

        var runner = await h.OneAsync();
        Assert.Null(runner.ClaimKey);
        Assert.Null(runner.ClaimStatus);
    }

    [Fact]
    public async Task AnotherRunnersClaim_IsNotDrawnOnThisRow()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, "elsewhere:/tree", chatter: "make test-api");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Null((await h.OneAsync()).ClaimKey);
    }

    [Fact]
    public async Task ALiveClaim_NoLongerKeepsTheRunnersRowFreshByItself()
    {
        var h = await NewAsync();
        var issue = await h.FileAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Where: Runner));
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api");

        // IssueClaimController's own heartbeat and release now touch the
        // holding runner's row directly, on every beat - see the remark on
        // Runners.Project and Preemption's rule 5, which is what needs
        // LastSeenAt to be that current the moment a runner frees itself.
        // This harness's ClaimAsync writes the claim columns straight onto
        // the row without going through that controller (the endpoint is
        // built out of conditional UPDATEs the in-memory provider refuses),
        // so nothing here simulates the touch - which is exactly why a live
        // claim, on its own, no longer keeps this row reading as here past
        // its own horizon.
        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 10));

        var runner = await h.OneAsync();
        Assert.Equal(issue.Key, runner.ClaimKey);
        Assert.Equal(Now, runner.LastSeenAt);
    }

    // ---- Aging ----

    [Fact]
    public async Task ARunnerThatStoppedAnswering_IsStillDrawnUntilTwoHoursHaveGone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        // Gone, but on the page: a loop that died at midnight is a fact
        // somebody wants to see in the morning, not a row that quietly vanished.
        h.Time.Advance(TimeSpan.FromSeconds(Horizon * 3));
        var gone = await h.OneAsync();
        Assert.Equal(Now, gone.LastSeenAt);
        Assert.Equal(Horizon, gone.GoneAfterSeconds);

        // And then not, dropped by the WHERE on the read with nothing swept.
        h.Time.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1) - TimeSpan.FromSeconds(Horizon * 3));
        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task ADroppedRunnerThatComesBack_KeepsTheBoundsItHadRatherThanBeingSeededAfresh()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(MaxRuns: 5));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "40"));

        h.Time.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
        Assert.Empty(await h.ListAsync());

        // The row was never deleted, only aged out of the read - so a beat
        // that is not fresh (a supervisor restart) still finds it bounded the
        // way somebody set it. A fresh loop started by hand takes its flags.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(MaxRuns: 5));
        Assert.Equal(40, (await h.OneAsync()).MaxRuns);
    }

    [Fact]
    public async Task TheMostRecentlyHeardFrom_IsFirst()
    {
        var h = await NewAsync();
        await h.BeatAsync("first:/tree", new RunnerHeartbeatRequest());

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.BeatAsync("second:/tree", new RunnerHeartbeatRequest());

        Assert.Equal(["second:/tree", "first:/tree"], (await h.ListAsync()).Select(r => r.Name));
    }

    // ---- Sessions, and liveness drawn from one ----

    [Fact]
    public async Task Live_ListsAKeyWithOnlyALiveSession()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, Runner));
        await h.Db.SaveChangesAsync();

        Assert.Equal("session-only", (await h.OneAsync()).Name);
    }

    [Fact]
    public async Task Live_DropsAKeyWhoseOnlySessionIsPastTheHorizon()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, Runner));
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));

        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task AKeyWithNoSessions_HasAnEmptySessionsList()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        Assert.Empty((await h.OneAsync()).Sessions);
    }

    [Fact]
    public async Task ASessionOnlyKey_DrivesTheProject()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        Assert.Equal(["AER"], (await h.OneAsync()).Drives);
    }

    [Fact]
    public async Task ARunner_AnswersTheTrainsItLastActedOn_BesideWhatItDrives()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();
        await h.FileAsync();
        var issue = await h.Db.Issues.SingleAsync(i => i.ProjectId == h.ProjectId);

        // Nobody has acted: the field is there and empty, and the election is untouched.
        var before = await h.OneAsync();
        Assert.Empty(before.ActedOn!);
        Assert.Equal(["AER"], before.Drives);

        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.TrainActBy = "session-only";
        project.TrainActKind = TrainActKinds.Merged;
        project.TrainActIssueId = issue.Id;
        project.TrainActAt = Now;
        project.TrainActElected = true;
        await h.Db.SaveChangesAsync();

        var after = await h.OneAsync();
        var acted = Assert.Single(after.ActedOn!);
        Assert.Equal("AER", acted.Project);
        Assert.Equal(TrainActKinds.Merged, acted.Act);
        Assert.Equal(IssueKey.Format("AER", issue.Number), acted.IssueKey);
        Assert.Equal(Now, acted.At);
        Assert.Equal(["AER"], after.Drives);
    }

    [Fact]
    public async Task ARunner_IsNotToldOfATrainAnotherRunnerLastActedOn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        var project = await h.Db.Projects.SingleAsync(p => p.Id == h.ProjectId);
        project.TrainActBy = "some-other-loop";
        project.TrainActKind = TrainActKinds.Merged;
        project.TrainActAt = Now;
        project.TrainActElected = false;
        await h.Db.SaveChangesAsync();

        Assert.Empty((await h.OneAsync()).ActedOn!);
    }

    [Fact]
    public async Task ASessionWhoseAgentIsDown_IsNeitherAPeerNorElectedDriver()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("session-only");
        var session = NewSession(key.Id, Now, "here:/checkouts/one", remotes: "git@example.com:o/r.git");
        session.AgentDownUntil = Now.AddHours(1);
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        Assert.Empty((await h.OneAsync()).Drives);
    }

    [Fact]
    public async Task ABeatWhoseAgentIsDown_IsNeitherAPeerNorElectedDriver()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Remotes: ["git@example.com:o/r.git"], AgentDown: true, AgentDownUntil: Now.AddHours(1)));

        Assert.Empty((await h.OneAsync()).Drives);
    }

    [Fact]
    public async Task TwoLiveSessionsUnderOneKey_DriveAsOneNameNeverTwiceNorAThrow()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("two-sessions");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now.AddSeconds(5), "here:/checkouts/two", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        Assert.Equal(["AER"], (await h.OneAsync()).Drives);
    }

    [Fact]
    public async Task AnOlderBeat_OutranksANewerSessionUnderAnotherName()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync("here:/beat", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        h.Time.Advance(TimeSpan.FromSeconds(10));
        var key = await h.AddKeyAsync("session-runner");
        h.Db.RunnerSessions.Add(NewSession(key.Id, h.Time.GetUtcNow(), "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        var rows = await h.ListAsync();
        Assert.Equal(["AER"], rows.Single(r => r.Name == "here:/beat").Drives);
        Assert.Empty(rows.Single(r => r.Name == "session-runner").Drives!);
    }

    [Fact]
    public async Task WithTheWallUp_AnOwnersSession_DrivesAnOwnedProject_OverAStrangersOlderBeat()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var owner = h.Actors.AddPerson("Owner");
        var stranger = h.Actors.AddPerson("Stranger");
        await h.AddMemberAsync(owner.Id, ProjectMemberRole.Owner);

        await h.LoopBeatAsync("here:/stranger", stranger);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        var key = await h.AddKeyAsync("owner-session", owner.Id);
        h.Db.RunnerSessions.Add(NewSession(key.Id, h.Time.GetUtcNow(), "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        var rows = await h.ListAsync();
        Assert.Equal(["AER"], rows.Single(r => r.Name == "owner-session").Drives);
        Assert.Empty(rows.Single(r => r.Name == "here:/stranger").Drives!);
    }

    [Fact]
    public async Task GetRunner_ListsSessionsNewestFirst_TheLiveOneCarriesItsClaim_AnEndedOneDoesNot()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);

        var older = NewSession(key.Id, Now, Runner);
        older.EndedAt = Now;
        h.Db.RunnerSessions.Add(older);
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        var newer = NewSession(key.Id, h.Time.GetUtcNow(), Runner);
        h.Db.RunnerSessions.Add(newer);
        await h.Db.SaveChangesAsync();

        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "working it");

        var found = await h.GetAsync(Runner);

        Assert.Equal(2, found!.Sessions.Count);
        Assert.Equal(newer.Id, found.Sessions[0].Id);
        Assert.Equal(issue.Key, found.Sessions[0].ClaimKey);
        Assert.Equal(older.Id, found.Sessions[1].Id);
        Assert.Null(found.Sessions[1].ClaimKey);
    }

    [Fact]
    public async Task Ended_False_LeavesOutEndedSessions_AndKeepsTheRowsFacts()
    {
        var h = await NewAsync();
        var (ended, live) = await AnEndedAndALiveSessionAsync(h);

        var all = Assert.Single(await h.ListAsync());
        var trimmed = Assert.Single(await h.ListLiveOnlyAsync());

        Assert.Equal([live.Id], trimmed.Sessions.Select(s => s.Id));
        Assert.DoesNotContain(trimmed.Sessions, s => s.Id == ended.Id);
        Assert.Equal(all.LastSeenAt, trimmed.LastSeenAt);
        Assert.Equal(all.Name, trimmed.Name);
    }

    [Fact]
    public async Task WithoutEnded_EverySessionIsListed()
    {
        var h = await NewAsync();
        var (ended, live) = await AnEndedAndALiveSessionAsync(h);

        var row = Assert.Single(await h.ListAsync());

        Assert.Equal([live.Id, ended.Id], row.Sessions.Select(s => s.Id));
    }

    /// <summary>One key with an ended session, then a live one a minute later.</summary>
    private static async Task<(EfHatchRunnerSession Ended, EfHatchRunnerSession Live)> AnEndedAndALiveSessionAsync(Harness h)
    {
        var key = await h.AddKeyAsync(Runner);

        var ended = NewSession(key.Id, Now, Runner);
        ended.EndedAt = Now;
        h.Db.RunnerSessions.Add(ended);
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        var live = NewSession(key.Id, h.Time.GetUtcNow(), Runner);
        h.Db.RunnerSessions.Add(live);
        await h.Db.SaveChangesAsync();

        return (ended, live);
    }

    [Fact]
    public async Task AKeyedRunnerWithALiveSessionHoldingAClaim_CarriesItOnTheRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/a"));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api", where: "here:/a");

        var runner = await h.OneAsync();

        Assert.Equal(issue.Key, runner.ClaimKey);
        Assert.Equal("make test-api", runner.Line);
        Assert.Equal(Now, runner.LineAt);
        Assert.NotNull(runner.ClaimStatus);
        Assert.Equal(runner.ClaimStatus, runner.Sessions.Single().ClaimStatus);
    }

    [Fact]
    public async Task AKeyedRunnerWhoseLiveSessionsHoldNoClaim_ReturnsNullForAllFour()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/a"));
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "elsewhere", where: "here:/elsewhere");

        var runner = await h.OneAsync();

        Assert.Null(runner.ClaimKey);
        Assert.Null(runner.Line);
        Assert.Null(runner.LineAt);
        Assert.Null(runner.ClaimStatus);
    }

    [Fact]
    public async Task AKeyedRunnerWithTwoClaimingSessions_CarriesTheOneHeardFromMostRecently()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var earlier = NewSession(key.Id, Now, "here:/a");
        h.Db.RunnerSessions.Add(earlier);
        var first = await h.FileAsync();
        await h.Db.SaveChangesAsync();
        await h.ClaimAsync(first.Key, Runner, chatter: "the first", where: "here:/a");

        h.Time.Advance(TimeSpan.FromSeconds(10));
        h.Db.RunnerSessions.Add(NewSession(key.Id, h.Time.GetUtcNow(), "here:/b"));
        var second = await h.FileAsync();
        await h.Db.SaveChangesAsync();
        await h.ClaimAsync(second.Key, Runner, chatter: "the second", where: "here:/b");

        var runner = await h.OneAsync();

        Assert.Equal(second.Key, runner.ClaimKey);
        Assert.Equal("the second", runner.Line);
    }

    [Fact]
    public async Task AnEndedSessionsClaim_NeverReachesTheRunnerRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var ended = NewSession(key.Id, Now, "here:/a");
        ended.EndedAt = Now;
        h.Db.RunnerSessions.Add(ended);
        await h.Db.SaveChangesAsync();
        var issue = await h.FileAsync();
        await h.ClaimAsync(issue.Key, Runner, chatter: "gone", where: "here:/a");

        var runner = await h.GetAsync(Runner);

        Assert.Null(runner!.ClaimKey);
        Assert.Null(runner.Line);
        Assert.Null(runner.ClaimStatus);
    }

    [Fact]
    public async Task AKeyedRunnerWhoseLiveSessionIsOutOfUsage_CarriesTheLatestFutureTimeOnTheRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var one = NewSession(key.Id, Now, "here:/a");
        one.ExhaustedUntil = Now.AddHours(1);
        one.ThrottledUntil = Now.AddHours(3);
        var two = NewSession(key.Id, Now, "here:/b");
        two.ExhaustedUntil = Now.AddHours(2);
        two.ThrottledUntil = Now.AddMinutes(-5);
        h.Db.RunnerSessions.AddRange(one, two);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Equal(Now.AddHours(2), runner.ExhaustedUntil);
        Assert.Equal(Now.AddHours(3), runner.ThrottledUntil);
    }

    [Fact]
    public async Task AKeyedRunnerWithALiveSessionThatIsPulling_ShowsPullingOnTheRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var session = NewSession(key.Id, Now, "here:/a");
        session.Pulling = true;
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.True(runner.Pulling);
    }

    [Fact]
    public async Task AKeyedRunnerWhoseSessionUsageTimesHavePassed_CarriesNoneOnTheRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var session = NewSession(key.Id, Now, "here:/a");
        session.ExhaustedUntil = Now.AddHours(-1);
        session.ThrottledUntil = Now.AddHours(-2);
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Null(runner.ExhaustedUntil);
        Assert.Null(runner.ThrottledUntil);
    }

    [Fact]
    public async Task AKeyedRunnerWhoseLiveSessionIsAgentDown_CarriesTheLatestFutureSessionsThreeWhole()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var one = NewSession(key.Id, Now, "here:/a");
        one.AgentDownUntil = Now.AddHours(1);
        one.AgentDownKind = "not-starting";
        one.AgentDownLine = "npm not found";
        var two = NewSession(key.Id, Now, "here:/b");
        two.AgentDownUntil = Now.AddHours(2);
        two.AgentDownKind = "signed-out";
        two.AgentDownLine = "logged out";
        h.Db.RunnerSessions.AddRange(one, two);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        // Whole from the later session - never a kind from one and a line from another.
        Assert.Equal(Now.AddHours(2), runner.AgentDownUntil);
        Assert.Equal("signed-out", runner.AgentDownKind);
        Assert.Equal("logged out", runner.AgentDownLine);
    }

    [Fact]
    public async Task AKeyedRunnerWhoseSessionAgentDownTimeHasPassed_CarriesNoneOnTheRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var session = NewSession(key.Id, Now, "here:/a");
        session.AgentDownUntil = Now.AddHours(-1);
        session.AgentDownKind = "not-starting";
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        Assert.Null(runner.AgentDownUntil);
        Assert.Null(runner.AgentDownKind);
    }

    // ---- A pause the board wrote is the board's to lift (HA-2455) ----

    private const string PausedWhere = "host:/one";

    private static EfHatchRunnerSession BoardPaused(Guid apiKeyId, DateTimeOffset until, string where = PausedWhere)
    {
        var session = NewSession(apiKeyId, Now, where);
        session.AgentDownUntil = until;
        session.AgentDownKind = RunnerAgentDownKinds.BoardPaused;
        session.AgentDownLine = "3 sessions in a row ended in error without spending a token, the last on AER-9";
        return session;
    }

    private static async Task<(Harness H, EfApiKey Key)> KeyedAsync()
    {
        var h = await NewAsync(program: true, wall: true, connectionString: await ConnectAsync());
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;
        return (h, key);
    }

    private static Task<EfHatchRunnerSession> OnlySessionAsync(Harness h) =>
        h.Db.RunnerSessions.AsNoTracking().SingleAsync();


    [SkippableFact]
    public async Task LastSeenAt_IsTheSessionsLastBeat_NotTheKeysLaterUse()
    {
        var (h, key) = await KeyedAsync();
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere));

        // The sweep ends the session once it has been quiet past the horizon, and the
        // key goes on calling the board after that, as a loop merging pull requests does.
        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));
        Assert.Empty(await h.ListAsync());
        var ended = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.NotNull(ended.EndedAt);

        var usedAt = Now.AddSeconds(Horizon + 30);
        var stored = await h.CoreDb.ApiKeys.SingleAsync(k => k.Id == key.Id);
        stored.LastUsedAt = usedAt;
        await h.CoreDb.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromSeconds(60));

        // Minting another key drops the key list the controller read above, so the next read sees the new use.
        await h.AddKeyAsync("bystander");

        var row = Assert.Single(await h.ListAllAsync(), r => r.Name == key.Name);
        Assert.Equal(ended.LastSeenAt, row.LastSeenAt);
        Assert.Equal(usedAt, row.LastUsedAt);
        Assert.True(row.LastUsedAt > row.LastSeenAt);
    }

    [SkippableFact]
    public async Task AKeyThatNeverBeatAndNeverHadASession_AnswersANullLastSeenAt()
    {
        var (h, _) = await KeyedAsync();

        var row = Assert.Single(await h.ListAllAsync());
        Assert.Null(row.LastSeenAt);
        Assert.Empty(row.Sessions);
    }
    [SkippableFact]
    public async Task ASessionBeat_StoresTheSourceWithAReading_AndLeavesItAloneWithout()
    {
        var (h, _) = await KeyedAsync();

        // The first beat seeds the row: a source with a reading is stored.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, Usage: OneWindow, UsageReadAt: Now,
            UsageSource: "stream", UsageProbeOff: "not signed in"));
        var seeded = await OnlySessionAsync(h);
        Assert.Equal("stream", seeded.UsageSource);
        Assert.Equal("not signed in", seeded.UsageProbeOff);

        // A reading with no source, and then no reading at all, change nothing.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, Usage: OneWindow, UsageReadAt: Now.AddMinutes(1)));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere, UsageSource: "probe"));
        var kept = await OnlySessionAsync(h);
        Assert.Equal("stream", kept.UsageSource);
        Assert.Equal("not signed in", kept.UsageProbeOff);

        // A source with a null reason clears the reason.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, Usage: OneWindow, UsageReadAt: Now.AddMinutes(2), UsageSource: "probe"));
        var cleared = await OnlySessionAsync(h);
        Assert.Equal("probe", cleared.UsageSource);
        Assert.Null(cleared.UsageProbeOff);
    }

    [SkippableFact]
    public async Task ANewSessionRowWhoseFirstBeatHasASourceButNoReading_StoresNeither()
    {
        var (h, _) = await KeyedAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, UsageSource: "stream", UsageProbeOff: "off"));

        var row = await OnlySessionAsync(h);
        Assert.Null(row.UsageSource);
        Assert.Null(row.UsageProbeOff);
    }

    // Needs Postgres: HeartbeatSessionAsync's MarkGoneAsync runs a conditional
    // UPDATE the in-memory provider refuses - see SkippableFact's own.
    [SkippableTheory]
    [InlineData(false, null, null)]
    [InlineData(true, "signed-out", "logged out")]
    [InlineData(true, "board-paused", "something else")]
    [InlineData(null, null, null)]
    public async Task ABeatDuringABoardPause_CannotClearShortenOrRewordIt(bool? agentDown, string? kind, string? line)
    {
        var (h, key) = await KeyedAsync();
        var until = Now.AddMinutes(40);
        var paused = BoardPaused(key.Id, until);
        h.Db.RunnerSessions.Add(paused);
        await h.Db.SaveChangesAsync();

        Assert.IsNotType<ObjectResult>((await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, AgentDown: agentDown,
            AgentDownUntil: agentDown == true ? Now.AddMinutes(1) : null, AgentDownKind: kind, AgentDownLine: line))).Result);

        var after = await OnlySessionAsync(h);
        Assert.Equal(until, after.AgentDownUntil);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, after.AgentDownKind);
        Assert.Equal(paused.AgentDownLine, after.AgentDownLine);
    }

    [SkippableFact]
    public async Task ABeatAfterABoardPauseHasPassed_WritesTheThreeFieldsAsItAlwaysDid()
    {
        var (h, key) = await KeyedAsync();
        h.Db.RunnerSessions.Add(BoardPaused(key.Id, Now.AddMinutes(-1)));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere, AgentDown: false));
        var cleared = await OnlySessionAsync(h);
        Assert.Null(cleared.AgentDownUntil);
        Assert.Null(cleared.AgentDownKind);
        Assert.Null(cleared.AgentDownLine);

        var checkAt = Now.AddHours(1);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, AgentDown: true, AgentDownUntil: checkAt, AgentDownKind: "signed-out", AgentDownLine: "out"));
        var down = await OnlySessionAsync(h);
        Assert.Equal(checkAt, down.AgentDownUntil);
        Assert.Equal("signed-out", down.AgentDownKind);
        Assert.Equal("out", down.AgentDownLine);
    }

    [SkippableFact]
    public async Task ASessionBeatThatSendsBoardPaused_IsStoredAsNotStarting()
    {
        var (h, _) = await KeyedAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: PausedWhere, AgentDown: true, AgentDownUntil: Now.AddHours(1), AgentDownKind: "board-paused"));

        Assert.Equal(RunnerAgentDownKinds.NotStarting, (await OnlySessionAsync(h)).AgentDownKind);
    }

    [SkippableFact]
    public async Task ANewSessionRowSeededDuringAPause_StartsWithTheSameThree()
    {
        var (h, key) = await KeyedAsync();
        var until = Now.AddMinutes(40);
        var previous = BoardPaused(key.Id, until);
        previous.EndedAt = Now.AddSeconds(-5);
        h.Db.RunnerSessions.Add(previous);
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere));

        var seeded = await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.EndedAt == null);
        Assert.Equal(until, seeded.AgentDownUntil);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, seeded.AgentDownKind);
        Assert.Equal(previous.AgentDownLine, seeded.AgentDownLine);
    }

    [SkippableFact]
    public async Task ANewSessionRowSeededAfterAPauseHasPassed_OrAtAnotherCheckout_StartsClear()
    {
        var (h, key) = await KeyedAsync();
        var passed = BoardPaused(key.Id, Now.AddMinutes(-1));
        passed.EndedAt = Now.AddMinutes(-2);
        var elsewhere = BoardPaused(key.Id, Now.AddMinutes(40), where: "host:/elsewhere");
        elsewhere.EndedAt = Now.AddSeconds(-5);
        h.Db.RunnerSessions.AddRange(passed, elsewhere);
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: PausedWhere));

        var seeded = await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.EndedAt == null);
        Assert.Null(seeded.AgentDownUntil);
        Assert.Null(seeded.AgentDownKind);
        Assert.Null(seeded.AgentDownLine);
    }

    [Fact]
    public async Task ABoardPausedSession_CarriesItsKindAndLineOnTheSessionAndOnTheRunnersRow()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync(Runner);
        var paused = BoardPaused(key.Id, Now.AddHours(1));
        h.Db.RunnerSessions.Add(paused);
        await h.Db.SaveChangesAsync();

        var runner = await h.OneAsync();

        var session = Assert.Single(runner.Sessions);
        Assert.Equal(Now.AddHours(1), session.AgentDownUntil);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, session.AgentDownKind);
        Assert.Equal(paused.AgentDownLine, session.AgentDownLine);
        Assert.Equal(Now.AddHours(1), runner.AgentDownUntil);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, runner.AgentDownKind);
        Assert.Equal(paused.AgentDownLine, runner.AgentDownLine);
    }

    [Fact]
    public async Task ABoardPausedSession_IsNeitherAPeerNorElectedDriver()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("session-only");
        var session = BoardPaused(key.Id, Now.AddHours(1), "here:/checkouts/one");
        session.Remotes = "git@example.com:o/r.git";
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        Assert.Empty((await h.OneAsync()).Drives);
    }

    private static EfHatchRunnerSession NewSession(Guid apiKeyId, DateTimeOffset at, string? where, string? remotes = null) => new()
    {
        ApiKeyId = apiKeyId,
        Kind = EfHatchRunner.LoopKind,
        State = EfHatchRunner.Running,
        StartedAt = at,
        LastSeenAt = at,
        Where = where,
        Remotes = remotes,
    };

    // ---- Driving a project ----

    [Fact]
    public async Task TheEarlierFirstSeenRunner_IsTheOnlyOneWhoseInstructionCarriesTheProject()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        var first = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["AER"], first.Drives);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        var second = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Empty(second.Drives!);
    }

    [Fact]
    public async Task TheDrivingRunnerGoingQuiet_HandsTheProjectToTheOtherRunner()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        h.Time.Advance(TimeSpan.FromSeconds(Horizon));
        var second = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], second.Drives);
    }

    [Fact]
    public async Task ARunnerNamingARemoteNoProjectBinds_DrivesNothing()
    {
        var h = await NewAsync();

        var beat = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:unbound/repo.git"]));

        Assert.Empty(beat.Drives!);
    }

    [Fact]
    public async Task AOnceRunner_IsNeverElectedEvenAsTheOnlyCandidate()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        var beat = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Remotes: ["git@example.com:o/r.git"]));

        Assert.Empty(beat.Drives!);
    }

    [Fact]
    public async Task IdenticalFirstSeen_IsBrokenByNameOrdinally_AndStaysThatWayAcrossRepeatedCalls()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        // Written directly, bypassing the heartbeat's own insert ordering, so
        // both rows carry exactly the same FirstSeenAt.
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "b:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r",
        });
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "a:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r",
        });
        await h.Db.SaveChangesAsync();

        for (var i = 0; i < 3; i++)
        {
            var rows = await h.ListAsync();
            Assert.Equal(["AER"], rows.Single(r => r.Name == "a:/tree").Drives);
            Assert.Empty(rows.Single(r => r.Name == "b:/tree").Drives!);
        }
    }

    [Fact]
    public async Task ARetiredRow_IsNotLive_AndIsNotElected()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "a:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now.AddHours(-1), LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r", RetiredAt = Now,
        });
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "b:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r",
        });
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(await h.ListAsync());
        Assert.Equal("b:/tree", row.Name);
        Assert.Equal(["AER"], row.Drives);
    }

    // ---- Retiring the rows a heartbeat supersedes ----

    private static EfHatchRunner Quiet(string name, Guid? owner, string where = "w", string kind = EfHatchRunner.LoopKind,
        DateTimeOffset? first = null, DateTimeOffset? last = null) => new()
    {
        Name = name, Kind = kind, Where = where, ForPersonId = owner, State = EfHatchRunner.Running,
        FirstSeenAt = first ?? Now.AddHours(-1), LastSeenAt = last ?? Now.AddMinutes(-30),
    };

    private static EfHatchRunner Stored(Harness h, string name) => h.Db.LegacyRunners.AsNoTracking().Single(r => r.Name == name);

    [Fact]
    public async Task ANewRowBeating_RetiresAnOlderQuietRow_AndSoDoesAnExistingRow()
    {
        var h = await NewAsync(wall: true);
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        h.Db.LegacyRunners.Add(Quiet("old:/one", nathan.Id));
        h.Db.LegacyRunners.Add(Quiet("old:/two", nathan.Id));
        await h.Db.SaveChangesAsync();

        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        var one = Stored(h, "old:/one");
        Assert.Equal(Now, one.RetiredAt);
        Assert.Equal("new:/tree", one.RetiredBy);
        Assert.Null(Stored(h, "new:/tree").RetiredAt);

        // An existing row that beats retires one too: the second old row is
        // put back to quiet-and-unretired, and the next beat finds it.
        var two = await h.Db.LegacyRunners.SingleAsync(r => r.Name == "old:/two");
        two.RetiredAt = null;
        two.RetiredBy = null;
        await h.Db.SaveChangesAsync();
        h.Time.Advance(TimeSpan.FromMinutes(1));

        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        Assert.Equal(Now.AddMinutes(1), Stored(h, "old:/two").RetiredAt);
        Assert.Equal(Now, Stored(h, "old:/one").RetiredAt);
    }

    [Fact]
    public async Task AnOlderRowStillBeating_IsLeftAlone()
    {
        var h = await NewAsync(wall: true);
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        h.Db.LegacyRunners.Add(Quiet("old:/one", nathan.Id, last: Now));
        await h.Db.SaveChangesAsync();

        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        var old = Stored(h, "old:/one");
        Assert.Null(old.RetiredAt);
        Assert.Null(old.RetiredBy);
    }

    [Fact]
    public async Task ARowThatIsNotTheSameOwnerWhereKindOrOlder_IsLeftAlone()
    {
        var h = await NewAsync(wall: true);
        var nathan = h.Actors.AddPerson("Nathan");
        var other = h.Actors.AddPerson("Other");
        h.Actors.Principal = nathan;
        h.Db.LegacyRunners.Add(Quiet("other-owner", other.Id));
        h.Db.LegacyRunners.Add(Quiet("other-where", nathan.Id, where: "elsewhere"));
        h.Db.LegacyRunners.Add(Quiet("other-kind", nathan.Id, kind: EfHatchRunner.OnceKind));
        h.Db.LegacyRunners.Add(Quiet("later", nathan.Id, first: Now.AddMinutes(1)));
        h.Db.LegacyRunners.Add(Quiet("same-first", nathan.Id, first: Now));
        await h.Db.SaveChangesAsync();

        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        foreach (var name in new[] { "other-owner", "other-where", "other-kind", "later", "same-first" })
        {
            var row = Stored(h, name);
            Assert.Null(row.RetiredAt);
            Assert.Null(row.RetiredBy);
        }
    }

    [Fact]
    public async Task WithNoOwner_TheWallUpRetiresNothing_AndTheWallOffMatchesNullToNull()
    {
        var up = await NewAsync(wall: true);
        up.Db.LegacyRunners.Add(Quiet("old:/one", null));
        await up.Db.SaveChangesAsync();

        await up.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        Assert.Null(Stored(up, "old:/one").RetiredAt);

        var off = await NewAsync();
        off.Db.LegacyRunners.Add(Quiet("old:/one", null));
        await off.Db.SaveChangesAsync();

        await off.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        Assert.Equal(Now, Stored(off, "old:/one").RetiredAt);
        Assert.Equal("new:/tree", Stored(off, "old:/one").RetiredBy);
    }

    [Fact]
    public async Task ARetiredRowsOwnHeartbeat_ClearsTheRetirement()
    {
        var h = await NewAsync(wall: true);
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        var old = Quiet("old:/one", nathan.Id);
        old.RetiredAt = Now.AddMinutes(-5);
        old.RetiredBy = "new:/tree";
        h.Db.LegacyRunners.Add(old);
        await h.Db.SaveChangesAsync();

        await h.BeatAsync("old:/one", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        var row = Stored(h, "old:/one");
        Assert.Null(row.RetiredAt);
        Assert.Null(row.RetiredBy);
    }

    [Fact]
    public async Task ASecondHeartbeatFromTheSupersedingRow_DoesNotMoveTheRetirement()
    {
        var h = await NewAsync(wall: true);
        var nathan = h.Actors.AddPerson("Nathan");
        h.Actors.Principal = nathan;
        h.Db.LegacyRunners.Add(Quiet("old:/one", nathan.Id));
        await h.Db.SaveChangesAsync();

        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));
        h.Time.Advance(TimeSpan.FromMinutes(4));
        await h.BeatAsync("new:/tree", new RunnerHeartbeatRequest(Kind: "loop", Where: "w"));

        Assert.Equal(Now, Stored(h, "old:/one").RetiredAt);
    }

    [Fact]
    public async Task ARetiredRow_IsStillInListAll_WithTheMarkAndNoDrives()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "a:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now.AddHours(-1), LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r", RetiredAt = Now, RetiredBy = "b:/tree",
        });
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "b:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r",
        });
        await h.Db.SaveChangesAsync();

        var rows = await h.ListAllAsync();
        var retired = rows.Single(r => r.Name == "a:/tree");
        Assert.Equal(Now, retired.RetiredAt);
        Assert.Equal("b:/tree", retired.SupersededBy);
        Assert.Empty(retired.Drives!);

        var live = rows.Single(r => r.Name == "b:/tree");
        Assert.Null(live.RetiredAt);
        Assert.Null(live.SupersededBy);
    }

    [Fact]
    public async Task ARetiredRow_WithoutTheMark_IsLiveAndElected()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        var row = new EfHatchRunner
        {
            Name = "a:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, Remotes = "example.com/o/r",
        };
        h.Db.LegacyRunners.Add(row);
        await h.Db.SaveChangesAsync();

        var listed = Assert.Single(await h.ListAsync());
        Assert.Equal(["AER"], listed.Drives);

        row.RetiredAt = Now;
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task ARetiredBeat_WithALiveSession_StillReadsLive()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("here:/tree");
        h.Db.LegacyRunners.Add(new EfHatchRunner
        {
            Name = "here:/tree", Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now, LastSeenAt = Now,
            State = EfHatchRunner.Running, RetiredAt = Now,
        });
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/one"));
        await h.Db.SaveChangesAsync();

        var row = Assert.Single(await h.ListAsync());
        Assert.Equal(Now, row.RetiredAt);
    }

    [Fact]
    public async Task GetRunnersAndPatchRunner_AgreeWithTheRunnersOwnHeartbeat()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        var beat = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        var listed = await h.OneAsync();
        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal(beat.Drives, listed.Drives);
        Assert.Equal(beat.Drives, patched.Drives);
    }

    // ---- A stalled driver, passed over (HA-2092) ----
    //
    // The gone horizon is widened well past the stall window in every test
    // here, so here:/one reads as live throughout without beating again -
    // what hands the project to here:/two is the train's own stall rule
    // alone, never the older rule that an ordinarily quiet driver loses its
    // project.

    [Fact]
    public async Task AHeadMergeableLongerThanTheStallWindow_PassesItsDriverOverOnTheNextHeartbeat()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        var first = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["AER"], first.Drives);

        h.Time.Advance(TimeSpan.FromSeconds(10));
        var second = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Empty(second.Drives!);

        // Past the ten-minute default, counted from the first beat that ever
        // saw this head acting - not from here:/two's own first sight of it.
        h.Time.Advance(TimeSpan.FromMinutes(10));
        var passedOver = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], passedOver.Drives);
        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
    }

    [Fact]
    public async Task ABeatThatPassesADriverOver_StillTellsItsRestarts()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", HoldsTheCheckout);
        await h.BeatAsync("here:/two", HoldsTheCheckout);
        await PressRestartAsync(h);

        h.Time.Advance(TimeSpan.FromMinutes(10));
        var passedOver = await h.BeatAsync("here:/two", HoldsTheCheckout);

        // The write that passed here:/one over is what this beat's drivers came from, and its restarts come from
        // that same later walk.
        Assert.Equal(["AER"], passedOver.Drives);
        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
        Assert.Equal("AER:1", Told(passedOver.Restarts));
    }

    [Fact]
    public async Task ThePassOver_WritesOneDriverStalledEventNamingBoth()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var key = IssueKey.Format("AER", head.Number);
        var @event = Assert.Single(await h.EventsAsync(key), e => e.Kind == EfHatchIssueEvent.DriverStalled);
        Assert.Equal("Hatch", @event.Actor);
        var payload = JsonDocument.Parse(@event.Payload!).RootElement;
        Assert.Equal("here:/one", payload.GetProperty("passedOver").GetString());
        Assert.Equal("here:/two", payload.GetProperty("elected").GetString());

        // A further beat inside the window the pass-over just opened writes
        // none: the clock it restarted has not run out again.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Single(await h.EventsAsync(key), e => e.Kind == EfHatchIssueEvent.DriverStalled);
    }

    [Fact]
    public async Task TheOnlyRunnerOnAStandingHead_IsPassedOverAfterTheStallWindow_AndTheEventNamesNobodyElected()
    {
        // HA-2957: a runner stuck on a git sign-in window kept beating and kept being elected, and no
        // driver_stalled event was written. Nobody else could take the head, and the watch is meant to
        // say so all the same.
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();
        var key = IssueKey.Format("AER", head.Number);

        // One beat a minute for eleven minutes: the window is ten.
        for (var minute = 0; minute <= 11; minute++)
        {
            var beat = await h.BeatAsync("here:/only", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            if (minute < 10) Assert.Equal(["AER"], beat.Drives);
            h.Time.Advance(TimeSpan.FromMinutes(1));
        }

        var @event = Assert.Single(await h.EventsAsync(key), e => e.Kind == EfHatchIssueEvent.DriverStalled);
        var payload = JsonDocument.Parse(@event.Payload!).RootElement;
        Assert.Equal("here:/only", payload.GetProperty("passedOver").GetString());
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("elected").ValueKind);
    }

    [Fact]
    public async Task ARunnerThatStopsBeating_LeavesTheHeadWithNoDriver_AndNoStallIsWritten_ThoughOtherRunnersKeepBeating()
    {
        // HA-2957, why the stall watch stayed quiet: the loop is one thread, so a runner stuck in a git call
        // stops beating, and ninety seconds on the board no longer counts it live. A project nobody live can
        // drive has nobody to pass over - the watch clears rather than strand the head - and the goose's
        // train-ready finding is what speaks for it. Runners that cannot drive the project may beat all they like.
        var h = await NewAsync(runnerGoneAfterSeconds: 90);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();
        var key = IssueKey.Format("AER", head.Number);

        var first = await h.BeatAsync("here:/stuck", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["AER"], first.Drives);

        // The stuck runner never beats again. Another runner, with no checkout of this repository, beats every minute.
        for (var minute = 0; minute < 30; minute++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            var other = await h.BeatAsync("here:/elsewhere", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/other.git"]));
            Assert.Empty(other.Drives!);
        }

        Assert.DoesNotContain(await h.EventsAsync(key), e => e.Kind == EfHatchIssueEvent.DriverStalled);
        var project = await h.Db.Projects.AsNoTracking().SingleAsync();
        Assert.Null(project.TrainWatchedIssueId);
        Assert.Null(project.TrainWatchedSince);
    }

    [Fact]
    public async Task ThePassOver_AddsTheRunnerToTheRoster_AndAHeartbeatWithAnotherRunnerLiveLeavesItThere()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["here:/one"], RunnerTagColumn.Read((await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDrivers));

        var beat = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        // here:/two is live and could take the head, so the beat is not
        // reinstatement: the mark and the roster both stand.
        var project = await h.Db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal("here:/one", project.TrainStalledDriver);
        Assert.Empty(beat.Drives!);
        Assert.Equal(["here:/one"], RunnerTagColumn.Read(project.TrainStalledDrivers));
    }

    [Fact]
    public async Task ASecondPassOverOnTheSameHead_HoldsBothRunners_EvenWithNobodyLeftToDrive()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var project = await h.Db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal(["here:/one", "here:/two"], RunnerTagColumn.Read(project.TrainStalledDrivers));

        // Nobody is eligible now, and the next beats must not wipe the roster.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        project = await h.Db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal(["here:/one", "here:/two"], RunnerTagColumn.Read(project.TrainStalledDrivers));
    }

    [Fact]
    public async Task AHeadThatMovesOn_EmptiesTheRoster()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.NotEqual("[]", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDrivers);

        var issue = await h.Db.Issues.SingleAsync(i => i.Id == head.Id);
        issue.StatusId = await h.Db.Statuses.Where(s => !s.MergesPullRequest).Select(s => s.Id).FirstAsync();
        await h.Db.SaveChangesAsync();
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal("[]", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDrivers);
    }

    [Fact]
    public async Task ABeatUnderThePassedOverRunnersOwnName_WithAnotherRunnerLive_DoesNotReElectIt()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);

        var beat = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Empty(beat.Drives!);
        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
    }

    [Fact]
    public async Task APassedOverRunnerWithNobodyElseLive_IsReinstatedByItsOwnBeat()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        // here:/two beats once, so the driver's pass-over has someone to go to.
        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);

        // here:/two goes quiet past the gone horizon; here:/one is the only one left.
        h.Time.Advance(TimeSpan.FromSeconds(3601));
        var reinstated = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], reinstated.Drives);
        Assert.Null((await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
    }

    [Fact]
    public async Task APassedOverRunner_DrivesAgainTheMomentTheRunnerElectedInItsPlaceStopsBeating_WithNoBeatOfItsOwn()
    {
        // A loop on a laptop that sleeps: it beats for a few minutes, is elected in place of the runner the
        // watch passed over, then goes quiet. The passed-over runner is deep in one long increment, so its
        // next beat is an hour off and only its claim keeps it live - and its train's ask, the read below,
        // must hear that it drives again, not that nobody does.
        var h = await NewAsync(runnerGoneAfterSeconds: 90);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();

        async Task BeatBothAsync()
        {
            await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        await BeatBothAsync();
        for (var minute = 1; minute <= 10; minute++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            await BeatBothAsync();
        }

        Assert.Equal("here:/one", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
        Assert.Empty((await h.GetAsync("here:/one"))!.Drives!);
        Assert.Equal(["AER"], (await h.GetAsync("here:/two"))!.Drives);

        // here:/two sleeps. here:/one beats no more either, but a claim it holds keeps its row live.
        h.Time.Advance(TimeSpan.FromSeconds(91));
        await h.TouchRunnerAsync("here:/one");

        Assert.Equal(["AER"], (await h.GetAsync("here:/one"))!.Drives);

        // The read lifts nothing: the mark and the roster stand until a beat or a new head clears them.
        var project = await h.Db.Projects.AsNoTracking().SingleAsync();
        Assert.Equal("here:/one", project.TrainStalledDriver);
        Assert.Equal(["here:/one"], RunnerTagColumn.Read(project.TrainStalledDrivers));
        Assert.DoesNotContain(
            await h.EventsAsync(IssueKey.Format("AER", head.Number)),
            e => e.Kind == EfHatchIssueEvent.DriverStalled && e.Payload!.Contains("\"passedOver\":\"here:/two\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APassedOverRunnerLeftAlone_IsPassedOverAgainAWindowLater_AndTheEventNamesNobodyElected()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 90);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();
        var key = IssueKey.Format("AER", head.Number);

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        for (var minute = 1; minute <= 10; minute++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        // here:/two sleeps; a different project's runner keeps beating, which is what runs the watch.
        for (var minute = 1; minute <= 12; minute++)
        {
            h.Time.Advance(TimeSpan.FromMinutes(1));
            await h.TouchRunnerAsync("here:/one");
            await h.BeatAsync("here:/elsewhere", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/other.git"]));
        }

        var stalls = (await h.EventsAsync(key)).Where(e => e.Kind == EfHatchIssueEvent.DriverStalled).ToList();
        Assert.Equal(2, stalls.Count);
        var latest = JsonDocument.Parse(stalls.OrderByDescending(e => e.At).First().Payload!).RootElement;
        Assert.Equal("here:/one", latest.GetProperty("passedOver").GetString());
        Assert.Equal(JsonValueKind.Null, latest.GetProperty("elected").ValueKind);
        Assert.Equal(["AER"], (await h.GetAsync("here:/one"))!.Drives);
    }

    [Fact]
    public async Task APassedOverRunner_IsNotElectedAgainUntilTheOtherHasBeenPassedOverInTurn()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        h.Time.Advance(TimeSpan.FromMinutes(10));
        var passedOver = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["AER"], passedOver.Drives);

        // Both keep beating, every thirty seconds, for just under a full window.
        RunnerInstructionDto one = null!, two = null!;
        for (var elapsed = 30; elapsed < 600; elapsed += 30)
        {
            h.Time.Advance(TimeSpan.FromSeconds(30));
            one = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            two = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        Assert.Empty(one.Drives!);
        Assert.Equal(["AER"], two.Drives);

        // The window runs out: here:/two is passed over in turn and here:/one drives again.
        h.Time.Advance(TimeSpan.FromSeconds(30));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        one = await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        two = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], one.Drives);
        Assert.Empty(two.Drives!);
        Assert.Equal("here:/two", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
    }

    [Fact]
    public async Task TwoRunnersBeatingAndNeitherActing_ListTheTrainAsStalledWithinTwoWindows()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();
        var attention = h.BuildAttention();

        async Task BeatBothAsync()
        {
            await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        await BeatBothAsync();

        // One window: the first driver is passed over, the second holds the head,
        // and the roster does not yet name every live runner.
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await BeatBothAsync();
        Assert.Empty(Value(await attention.GetAttention(default)).TrainStalled!);

        // Two windows: the second is passed over in turn, and the roster covers both.
        h.Time.Advance(TimeSpan.FromMinutes(10));
        await BeatBothAsync();
        var row = Assert.Single(Value(await attention.GetAttention(default)).TrainStalled!);
        Assert.Equal("AER", row.ProjectKey);
    }

    [Fact]
    public async Task ATrainStallMinutesOfZeroOrNegative_FallsBackToTenMinutesRatherThanStallingAtOnce()
    {
        var h = await NewAsync(trainStallMinutes: 0, runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/one", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        // Short of the ten-minute default a configured zero falls back to -
        // if zero instead meant "stall at once", this would already have
        // been passed over.
        h.Time.Advance(TimeSpan.FromMinutes(9));
        var stillWaiting = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Empty(stillWaiting.Drives!);

        h.Time.Advance(TimeSpan.FromMinutes(1).Add(TimeSpan.FromSeconds(1)));
        var passedOver = await h.BeatAsync("here:/two", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal(["AER"], passedOver.Drives);
    }

    // ---- The goose's own clock on a stuck train (HA-2496) ----
    //
    // A second clock beside the board's own stall watch above: this one opens
    // a stored finding a person can read, rather than only passing a driver
    // over. Only a beat writes a driver_stalled event, so these two tests are
    // the only place that can exercise the "pass-overs since began" evidence
    // for real, rather than through a seeded event.

    [Fact]
    public async Task AStuckTrain_OpensExactlyOneFindingAtTheBound_ThenClosesOnceItMerges()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();

        async Task BeatBothAsync()
        {
            await h.BeatAsync("here:/sunfish", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
            await h.BeatAsync("here:/moonfish", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        await BeatBothAsync();
        await h.SweepGooseAsync();
        Assert.Empty(await h.Db.GooseFindings.ToListAsync());

        // Four hours in five-minute steps - long enough for many pass-overs
        // between the two runners, none of which should touch the finding's
        // own clock. Nothing merges throughout.
        for (var elapsed = 0; elapsed < 240; elapsed += 5)
        {
            h.Time.Advance(TimeSpan.FromMinutes(5));
            await BeatBothAsync();
            await h.SweepGooseAsync();
        }

        var finding = await h.Db.GooseFindings.SingleAsync();
        Assert.Equal("train-ready", finding.Check);
        Assert.Equal("AER", finding.Subject);
        Assert.Null(finding.ClosedAt);
        Assert.Equal(finding.BeganAt.AddMinutes(30), finding.OpenedAt);

        // Later evidence: by four hours in, at least one pass-over has been
        // written on this head, and the finding's own row carries it.
        var evidence = GooseFindingEvidence.Read(finding.Evidence);
        Assert.NotEqual("0", evidence.Single(e => e.Label == "pass-overs").Value);

        // The head merges: carried out of the merges column entirely.
        var issue = await h.Db.Issues.SingleAsync(i => i.Id == head.Id);
        issue.StatusId = await h.Db.Statuses.Where(s => !s.MergesPullRequest).Select(s => s.Id).FirstAsync();
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SweepGooseAsync();

        var closed = await h.Db.GooseFindings.SingleAsync();
        Assert.Equal(h.Time.GetUtcNow(), closed.ClosedAt);
    }

    [Fact]
    public async Task AHeadThatChangesBeforeTheBound_OpensNoFinding_AndTheNewHeadsClockStartsAtItsOwnFirstSighting()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var firstHead = await h.SeedMergingHeadAsync();

        await h.BeatAsync("here:/sunfish", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.SweepGooseAsync();

        h.Time.Advance(TimeSpan.FromMinutes(15));
        await h.BeatAsync("here:/sunfish", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.SweepGooseAsync();
        Assert.Empty(await h.Db.GooseFindings.ToListAsync());

        // The first head merges, out of the column; a second one replaces it
        // as head - the same merges column SeedMergingHeadAsync's own first
        // call created, not a second one of its own.
        var firstIssue = await h.Db.Issues.SingleAsync(i => i.Id == firstHead.Id);
        var mergesStatusId = firstIssue.StatusId;
        firstIssue.StatusId = await h.Db.Statuses.Where(s => !s.MergesPullRequest).Select(s => s.Id).FirstAsync();
        await h.Db.SaveChangesAsync();

        var secondCreated = await h.FileAsync("a second thing");
        IssueKey.TryParse(secondCreated.Key, out var secondProjectKey, out var secondNumber);
        var secondHead = await h.Db.Issues.WithKey(secondProjectKey, secondNumber).FirstAsync();
        secondHead.StatusId = mergesStatusId;
        secondHead.PullRequestUrl = "https://example.com/o/r/pull/2";
        await h.Db.SaveChangesAsync();

        var (secondCanonical, _) = RemoteIdentity.Canonical("https://example.com/o/r");
        h.Db.MergeChecks.Add(new EfHatchMergeCheck
        {
            IssueId = secondHead.Id, Remote = "https://example.com/o/r", Canonical = secondCanonical!, Trunk = "main",
            TrunkSha = new string('a', 40), Verdict = MergeVerdicts.Clean, Branch = "aer-2-a-second-thing",
            BranchSha = new string('c', 40), HoldsTrunk = true, CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        });
        h.Db.BuildChecks.Add(new EfHatchBuildCheck
        {
            IssueId = secondHead.Id, Remote = "https://example.com/o/r", Canonical = secondCanonical!, Branch = "aer-2-a-second-thing",
            Sha = new string('c', 40), ShaSince = Now, Verdict = BuildVerdicts.Passed,
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        });
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.BeatAsync("here:/sunfish", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        await h.SweepGooseAsync();

        var sighting = await h.Db.GooseSightings.SingleAsync();
        Assert.Equal(IssueKey.Format("AER", secondHead.Number), sighting.Token);
        Assert.Equal(h.Time.GetUtcNow(), sighting.BeganAt);
        Assert.Empty(await h.Db.GooseFindings.Where(f => f.ClosedAt == null).ToListAsync());
    }

    // ---- Driving a project: whose runner may ----

    [Fact]
    public async Task AnOwnersRunnerStartedLater_StillDrivesAnOwnedProject_OverAStrangersOlderOne()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var owner = h.Actors.AddPerson("Owner");
        var stranger = h.Actors.AddPerson("Stranger");
        await h.AddMemberAsync(owner.Id, ProjectMemberRole.Owner);

        var first = await h.LoopBeatAsync("here:/stranger", stranger);
        h.Time.Advance(TimeSpan.FromSeconds(10));
        var second = await h.LoopBeatAsync("here:/owner", owner);

        Assert.Empty(first.Drives!);
        Assert.Equal(["AER"], second.Drives);
        Assert.Empty((await h.ListAsync()).Single(r => r.Name == "here:/stranger").Drives!);
    }

    [Fact]
    public async Task AnApproversRunner_DrivesAnOwnedProject()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var owner = h.Actors.AddPerson("Owner");
        var approver = h.Actors.AddPerson("Approver");
        await h.AddMemberAsync(owner.Id, ProjectMemberRole.Owner);
        await h.AddMemberAsync(approver.Id, ProjectMemberRole.Approver);

        var beat = await h.LoopBeatAsync("here:/approver", approver);

        Assert.Equal(["AER"], beat.Drives);
    }

    [Fact]
    public async Task AKeyBelongingToNobody_DrivesNothingOnAnOwnedProject()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.AddMemberAsync(h.Actors.AddPerson("Owner").Id, ProjectMemberRole.Owner);

        var beat = await h.LoopBeatAsync("here:/orphan", null);

        Assert.Empty(beat.Drives!);
    }

    [Fact]
    public async Task WithOnlyAStrangersRunnerLive_NobodyDrivesTheOwnedProject()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.AddMemberAsync(h.Actors.AddPerson("Owner").Id, ProjectMemberRole.Owner);

        var beat = await h.LoopBeatAsync("here:/stranger", h.Actors.AddPerson("Stranger"));

        Assert.Empty(beat.Drives!);
        Assert.Empty((await h.OneAsync()).Drives!);
    }

    [Fact]
    public async Task WithTheWallOff_TheOldestRunnerDrivesAnOwnedProject_WhoeverItWorksFor()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.AddMemberAsync(h.Actors.AddPerson("Owner").Id, ProjectMemberRole.Owner);

        var beat = await h.LoopBeatAsync("here:/stranger", h.Actors.AddPerson("Stranger"));

        Assert.Equal(["AER"], beat.Drives);
    }

    [Fact]
    public async Task AProjectWithNoOwner_IsDrivenByTheOldestRunner_EvenWithTheWallUp()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var stranger = h.Actors.AddPerson("Stranger");

        var bare = await h.LoopBeatAsync("here:/stranger", stranger);
        Assert.Equal(["AER"], bare.Drives);

        // An approver without an owner is still an ownerless project.
        await h.AddMemberAsync(h.Actors.AddPerson("Approver").Id, ProjectMemberRole.Approver);
        h.Time.Advance(TimeSpan.FromSeconds(10));
        var later = await h.LoopBeatAsync("here:/orphan", null);

        Assert.Empty(later.Drives!);
        Assert.Equal(["AER"], (await h.LoopBeatAsync("here:/stranger", stranger)).Drives);
    }

    [Fact]
    public async Task MembershipChanges_MoveTheProjectOnTheNextBeat()
    {
        var h = await NewAsync(wall: true);
        await h.BindRepositoryAsync("https://example.com/o/r");
        var owner = h.Actors.AddPerson("Owner");
        var stranger = h.Actors.AddPerson("Stranger");
        await h.AddMemberAsync(owner.Id, ProjectMemberRole.Owner);

        await h.LoopBeatAsync("here:/owner", owner);
        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty((await h.LoopBeatAsync("here:/stranger", stranger)).Drives!);

        // The stranger becomes an approver, but the owner's runner still holds it.
        await h.AddMemberAsync(stranger.Id, ProjectMemberRole.Approver);
        Assert.Empty((await h.LoopBeatAsync("here:/stranger", stranger)).Drives!);

        // The owner's runner goes quiet, and the approver's takes over.
        h.Time.Advance(TimeSpan.FromSeconds(Horizon));
        Assert.Equal(["AER"], (await h.LoopBeatAsync("here:/stranger", stranger)).Drives);

        // Removed again, they lose it on the very next beat.
        await h.RemoveMemberAsync(stranger.Id);
        Assert.Empty((await h.LoopBeatAsync("here:/stranger", stranger)).Drives!);
    }

    // ---- The seed ----

    [Fact]
    public async Task TheFirstHeartbeat_SeedsTheBoundsTheProcessStartedWith()
    {
        var h = await NewAsync();

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Under: "AER-930", MaxRuns: 12, MaxSpend: 40m, UntilAt: Now.AddHours(6),
            MaxTokens: 2_000_000, MaxTokensPerHour: 200_000));

        var runner = await h.OneAsync();
        Assert.Equal("AER-930", runner.Under);
        Assert.Equal(12, runner.MaxRuns);
        Assert.Equal(40m, runner.MaxSpend);
        Assert.Equal(Now.AddHours(6), runner.UntilAt);
        Assert.Equal(2_000_000, runner.MaxTokens);
        Assert.Equal(200_000, runner.MaxTokensPerHour);
    }

    [Fact]
    public async Task ALaterHeartbeat_NeverSeedsOverWhatAPersonSet()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(MaxRuns: 12, MaxSpend: 40m));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3", MaxSpend: "5"));

        // A restart sends the flags it was started with all over again. If that
        // re-seeded, an edit made at midnight would be undone by the loop's own
        // half-hourly restart - which is the failure this rule exists for.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(MaxRuns: 12, MaxSpend: 40m));

        var runner = await h.OneAsync();
        Assert.Equal(3, runner.MaxRuns);
        Assert.Equal(5m, runner.MaxSpend);
    }

    [Fact]
    public async Task AFreshLoopBeat_WritesAllFourBoundsOntoARowThatHasNone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Under: "AER-930", MaxRuns: 3, MaxSpend: 20m, UntilAt: Now.AddHours(6), Fresh: true));

        var runner = await h.OneAsync();
        Assert.Equal("AER-930", runner.Under);
        Assert.Equal(3, runner.MaxRuns);
        Assert.Equal(20m, runner.MaxSpend);
        Assert.Equal(Now.AddHours(6), runner.UntilAt);
    }

    [Fact]
    public async Task AFreshLoopBeat_OverwritesWhatAPersonSet()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxSpend: "50"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxSpend: 20m, Fresh: true));

        Assert.Equal(20m, (await h.OneAsync()).MaxSpend);
    }

    [Fact]
    public async Task AFreshLoopBeat_OverwritesWhatAPersonSet_TokenBounds()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500000", MaxTokensPerHour: "50000"));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", MaxTokens: 2_000_000, MaxTokensPerHour: 200_000, Fresh: true));

        var runner = await h.OneAsync();
        Assert.Equal(2_000_000, runner.MaxTokens);
        Assert.Equal(200_000, runner.MaxTokensPerHour);
    }

    [Fact]
    public async Task AFreshLoopBeat_WithNoBounds_ClearsAllFour()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Under: "AER-930", MaxRuns: 12, MaxSpend: 40m, UntilAt: Now.AddHours(6)));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxRuns: 0, MaxSpend: -1m, Fresh: true));

        var runner = await h.OneAsync();
        Assert.Null(runner.Under);
        Assert.Null(runner.MaxRuns);
        Assert.Null(runner.MaxSpend);
        Assert.Null(runner.UntilAt);
    }

    [Fact]
    public async Task AFreshLoopBeat_WithNoBounds_ClearsTheTokenBoundsToo()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", MaxTokens: 2_000_000, MaxTokensPerHour: 200_000));

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxTokens: 0, MaxTokensPerHour: -1, Fresh: true));

        var runner = await h.OneAsync();
        Assert.Null(runner.MaxTokens);
        Assert.Null(runner.MaxTokensPerHour);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task ALoopBeat_ThatIsNotFresh_LeavesWhatAPersonSetAlone(bool? fresh)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxRuns: 12, MaxSpend: 40m));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3", MaxSpend: "5"));

        // A supervisor restart: the same flags again, and no word that it is new.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxRuns: 12, MaxSpend: 40m, Fresh: fresh));

        var runner = await h.OneAsync();
        Assert.Equal(3, runner.MaxRuns);
        Assert.Equal(5m, runner.MaxSpend);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task ALoopBeat_ThatIsNotFresh_LeavesWhatAPersonSetAlone_TokenBounds(bool? fresh)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxTokens: 2_000_000, MaxTokensPerHour: 200_000));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500000", MaxTokensPerHour: "50000"));

        // A supervisor restart: the same flags again, and no word that it is new.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", MaxTokens: 2_000_000, MaxTokensPerHour: 200_000, Fresh: fresh));

        var runner = await h.OneAsync();
        Assert.Equal(500_000, runner.MaxTokens);
        Assert.Equal(50_000, runner.MaxTokensPerHour);
    }

    [Fact]
    public async Task AOnceBeat_EvenIfFresh_LeavesTheBoundsAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxRuns: 12, MaxSpend: 40m));

        // `hatch work` shares the loop's runner name and carries no flags.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Fresh: true));

        var runner = await h.OneAsync();
        Assert.Equal(12, runner.MaxRuns);
        Assert.Equal(40m, runner.MaxSpend);
    }

    [Fact]
    public async Task AOnceBeat_EvenIfFresh_LeavesTheTokenBoundsAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", MaxTokens: 2_000_000, MaxTokensPerHour: 200_000));

        // `hatch work` shares the loop's runner name and carries no flags.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Fresh: true));

        var runner = await h.OneAsync();
        Assert.Equal(2_000_000, runner.MaxTokens);
        Assert.Equal(200_000, runner.MaxTokensPerHour);
    }

    [Fact]
    public async Task AFreshStandbyLoopBeat_OnANewRow_WritesItPaused()
    {
        var h = await NewAsync();

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Standby: true));

        Assert.Equal("paused", instruction.State);
        Assert.Equal("paused", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AFreshStandbyLoopBeat_PausesARunningRow_AndAnswersPaused()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal("running", (await h.OneAsync()).State);

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Standby: true));

        Assert.Equal("paused", instruction.State);
        Assert.Equal("paused", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AFreshStandbyLoopBeat_PausesAStoppingRow()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "stopping"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Standby: true));

        Assert.Equal("paused", instruction.State);
        Assert.Equal("paused", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AStandbyLoopBeat_ThatIsNotFresh_LeavesTheStateAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        // A supervisor restart of a loop that was started on standby long ago.
        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Standby: true));

        Assert.Equal("running", instruction.State);
        Assert.Equal("running", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AFreshLoopBeat_WithoutStandby_LeavesAPausedRowPaused()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Fresh: true));

        Assert.Equal("paused", instruction.State);
        Assert.Equal("paused", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AOnceBeat_EvenIfFreshAndStandby_LeavesTheStateAlone()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Fresh: true, Standby: true));

        Assert.Equal("running", instruction.State);
        Assert.Equal("running", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task AOnceBeat_OnANewRow_WritesItRunning_EvenIfStandby()
    {
        var h = await NewAsync();

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once", Fresh: true, Standby: true));

        Assert.Equal("running", instruction.State);
    }

    [Fact]
    public async Task AHeartbeat_NeverWritesTheState()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "stopping"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        // It reads the instruction back rather than resetting it: a runner that
        // could un-stop itself by saying hello is a runner nobody can stop.
        Assert.Equal("stopping", instruction.State);
        Assert.Equal("stopping", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task TheKind_FollowsWhicheverCommandIsRunningNow()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        // One checkout runs both commands. A row that remembered the loop would
        // offer buttons for a process that ended an hour ago.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));

        Assert.Equal("once", (await h.OneAsync()).Kind);
    }

    // ---- What the board asks for ----

    [Fact]
    public async Task TheThreeStates_AreTheOnesTheLoopKnows()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        foreach (var state in EfHatchRunner.States)
        {
            Assert.Equal(state, (await h.PatchAsync(Runner, new RunnerPatchRequest(State: state))).State);
            Assert.Equal(state, (await h.BeatAsync(Runner, new RunnerHeartbeatRequest())).State);
        }
    }

    [Fact]
    public async Task AStateNobodyImplements_IsRefusedInWords()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(State: "halt"), default);

        Assert.Equal(
            "a runner is running, paused, stopping - not \"halt\"",
            Reason(refusal.Result));
    }

    [Fact]
    public async Task TheBounds_AreFoldedIntoWhatTheLoopReadsBack()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        await h.PatchAsync(Runner, new RunnerPatchRequest(
            Under: epic.Key.ToLowerInvariant(), MaxRuns: "12", MaxSpend: "40.00", UntilAt: "2026-09-09T06:00:00Z"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(epic.Key, instruction.Under);
        Assert.Equal(12, instruction.MaxRuns);
        Assert.Equal(40m, instruction.MaxSpend);
        Assert.Equal(new DateTimeOffset(2026, 9, 9, 6, 0, 0, TimeSpan.Zero), instruction.UntilAt);
    }

    [Fact]
    public async Task AnAbsentFieldLeavesOneAloneAndAnEmptyOneTakesItOff()
    {
        var h = await NewAsync();
        var epic = await h.FileAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        await h.PatchAsync(Runner, new RunnerPatchRequest(
            Under: epic.Key, MaxRuns: "12", MaxSpend: "40", UntilAt: "2026-09-09T06:00:00Z"));

        var still = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));
        Assert.Equal(epic.Key, still.Under);
        Assert.Equal(12, still.MaxRuns);

        var cleared = await h.PatchAsync(Runner, new RunnerPatchRequest(
            Under: "", MaxRuns: "", MaxSpend: "", UntilAt: ""));

        // The tri-state, all the way through: a cap taken off is a loop with no
        // cap, which a nullable number could not have said.
        Assert.Null(cleared.Under);
        Assert.Null(cleared.MaxRuns);
        Assert.Null(cleared.MaxSpend);
        Assert.Null(cleared.UntilAt);
    }

    [Fact]
    public async Task TheTokenBounds_AreFoldedIntoWhatTheLoopReadsBack()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500k", MaxTokensPerHour: "2M"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        Assert.Equal(500_000, instruction.MaxTokens);
        Assert.Equal(2_000_000, instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Equal(500_000, row.MaxTokens);
        Assert.Equal(2_000_000, row.MaxTokensPerHour);
        Assert.Equal("runner", row.MaxTokensSource);
        Assert.Equal("runner", row.MaxTokensPerHourSource);
    }

    // ---- The site defaults, read by every route that answers ----

    [Fact]
    public async Task ASiteDefault_ReachesARunnerWithNoCap_OnItsBeatAndItsRow()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000, defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(300_000, instruction.MaxTokens);
        Assert.Equal(1_000_000, instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Equal(300_000, row.MaxTokens);
        Assert.Equal(1_000_000, row.MaxTokensPerHour);
        Assert.Equal("default", row.MaxTokensSource);
        Assert.Equal("default", row.MaxTokensPerHourSource);

        // Read, never written: the row still has no cap of its own.
        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task ARunnersOwnCap_BeatsTheSiteDefault()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000, defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500k", MaxTokensPerHour: "2M"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(500_000, instruction.MaxTokens);
        Assert.Equal(2_000_000, instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Equal(500_000, row.MaxTokens);
        Assert.Equal(2_000_000, row.MaxTokensPerHour);
        Assert.Equal("runner", row.MaxTokensSource);
        Assert.Equal("runner", row.MaxTokensPerHourSource);
    }

    [Fact]
    public async Task NeitherADefaultNorACap_IsNoCap()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Null(instruction.MaxTokens);
        Assert.Null(instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Null(row.MaxTokens);
        Assert.Null(row.MaxTokensPerHour);
        Assert.Equal("none", row.MaxTokensSource);
        Assert.Equal("none", row.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task OneFieldOwnAndTheOtherDefaulted_AnswersMixedSources()
    {
        var h = await NewAsync(defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500k"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(500_000, instruction.MaxTokens);
        Assert.Equal(1_000_000, instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Equal(500_000, row.MaxTokens);
        Assert.Equal(1_000_000, row.MaxTokensPerHour);
        Assert.Equal("runner", row.MaxTokensSource);
        Assert.Equal("default", row.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Equal(500_000, stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task OnlyAPerHourDefault_LeavesTheOtherFieldUncapped()
    {
        var h = await NewAsync(defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Null(instruction.MaxTokens);
        Assert.Equal(1_000_000, instruction.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Null(row.MaxTokens);
        Assert.Equal(1_000_000, row.MaxTokensPerHour);
        Assert.Equal("none", row.MaxTokensSource);
        Assert.Equal("default", row.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task ClearingTheDefault_TakesTheCapOffAtTheNextBeat_WithTheRowsUnwritten()
    {
        var site = new MutableSiteSettings { MaxTokens = 300_000, MaxTokensPerHour = 1_000_000 };
        var h = await NewAsync(siteSettings: site);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var under = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(300_000, under.MaxTokens);
        Assert.Equal(1_000_000, under.MaxTokensPerHour);

        site.MaxTokens = null;
        site.MaxTokensPerHour = null;

        var after = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Null(after.MaxTokens);
        Assert.Null(after.MaxTokensPerHour);

        var row = await h.OneAsync();
        Assert.Null(row.MaxTokens);
        Assert.Null(row.MaxTokensPerHour);
        Assert.Equal("none", row.MaxTokensSource);
        Assert.Equal("none", row.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task ClearingARunnersOwnCap_HandsItBackToTheDefault_ItDoesNotUncapIt()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000, defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500k", MaxTokensPerHour: "2M"));

        var cleared = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "", MaxTokensPerHour: ""));

        Assert.Equal(300_000, cleared.MaxTokens);
        Assert.Equal(1_000_000, cleared.MaxTokensPerHour);
        Assert.Equal("default", cleared.MaxTokensSource);
        Assert.Equal("default", cleared.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task PatchRunner_AnswersTheDefaultOnARunnerWithNoCap()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal(300_000, patched.MaxTokens);
        Assert.Equal("default", patched.MaxTokensSource);
        Assert.Null(patched.MaxTokensPerHour);
        Assert.Equal("none", patched.MaxTokensPerHourSource);
    }

    [Fact]
    public async Task PostRunnerOrder_AnswersTheDefaultOnItsRow()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000, defaultMaxTokensPerHour: 1_000_000);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var ordered = await h.OrderAsync(Runner, new RunnerOrderRequest("pass"));

        Assert.Equal(300_000, ordered.MaxTokens);
        Assert.Equal(1_000_000, ordered.MaxTokensPerHour);
        Assert.Equal("default", ordered.MaxTokensSource);
        Assert.Equal("default", ordered.MaxTokensPerHourSource);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task TheFirstEverBeat_AnswersTheDefault()
    {
        var h = await NewAsync(defaultMaxTokens: 300_000, defaultMaxTokensPerHour: 1_000_000);

        var instruction = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal(300_000, instruction.MaxTokens);
        Assert.Equal(1_000_000, instruction.MaxTokensPerHour);

        var stored = await h.RowAsync();
        Assert.Null(stored.MaxTokens);
        Assert.Null(stored.MaxTokensPerHour);
    }

    [Fact]
    public async Task AnAbsentTokenFieldLeavesOneAloneAndAnEmptyOneTakesItOff()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "500k", MaxTokensPerHour: "2M"));

        var still = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));
        Assert.Equal(500_000, still.MaxTokens);
        Assert.Equal(2_000_000, still.MaxTokensPerHour);

        var cleared = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxTokens: "", MaxTokensPerHour: ""));
        Assert.Null(cleared.MaxTokens);
        Assert.Null(cleared.MaxTokensPerHour);
        Assert.Equal("none", cleared.MaxTokensSource);
        Assert.Equal("none", cleared.MaxTokensPerHourSource);
    }

    [Fact]
    public async Task ARefusedFieldWritesNothingAtAll()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(
            Runner, new RunnerPatchRequest(State: "paused", MaxSpend: "lots"), default);

        Assert.Contains("--max-spend takes an amount", Reason(refusal.Result), StringComparison.Ordinal);

        // The good half of a bad request is not half-applied.
        Assert.Equal("running", (await h.OneAsync()).State);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("lots")]
    public async Task ARefusedMaxTokens_WritesNothingAtAll(string sent)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(
            Runner, new RunnerPatchRequest(State: "paused", MaxTokens: sent), default);

        Assert.Contains(
            $"--max-tokens takes a token count, like 500k or 2M - not \"{sent}\"",
            Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Equal("running", (await h.OneAsync()).State);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("lots")]
    public async Task ARefusedMaxTokensPerHour_WritesNothingAtAll(string sent)
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(
            Runner, new RunnerPatchRequest(State: "paused", MaxTokensPerHour: sent), default);

        Assert.Contains(
            $"--max-tokens-per-hour takes a token count, like 500k or 2M - not \"{sent}\"",
            Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Equal("running", (await h.OneAsync()).State);
    }

    [Fact]
    public async Task ABareDate_IsRefusedBecauseAStopHourIsAnInstant()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(UntilAt: "2026-09-09"), default);

        Assert.Contains("--until takes an instant", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SomethingThatIsNotAnIssueKey_IsNotAScope()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Under: "the epic"), default);

        Assert.Contains("--under names an issue", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunnerNobodyHasEverSeen_IsNotSomethingToPatch()
    {
        var h = await NewAsync();

        var refusal = await h.Runners.PatchRunner("nowhere:/tree", new RunnerPatchRequest(State: "paused"), default);

        // The table records what has spoken to this Hatch. Typing a hostname
        // into a URL does not make a runner.
        Assert.IsType<NotFoundResult>(refusal.Result);
    }

    // ---- The order ----

    [Fact]
    public async Task AnOrder_RoundTripsThroughOneLoopHeartbeatAndIsGoneByTheNext()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var issue = await h.FileAsync();

        var ordered = await h.OrderAsync(Runner, new RunnerOrderRequest("work", issue.Key));
        Assert.Equal("work", ordered.Order!.Kind);
        Assert.Equal(issue.Key, ordered.Order.Key);
        Assert.Equal("Nathan", ordered.Order.By);

        var first = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal("work", first.Order!.Kind);
        Assert.Equal(issue.Key, first.Order.Key);
        Assert.Equal("Nathan", first.Order.By);

        var second = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Null(second.Order);
        Assert.Null((await h.OneAsync()).Order);
    }

    [Fact]
    public async Task AOnceBeat_LeavesAPendingOrderInPlace()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.OrderAsync(Runner, new RunnerOrderRequest("pass"));

        // Touch overwrites row.Kind, and a `hatch work` beat beside a loop
        // shares this runner's name - it must not swallow the order meant
        // for the loop's own next pass.
        var once = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));
        Assert.Null(once.Order);

        Assert.Equal("pass", (await h.OneAsync()).Order!.Kind);

        var loop = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal("pass", loop.Order!.Kind);
    }

    [Fact]
    public async Task OrderingWork_WritesTheOrderedEventWithTheActorAndPayload()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var issue = await h.FileAsync();

        await h.OrderAsync(Runner, new RunnerOrderRequest("work", issue.Key));

        var last = Assert.Single(await h.EventsAsync(issue.Key), e => e.Kind == EfHatchIssueEvent.Ordered);
        Assert.Equal("Nathan", last.Actor);
        Assert.Contains(Runner, last.Payload);
        Assert.Contains("Nathan", last.Payload);
    }

    [Fact]
    public async Task OrderingAPass_WritesNoIssueEvent_ThereIsNoIssueToWriteItOn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var ordered = await h.OrderAsync(Runner, new RunnerOrderRequest("pass"));

        Assert.Equal("pass", ordered.Order!.Kind);
        Assert.Null(ordered.Order.Key);
    }

    [Fact]
    public async Task AKindNobodyImplements_Is400WithTheSentence()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("sleep"), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("an order is work, pass", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkWithNoKey_Is400WithTheSentence()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("work"), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("work names an issue", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkWithAKeyThatIsNotAnIssueKey_Is400WithTheSentence()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("work", "the epic"), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("work names an issue", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkNamingAnIssueThatDoesNotExist_Is404WithTheSentence()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("work", "AER-999"), default);

        Assert.Equal(404, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("AER-999", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AOnceRunner_RefusesAnOrderItWillNeverReadBack()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "once"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("single increment", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStoppingRunner_RefusesAnotherOrder()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "stopping"));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("stopping", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStandingOrder_RefusesASecondUntilItIsWithdrawn()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var issue = await h.FileAsync();
        await h.OrderAsync(Runner, new RunnerOrderRequest("work", issue.Key));

        var refusal = await h.Runners.PostRunnerOrder(Runner, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        var reason = Reason(refusal.Result);
        Assert.Contains("work", reason, StringComparison.Ordinal);
        Assert.Contains(issue.Key, reason, StringComparison.Ordinal);
        Assert.Contains("withdraw it first", reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteOnAnUnorderedRow_Is204AndWritesNothing()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var seenAt = (await h.RowAsync()).LastSeenAt;

        var result = await h.WithdrawAsync(Runner);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(seenAt, (await h.RowAsync()).LastSeenAt);
    }

    [Fact]
    public async Task DeleteOnAnOrderedRow_Is204AndClearsIt()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        await h.OrderAsync(Runner, new RunnerOrderRequest("pass"));

        var result = await h.WithdrawAsync(Runner);

        Assert.IsType<NoContentResult>(result);
        Assert.Null((await h.OneAsync()).Order);
        Assert.Null((await h.RowAsync()).OrderKind);
    }

    [Fact]
    public async Task GetRunnersAndPatchRunner_AgreeWithTheRunnersOwnOrder()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var issue = await h.FileAsync();
        var ordered = await h.OrderAsync(Runner, new RunnerOrderRequest("work", issue.Key));

        var listed = await h.OneAsync();
        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal(ordered.Order, listed.Order);
        Assert.Equal(ordered.Order, patched.Order);
    }

    // ---- Who may press ----

    [Fact]
    public async Task AnOwnersRunner_IsControllableByItsOwner()
    {
        var h = await NewAsync(wall: true);
        await h.LoopBeatAsync(Runner, new Actor(ActorKind.Person, h.PersonId, "Nathan"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal("paused", patched.State);
    }

    [Fact]
    public async Task ADifferentUsersRunner_Is403WithTheSentence()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(State: "paused"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("Alice", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Contains(Runner, Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAdmin_ControlsAnyonesRunner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal("paused", patched.State);
    }

    [Fact]
    public async Task ARunnerThatBelongsToNobody_IsOpenToAnyUser()
    {
        var h = await NewAsync(wall: true);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal("paused", patched.State);
    }

    [Fact]
    public async Task WithTheWallOff_AMismatchedOwner_StillControlsIt()
    {
        var h = await NewAsync();
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Equal("paused", patched.State);
    }

    [Fact]
    public async Task GetRunners_AnswersForAndCanControl()
    {
        var h = await NewAsync(wall: true);
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);
        await h.LoopBeatAsync("here:/checkouts/two", null);

        var rows = await h.ListAsync();

        var owned = Assert.Single(rows, r => r.Name == Runner);
        Assert.Equal("Alice", owned.For);
        Assert.False(owned.CanControl);

        var open = Assert.Single(rows, r => r.Name == "here:/checkouts/two");
        Assert.Null(open.For);
        Assert.True(open.CanControl);
    }

    [Fact]
    public async Task GetRunners_AnswersYours()
    {
        var h = await NewAsync(wall: true);
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, new Actor(ActorKind.Person, h.PersonId, "Nathan"));
        await h.LoopBeatAsync("here:/checkouts/alice", alice);
        await h.LoopBeatAsync("here:/checkouts/nobody", null);

        var rows = await h.ListAsync();

        Assert.True(Assert.Single(rows, r => r.Name == Runner).Yours);
        Assert.False(Assert.Single(rows, r => r.Name == "here:/checkouts/alice").Yours);
        Assert.False(Assert.Single(rows, r => r.Name == "here:/checkouts/nobody").Yours);
    }

    [Fact]
    public async Task GetRunners_WithTheWallOff_EveryRowIsYours()
    {
        var h = await NewAsync();
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);
        await h.LoopBeatAsync("here:/checkouts/nobody", null);

        var rows = await h.ListAsync();

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(r.Yours));
    }

    [Fact]
    public async Task GetRunners_AnAdminOverSomeoneElsesRow_CanControlButIsNotYours()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.LoopBeatAsync(Runner, alice);

        var row = Assert.Single(await h.ListAsync());

        Assert.True(row.CanControl);
        Assert.False(row.Yours);
    }

    [Fact]
    public async Task GetRunners_AKeyWithTheWallOn_OwnsNothing()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");

        // Seeded directly rather than beaten: a key-bearing beat now lands as
        // a session of the caller's own key (HA-2166), not a LegacyRunners row
        // under either of these names.
        h.Db.LegacyRunners.Add(Renamed(Runner, alice.Id, where: Runner));
        h.Db.LegacyRunners.Add(Renamed("here:/checkouts/nobody", null, where: "here:/checkouts/nobody"));
        await h.Db.SaveChangesAsync();

        var rows = await h.ListAsync();

        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.False(r.Yours));
    }

    [Fact]
    public async Task PatchRunner_AnswersYours()
    {
        var h = await NewAsync(wall: true);
        await h.LoopBeatAsync(Runner, new Actor(ActorKind.Person, h.PersonId, "Nathan"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.True(patched.Yours);
    }

    [Fact]
    public async Task PostRunnerOrder_AnswersYours()
    {
        var h = await NewAsync(wall: true);
        await h.LoopBeatAsync(Runner, new Actor(ActorKind.Person, h.PersonId, "Nathan"));

        var ordered = await h.OrderAsync(Runner, new RunnerOrderRequest("pass"));

        Assert.True(ordered.Yours);
    }

    // ---- Who sees which runner ----

    /// <summary>
    /// Three rows: Alice's, Bob's, and nobody's, seeded directly rather than
    /// beaten - a key-bearing beat now lands as a session rather than a
    /// LegacyRunners row under the name it was given (HA-2166), so a caller
    /// that is a key can no longer produce three differently-named rows this
    /// way. <c>LastSeenAt</c> still steps 10 seconds apart, the order
    /// <see cref="WithTheWallOff_EveryRunnerIsVisible"/> and its siblings read.
    /// </summary>
    private static async Task SeedThreeAsync(Harness h)
    {
        var alice = h.Actors.AddPerson("Alice");
        var bob = h.Actors.AddPerson("Bob");

        var aliceRow = Renamed("here:/checkouts/alice", alice.Id, where: "here:/checkouts/alice");
        aliceRow.LastSeenAt = Now;
        var bobRow = Renamed("here:/checkouts/bob", bob.Id, where: "here:/checkouts/bob");
        bobRow.LastSeenAt = Now.AddSeconds(10);
        var nobodyRow = Renamed("here:/checkouts/nobody", null, where: "here:/checkouts/nobody");
        nobodyRow.LastSeenAt = Now.AddSeconds(20);

        h.Db.LegacyRunners.AddRange(aliceRow, bobRow, nobodyRow);
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task WithTheWallOff_EveryRunnerIsVisible()
    {
        var h = await NewAsync(program: true, keyOwner: PersonRole.User);
        await SeedThreeAsync(h);

        var rows = await h.ListAsync();

        Assert.Equal(["here:/checkouts/nobody", "here:/checkouts/bob", "here:/checkouts/alice"], rows.Select(r => r.Name));
    }

    [Fact]
    public async Task APersonCalling_SeesEveryRunner()
    {
        var h = await NewAsync(wall: true);
        await SeedThreeAsync(h);

        var rows = await h.ListAsync();

        Assert.Equal(["here:/checkouts/nobody", "here:/checkouts/bob", "here:/checkouts/alice"], rows.Select(r => r.Name));
    }

    [Fact]
    public async Task AnAdminsKey_SeesEveryRunner()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.Admin);
        await SeedThreeAsync(h);

        var rows = await h.ListAsync();

        Assert.Equal(["here:/checkouts/nobody", "here:/checkouts/bob", "here:/checkouts/alice"], rows.Select(r => r.Name));
    }

    [Fact]
    public async Task AUsersKey_SeesOnlyItsOwnersRunner()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        await SeedThreeAsync(h);

        h.Actors.AddPerson("Owner", h.PersonId);
        h.Db.LegacyRunners.Add(Renamed("here:/checkouts/owner", h.PersonId, where: "here:/checkouts/owner"));
        await h.Db.SaveChangesAsync();
        h.Actors.Principal = new Actor(ActorKind.Person, h.PersonId, "Owner");

        var rows = await h.ListAsync();

        var owned = Assert.Single(rows);
        Assert.Equal("here:/checkouts/owner", owned.Name);
        Assert.Equal("Owner", owned.For);
    }

    [Fact]
    public async Task AUsersKey_WithNoPrincipal_SeesOnlyTheOwnerlessRunner()
    {
        var h = await NewAsync(wall: true, program: true);
        await SeedThreeAsync(h);
        h.Actors.Principal = null;

        var rows = await h.ListAsync();

        Assert.Equal(["here:/checkouts/nobody"], rows.Select(r => r.Name));
    }

    [Fact]
    public async Task NoIdentityAtAll_SeesOnlyTheOwnerlessRunner()
    {
        var h = await NewAsync(wall: true, nobody: true);
        await SeedThreeAsync(h);

        var rows = await h.ListAsync();

        Assert.Equal(["here:/checkouts/nobody"], rows.Select(r => r.Name));
    }

    // ---- The edge that is cut ----

    [Fact]
    public async Task SettingWhatARunnerMaySpend_IsClosedToAKey()
    {
        var h = await NewAsync(program: true);

        // Seeded directly rather than beaten: a key-bearing beat now lands as
        // a session, not a LegacyRunners row under this name (HA-2166) - the
        // refusal under test is NotAPerson's, read before any row lookup, so
        // the row just needs to exist for OneAsync to find.
        h.Db.LegacyRunners.Add(Renamed(Runner, null));
        await h.Db.SaveChangesAsync();

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxSpend: "1000"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Null((await h.OneAsync()).MaxSpend);
    }

    [Fact]
    public async Task SettingWhatARunnerMayTokenSpend_IsClosedToAKey()
    {
        var h = await NewAsync(program: true);
        h.Db.LegacyRunners.Add(Renamed(Runner, null));
        await h.Db.SaveChangesAsync();

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxTokens: "2M"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Null((await h.OneAsync()).MaxTokens);
    }

    [Fact]
    public async Task SettingARunnersTags_IsClosedToAKey()
    {
        var h = await NewAsync(program: true);
        h.Db.LegacyRunners.Add(Renamed(Runner, null));
        await h.Db.SaveChangesAsync();

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Tags: ["gpu"]), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Null((await h.RowAsync()).Tags);
    }

    [Fact]
    public void TheThreeRoutes_AcceptKeysTheWayTheClaimAndThePlaybookDo()
    {
        // The heartbeat and the read are a dispatcher's - a runner that could
        // not say it was alive would leave a page that could only be empty. The
        // write is a person's, because it is the budget.
        Assert.True(Guard(nameof(RunnersController.Heartbeat))!.AcceptKey);
        Assert.True(Guard(nameof(RunnersController.GetRunners))!.AcceptKey);
        Assert.True(Guard(nameof(RunnersController.GetRunner))!.AcceptKey);

        var patch = Guard(nameof(RunnersController.PatchRunner));
        Assert.NotNull(patch);
        Assert.False(patch.AcceptKey);

        // A refusal only narrows what a runner is told to run, never raises a
        // bound - the one write on this controller a key may take on itself.
        Assert.True(Guard(nameof(RunnersController.PutRefusedModels))!.AcceptKey);

        // And no class-level attribute for the PATCH to inherit a key acceptance from.
        Assert.Empty(typeof(RunnersController).GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false));
    }

    private static RequireRoleAttribute? Guard(string method) =>
        typeof(RunnersController).GetMethod(method)!
            .GetCustomAttributes(typeof(RequireRoleAttribute), inherit: false)
            .Cast<RequireRoleAttribute>()
            .SingleOrDefault();

    // ---- The key is the runner ----

    [Fact]
    public async Task AKeyWithNoBeat_IsListed_AsThoughItHadJustStarted_ButNotInLive()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("here:/checkouts/fresh");

        var row = Assert.Single(await h.ListAllAsync());
        Assert.Equal("here:/checkouts/fresh", row.Name);
        Assert.Equal(RunnerKinds.Loop, row.Kind);
        Assert.Equal(RunnerStates.Running, row.State);
        Assert.Equal(key.Id, row.ApiKeyId);
        Assert.Equal(key.Prefix, row.Prefix);
        Assert.Equal(key.CreatedAt, row.CreatedAt);
        Assert.Null(row.RevokedAt);

        Assert.Empty(await h.ListAsync());
    }

    [Fact]
    public async Task ARevokedKey_IsStillListed_WithRevokedAt()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("here:/checkouts/gone");
        await h.RevokeKeyAsync(key.Id);

        var row = Assert.Single(await h.ListAllAsync());
        Assert.NotNull(row.RevokedAt);
    }

    [Fact]
    public async Task ABeatWithNoKey_IsListed_WithEveryKeyFieldNull()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.OneAsync();
        Assert.Null(row.ApiKeyId);
        Assert.Null(row.Prefix);
        Assert.Null(row.CreatedAt);
        Assert.Null(row.LastUsedAt);
        Assert.Null(row.RevokedAt);
    }

    [Fact]
    public async Task Live_DropsAKeyOnlyRunnerAndAnAgedBeat()
    {
        var h = await NewAsync();
        await h.AddKeyAsync("here:/checkouts/keyonly");
        await h.BeatAsync("here:/checkouts/aged", new RunnerHeartbeatRequest());

        h.Time.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
        await h.BeatAsync("here:/checkouts/fresh", new RunnerHeartbeatRequest());

        Assert.Equal(["here:/checkouts/fresh"], (await h.ListAsync()).Select(r => r.Name));
        Assert.Equal(3, (await h.ListAllAsync()).Count);
    }

    /// <summary>
    /// A key whose only session the sweep ended, a minute past the horizon, and whose last call was
    /// <paramref name="usedAgo"/> before now. Another key is minted last so the controller reads the stored use.
    /// </summary>
    private static async Task<EfApiKey> QuietKeyAsync(Harness h, string name, TimeSpan usedAgo, bool revoke = false)
    {
        var key = await h.AddKeyAsync(name);
        var session = NewSession(key.Id, Now, Runner);
        session.EndedAt = Now;
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));

        var stored = await h.CoreDb.ApiKeys.SingleAsync(k => k.Id == key.Id);
        stored.LastUsedAt = h.Time.GetUtcNow() - usedAgo;
        await h.CoreDb.SaveChangesAsync();
        if (revoke) await h.RevokeKeyAsync(key.Id);
        else await h.AddKeyAsync("bystander-" + name);
        return key;
    }

    [Fact]
    public async Task Quiet_ListsAKeyWhoseSessionEndedAndWhoseKeyCalledWithinTheBound_AndLiveAloneDoesNot()
    {
        var h = await NewAsync();
        var key = await QuietKeyAsync(h, "quiet-loop", TimeSpan.FromSeconds(10));

        Assert.Empty(await h.ListAsync());
        var row = Assert.Single(await h.ListQuietAsync());
        Assert.Equal(key.Name, row.Name);
        Assert.Equal(Now, row.LastSeenAt);
        Assert.True(row.LastUsedAt > row.LastSeenAt);
        Assert.Equal(Horizon, row.GoneAfterSeconds);
    }

    [Fact]
    public async Task Quiet_DropsAKeyWhoseLastCallIsPastTheBound()
    {
        var h = await NewAsync();
        await QuietKeyAsync(h, "silent", TimeSpan.FromSeconds(Horizon + 1));

        Assert.Empty(await h.ListQuietAsync());
    }

    [Fact]
    public async Task Quiet_DropsARevokedKeyThatCalledWithinTheBound()
    {
        var h = await NewAsync();
        await QuietKeyAsync(h, "revoked", TimeSpan.FromSeconds(10), revoke: true);

        Assert.Empty(await h.ListQuietAsync());
    }

    [Fact]
    public async Task Quiet_DropsAKeyThatNeverCalled_AndABeatWithNoKey()
    {
        var h = await NewAsync();
        await h.AddKeyAsync("never-called");
        await h.BeatAsync("here:/checkouts/aged", new RunnerHeartbeatRequest());

        h.Time.Advance(TimeSpan.FromHours(2) + TimeSpan.FromSeconds(1));
        await h.BeatAsync("here:/checkouts/fresh", new RunnerHeartbeatRequest());

        Assert.Equal(["here:/checkouts/fresh"], (await h.ListQuietAsync()).Select(r => r.Name));
    }

    [Fact]
    public async Task AConfigRow_OverridesTheBeatsOwnBoundsAndTags()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Under: "AER-1", MaxRuns: 5, Tags: ["from-beat"]));
        var key = await h.AddKeyAsync(Runner);

        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig
        {
            ApiKeyId = key.Id,
            Tags = RunnerTagColumn.Write(["from-config"]),
            Under = "AER-2",
            MaxRuns = 40,
            MaxSpend = 12.5m,
            MaxTokens = 1000,
            MaxTokensPerHour = 100,
            UntilAt = Now.AddDays(1),
            UpdatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var row = await h.OneAsync();
        Assert.Equal(["from-config"], row.Tags);
        Assert.Equal("AER-2", row.Under);
        Assert.Equal(40, row.MaxRuns);
        Assert.Equal(12.5m, row.MaxSpend);
        Assert.Equal(1000, row.MaxTokens);
        Assert.Equal(100, row.MaxTokensPerHour);
        Assert.Equal(Now.AddDays(1), row.UntilAt);
    }

    [Fact]
    public async Task APersonCalling_SeesEveryKeyRunnerToo()
    {
        var h = await NewAsync(wall: true);
        await h.AddKeyAsync("here:/checkouts/owned-key", h.PersonId);
        await h.AddKeyAsync("here:/checkouts/ownerless-key");

        var rows = await h.ListAllAsync();
        Assert.Equal(["here:/checkouts/owned-key", "here:/checkouts/ownerless-key"], rows.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public async Task AnAdminsKey_SeesEveryKeyRunnerToo()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.Admin);
        await h.AddKeyAsync("here:/checkouts/owned-key", Guid.NewGuid());
        await h.AddKeyAsync("here:/checkouts/ownerless-key");

        Assert.Equal(2, (await h.ListAllAsync()).Count);
    }

    [Fact]
    public async Task AUsersKey_SeesOnlyItsOwnersKeyRunner()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        h.Actors.Principal = new Actor(ActorKind.Person, h.PersonId, "Owner");
        await h.AddKeyAsync("here:/checkouts/owned-key", h.PersonId);
        await h.AddKeyAsync("here:/checkouts/someone-elses-key", Guid.NewGuid());

        var owned = Assert.Single(await h.ListAllAsync());
        Assert.Equal("here:/checkouts/owned-key", owned.Name);
    }

    [Fact]
    public async Task AUsersKey_WithNoPrincipal_SeesOnlyTheOwnerlessKeyRunner()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        h.Actors.Principal = null;
        await h.AddKeyAsync("here:/checkouts/owned-key", Guid.NewGuid());
        await h.AddKeyAsync("here:/checkouts/ownerless-key");

        var visible = Assert.Single(await h.ListAllAsync());
        Assert.Equal("here:/checkouts/ownerless-key", visible.Name);
    }

    // ---- Reading one ----

    [Fact]
    public async Task GetRunner_AnswersTheVisibleRowByName()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.GetAsync(Runner);
        Assert.Equal(Runner, row?.Name);
    }

    [Fact]
    public async Task GetRunner_404sForAnUnknownName()
    {
        var h = await NewAsync();

        Assert.Null(await h.GetAsync("nobody:/here"));
    }

    [Fact]
    public async Task GetRunner_404sForAnInvisibleName()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        h.Actors.Principal = null;
        await h.AddKeyAsync("here:/checkouts/owned-key", Guid.NewGuid());

        Assert.Null(await h.GetAsync("here:/checkouts/owned-key"));
    }

    // The merge train's own ask: a loop reads itself to learn whether the board still elects it, and
    // the board's bound. The read must never be what keeps a silent loop looking alive.

    [Fact]
    public async Task GetRunner_OfARunnerWithNoLiveSession_StaysGoneAndNotElected_AndMovesNoLastSeenTime()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync("here:/beat", new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/one", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));
        var rowBefore = await h.Db.LegacyRunners.AsNoTracking().SingleAsync(r => r.Name == "here:/beat");
        var sessionBefore = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();

        var beat = await h.GetAsync("here:/beat");
        var session = await h.GetAsync("session-only");

        Assert.NotNull(beat);
        Assert.Empty(beat.Drives!);
        Assert.Equal(Horizon, beat.GoneAfterSeconds);
        Assert.NotNull(session);
        Assert.Empty(session.Drives!);
        Assert.DoesNotContain(await h.ListAsync(), r => r.Name == "session-only");

        var rowAfter = await h.Db.LegacyRunners.AsNoTracking().SingleAsync(r => r.Name == "here:/beat");
        var sessionAfter = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(rowBefore.LastSeenAt, rowAfter.LastSeenAt);
        Assert.Equal(sessionBefore.LastSeenAt, sessionAfter.LastSeenAt);
    }

    [Fact]
    public async Task GetRunner_AnswersANonAdminKeyItsOwnRunner_SoItsMergingIsNeverStopped()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        var owner = h.Actors.AddPerson("Owner");
        h.Actors.Principal = owner;
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("here:/checkouts/own", owner.Id);
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/checkouts/own", remotes: "git@example.com:o/r.git"));
        await h.Db.SaveChangesAsync();

        var own = await h.GetAsync("here:/checkouts/own");

        Assert.NotNull(own);
        Assert.Equal(Horizon, own.GoneAfterSeconds);
        Assert.NotNull(own.Drives);
    }

    // ---- The states a runner was in ----

    private static async Task<IReadOnlyList<RunnerStateStretchDto>> StretchesAsync(Harness h, string? from = null, string? to = null)
    {
        var (stretches, refusal) = await h.StatesAsync(Runner, from, to);
        Assert.Null(refusal);
        return Assert.IsAssignableFrom<IReadOnlyList<RunnerStateStretchDto>>(stretches);
    }

    private static async Task SeedAsync(Harness h, DateTimeOffset at, string state, string? kind = null)
    {
        h.Db.RunnerStates.Add(new EfHatchRunnerState { Runner = Runner, At = at, State = state, Kind = kind });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task States_DefaultsToTheLastTwentyFourHours()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 7 * 24 * 3600);
        await h.AddKeyAsync(Runner);
        await SeedAsync(h, Now.AddHours(-60), RunnerStateRule.Running);
        await SeedAsync(h, Now.AddHours(-50), RunnerStateRule.Paused);
        await SeedAsync(h, Now.AddHours(-30), RunnerStateRule.Running);
        await SeedAsync(h, Now.AddHours(-2), RunnerStateRule.Paused);

        var stretches = await StretchesAsync(h);

        // The first two stretches ended before the window opened. The one that
        // was open at its start is kept, and begins where it began.
        Assert.Equal(
        [
            new RunnerStateStretchDto(RunnerStateRule.Running, null, Now.AddHours(-30), Now.AddHours(-2)),
            new RunnerStateStretchDto(RunnerStateRule.Paused, null, Now.AddHours(-2), null),
        ],
        stretches);
    }

    [Fact]
    public async Task States_Refuses400ForABoundThatIsNotAnInstant()
    {
        var h = await NewAsync();
        await h.AddKeyAsync(Runner);

        var (stretches, refusal) = await h.StatesAsync(Runner, from: "yesterday");

        Assert.Null(stretches);
        Assert.Equal(RangeBounds.NotAnInstant("yesterday"), refusal);
        Assert.Equal(RangeBounds.NotAnInstant("soon"), (await h.StatesAsync(Runner, to: "soon")).Refusal);
    }

    [Fact]
    public async Task States_Refuses400ForARangeThatEndsBeforeItBegins()
    {
        var h = await NewAsync();
        await h.AddKeyAsync(Runner);

        var (stretches, refusal) = await h.StatesAsync(Runner, from: "2026-09-08T10:00:00Z", to: "2026-09-08T09:00:00Z");

        Assert.Null(stretches);
        Assert.Equal("a range ends before it begins", refusal);
    }

    [Fact]
    public async Task States_404sForAnUnknownName()
    {
        var h = await NewAsync();

        var result = await h.Runners.GetRunnerStates("nobody:/here", default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task States_404sForARunnerTheCallerMayNotSee()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        h.Actors.Principal = null;
        await h.AddKeyAsync("here:/checkouts/owned-key", Guid.NewGuid());

        var result = await h.Runners.GetRunnerStates("here:/checkouts/owned-key", default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task Failures_404sForARunnerTheCallerMayNotSee()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User);
        h.Actors.Principal = null;
        var key = await h.AddKeyAsync("here:/checkouts/owned-key", Guid.NewGuid());
        h.Db.RunnerFailures.Add(new EfHatchRunnerFailure { ApiKeyId = key.Id, Where = "", Kind = "forge", BeganAt = Now, LastReportedAt = Now });
        await h.Db.SaveChangesAsync();

        var result = await h.Runners.GetRunnerFailures("here:/checkouts/owned-key", default);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task Failures_AnswersBothListsNewestFirst_ToTheOwner()
    {
        var h = await NewAsync(wall: true, program: true, keyOwner: PersonRole.User, runnerGoneAfterSeconds: 3600);
        var owner = h.Actors.AddPerson("Owner", h.Caller.Key!.OwnerPersonId);
        h.Actors.Principal = owner;
        var key = await h.AddKeyAsync("here:/checkouts/owned-key", owner.Id);
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, "here:/tree"));

        EfHatchRunnerFailure Row(string where, string kind, int began, int? ended) => new()
        {
            ApiKeyId = key.Id, Where = where, Kind = kind, Why = kind + " said so",
            BeganAt = Now.AddMinutes(began), LastReportedAt = Now.AddMinutes(began), EndedAt = ended is { } e ? Now.AddMinutes(e) : null,
        };

        h.Db.RunnerFailures.AddRange(
            Row("here:/tree", "forge", -30, null), Row("here:/tree", "signing", -10, null),
            Row("here:/tree", "agent-signed-out", -90, -80), Row("", "forge", -60, -50),
            // Open, but at a checkout nothing is heard from: in neither list.
            Row("here:/elsewhere", "forge", -20, null),
            // Another key's, ended: not this runner's.
            new EfHatchRunnerFailure { ApiKeyId = Guid.NewGuid(), Where = "", Kind = "forge", BeganAt = Now, LastReportedAt = Now, EndedAt = Now });
        await h.Db.SaveChangesAsync();

        var read = Assert.IsType<RunnerFailuresDto>((await h.Runners.GetRunnerFailures("here:/checkouts/owned-key", default)).Value);

        Assert.Equal(["signing", "forge"], read.Current.Select(f => f.Kind));
        Assert.Equal("here:/tree", read.Current[0].Where);
        Assert.Equal("signing said so", read.Current[0].Why);
        Assert.Equal(Now.AddMinutes(-10), read.Current[0].BeganAt);
        Assert.All(read.Current, f => Assert.Null(f.EndedAt));

        Assert.Equal(["forge", "agent-signed-out"], read.Earlier.Select(f => f.Kind));
        Assert.Null(read.Earlier[0].Where);
        Assert.Equal(Now.AddMinutes(-50), read.Earlier[0].EndedAt);
    }

    [Fact]
    public async Task Failures_AnswersTwoEmptyListsForANameWithNoKey()
    {
        var h = await NewAsync();
        await h.BeatAsync("here:/checkouts/legacy", new RunnerHeartbeatRequest(Kind: "loop"));

        var read = Assert.IsType<RunnerFailuresDto>((await h.Runners.GetRunnerFailures("here:/checkouts/legacy", default)).Value);

        Assert.Empty(read.Current);
        Assert.Empty(read.Earlier);
    }

    [Fact]
    public async Task States_AnswersAnEmptyListForARunnerWithNoRows()
    {
        var h = await NewAsync();
        await h.AddKeyAsync(Runner);

        var (stretches, refusal) = await h.StatesAsync(Runner);

        Assert.Null(refusal);
        Assert.NotNull(stretches);
        Assert.Empty(stretches);
    }

    [Fact]
    public async Task States_IncludesTheOpenStretchStartingWhereItBegan()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 7 * 24 * 3600);
        await h.AddKeyAsync(Runner);
        await SeedAsync(h, Now.AddDays(-3), RunnerStateRule.Paused);
        await SeedAsync(h, Now.AddDays(-2), RunnerStateRule.Running);

        var stretches = await StretchesAsync(h, from: Now.AddHours(-1).ToString("O"));

        // Nothing is clipped to the range: the stretch already open begins
        // two days back and has no end.
        var open = Assert.Single(stretches);
        Assert.Equal(new RunnerStateStretchDto(RunnerStateRule.Running, null, Now.AddDays(-2), null), open);
    }

    [Fact]
    public async Task States_KeepsTheAgentDownKindAndFoldsAdjacentRowsInTheSameState()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 7 * 24 * 3600);
        await h.AddKeyAsync(Runner);
        await SeedAsync(h, Now.AddHours(-5), RunnerStateRule.Running);
        await SeedAsync(h, Now.AddHours(-4), RunnerStateRule.Running);
        await SeedAsync(h, Now.AddHours(-3), RunnerStateRule.AgentDown, "signed-out");
        await SeedAsync(h, Now.AddHours(-2), RunnerStateRule.AgentDown, "signed-out");
        await SeedAsync(h, Now.AddHours(-1), RunnerStateRule.Running);

        var stretches = await StretchesAsync(h);

        Assert.Equal(
        [
            new RunnerStateStretchDto(RunnerStateRule.Running, null, Now.AddHours(-5), Now.AddHours(-3)),
            new RunnerStateStretchDto(RunnerStateRule.AgentDown, "signed-out", Now.AddHours(-3), Now.AddHours(-1)),
            new RunnerStateStretchDto(RunnerStateRule.Running, null, Now.AddHours(-1), null),
        ],
        stretches);
    }

    [Fact]
    public async Task States_ShowsAnExpiredExhaustionFromTheClockAndWritesNothing()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 24 * 3600);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Exhausted: true, ExhaustedUntil: Now.AddMinutes(10)));
        var before = await h.Db.RunnerStates.AsNoTracking().CountAsync();
        Assert.True(before > 0);

        h.Time.Advance(TimeSpan.FromMinutes(30));
        var stretches = await StretchesAsync(h);

        var last = stretches[^1];
        Assert.Equal(RunnerStateRule.Running, last.State);
        Assert.Equal(Now.AddMinutes(10), last.From);
        Assert.Null(last.To);
        Assert.Contains(stretches, s => s.State == RunnerStateRule.Exhausted && s.To == Now.AddMinutes(10));
        Assert.Equal(before, await h.Db.RunnerStates.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task States_AnswersTheResetAndTheWindowOnTheExhaustedStretch_AndNullOnEveryOther()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 24 * 3600);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Exhausted: true, ExhaustedUntil: Now.AddMinutes(30), ExhaustedWindow: "session"));
        h.Time.Advance(TimeSpan.FromHours(1));

        var stretches = await StretchesAsync(h);

        Assert.Equal(
            [RunnerStateRule.Running, RunnerStateRule.Exhausted, RunnerStateRule.Running],
            stretches.Select(s => s.State));
        Assert.Null(stretches[0].Until);
        Assert.Null(stretches[0].Window);
        Assert.Equal(Now.AddMinutes(30), stretches[1].Until);
        Assert.Equal("session", stretches[1].Window);
        Assert.Null(stretches[2].Until);
        Assert.Null(stretches[2].Window);
    }

    [Fact]
    public async Task States_AnswersNullForAnExhaustedRowWrittenBeforeTheyWereKept_AndOnAGoneStretch()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 60);
        await h.AddKeyAsync(Runner);
        await SeedAsync(h, Now.AddHours(-3), RunnerStateRule.Exhausted);
        await SeedAsync(h, Now.AddHours(-2), RunnerStateRule.Gone);

        var stretches = await StretchesAsync(h);

        Assert.Equal([RunnerStateRule.Exhausted, RunnerStateRule.Gone], stretches.Select(s => s.State));
        Assert.All(stretches, s => { Assert.Null(s.Until); Assert.Null(s.Window); });
    }

    [Theory]
    [InlineData("Weekly", "weekly")]
    [InlineData("session", "session")]
    [InlineData("bogus", null)]
    [InlineData(null, null)]
    public async Task AnExhaustedBeat_StoresTheWindowItNames_OrNullForAnythingElse(string? sent, string? stored)
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 24 * 3600);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(
            Kind: "loop", Exhausted: true, ExhaustedUntil: Now.AddMinutes(30), ExhaustedWindow: sent));

        var row = await h.Db.RunnerStates.AsNoTracking().SingleAsync(r => r.State == RunnerStateRule.Exhausted);
        Assert.Equal(Now.AddMinutes(30), row.ExhaustedUntil);
        Assert.Equal(stored, row.ExhaustedWindow);
    }

    [Fact]
    public async Task ABeatThatIsNotExhausted_IgnoresAWindowItSends()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 24 * 3600);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Exhausted: false, ExhaustedWindow: "weekly"));

        var row = await h.Db.RunnerStates.AsNoTracking().SingleAsync();
        Assert.Equal(RunnerStateRule.Running, row.State);
        Assert.Null(row.ExhaustedUntil);
        Assert.Null(row.ExhaustedWindow);
    }

    [Fact]
    public async Task States_DoesNotCapARangeOfMoreThanADay()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 365 * 24 * 3600);
        await h.AddKeyAsync(Runner);
        await SeedAsync(h, Now.AddDays(-40), RunnerStateRule.Running);
        await SeedAsync(h, Now.AddDays(-30), RunnerStateRule.Paused);
        await SeedAsync(h, Now.AddDays(-20), RunnerStateRule.Running);

        var stretches = await StretchesAsync(h, from: Now.AddDays(-45).ToString("O"));

        Assert.Equal(3, stretches.Count);
        Assert.Equal(Now.AddDays(-40), stretches[0].From);
    }

    [Fact]
    public async Task GetRunner_ResolvesAnEscapedName()
    {
        var h = await NewAsync();
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var row = await h.GetAsync("here:%2Fcheckouts%2Fone");
        Assert.Equal(Runner, row?.Name);
    }

    // ---- Minting one ----

    [Fact]
    public async Task Create_MintsAKeyAndItsConfigAndAnswersTheSecretOnceUncached()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", Tags: [" Docker ", "docker", "GPU"])));

        Assert.StartsWith("hatch_ak_", minted.Secret, StringComparison.Ordinal);
        Assert.Equal("Abed Nadir", minted.Runner.Name);
        Assert.NotNull(minted.Runner.ApiKeyId);
        Assert.Equal(["docker", "gpu"], minted.Runner.Tags);

        var key = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Equal(minted.Runner.ApiKeyId, key.Id);

        var config = Assert.Single(await h.Db.RunnerConfigs.ToListAsync());
        Assert.Equal(key.Id, config.ApiKeyId);
        Assert.Equal(["docker", "gpu"], RunnerTagColumn.Read(config.Tags).Order(StringComparer.Ordinal));

        Assert.Equal("no-store", h.Runners.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Create_WritesAConfigRowEvenWithNoTags()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        var config = Assert.Single(await h.Db.RunnerConfigs.ToListAsync());
        Assert.Empty(RunnerTagColumn.Read(config.Tags));
    }

    [Fact]
    public async Task Create_ARunnerAlreadyCalledThat_IsAConflictAndStaysOneKey()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        var again = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir"));

        Assert.IsType<ConflictObjectResult>(again.Result);
        Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Single(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_AKeyCaller_IsRefusedAndNothingIsWritten()
    {
        var h = await NewAsync(program: true);

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir"));

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_AnOwnerWhoDoesNotExist_IsRefusedAndNothingIsWritten()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: Guid.NewGuid()));

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal("that person does not exist", Reason(refused.Result));
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_ANamedOwner_OwnsTheRunner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var owner = h.Actors.AddPerson("Annie");

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: owner.Id)));

        Assert.Equal(owner.Id, minted.Runner.OwnerPersonId);
        Assert.Equal(owner.Id, Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
    }

    [Fact]
    public async Task Create_NoOwnerNamed_DefaultsToTheCallingPerson()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        Assert.Equal(h.PersonId, minted.Runner.OwnerPersonId);
    }

    [Fact]
    public async Task Create_NoOwnerNamed_AndNobodyIsCalling_BelongsToNobody()
    {
        var h = await NewAsync(nobody: true);

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        Assert.Null(minted.Runner.OwnerPersonId);
        Assert.Null(Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SUGGEST-NAME")]
    [InlineData("TOO-LONG")]
    public async Task Create_ANameThatCannotBeUsed_IsRefusedAndNothingIsWritten(string? name)
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        if (name == "TOO-LONG") name = new string('x', EfApiKey.MaxNameLength + 1);

        var refused = await h.CreateAsync(new CreateRunnerRequest(name));

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_ANameOfNames_IsAcceptedAndReachableByItsOwnUrl()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        // What GET /runners/names reaches now is GetRunner: no such runner.
        Assert.Null(await h.GetAsync("names"));

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("names")));

        Assert.Equal("names", minted.Runner.Name);
        Assert.NotNull(await h.GetAsync("names"));
    }

    [Fact]
    public async Task Create_ABadTag_IsRefusedAndNothingIsWritten()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", Tags: ["a b"]));

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    // ---- A user minting one ----

    private const string OnlyAnAdminSentence = "only an admin may create a runner for somebody else";

    [Fact]
    public async Task Create_AUserNamingNoOwner_OwnsTheRunnerAndGetsTheSecretUncached()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        Assert.StartsWith("hatch_ak_", minted.Secret, StringComparison.Ordinal);
        Assert.Equal(h.PersonId, minted.Runner.OwnerPersonId);
        Assert.Equal(h.PersonId, Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
        Assert.Single(await h.Db.RunnerConfigs.ToListAsync());
        Assert.Equal("no-store", h.Runners.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Create_AUserNamingThemselves_OwnsTheRunnerAndGetsTheSecretUncached()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        h.Actors.AddPerson("Owner", h.PersonId);

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: h.PersonId)));

        Assert.StartsWith("hatch_ak_", minted.Secret, StringComparison.Ordinal);
        Assert.Equal(h.PersonId, minted.Runner.OwnerPersonId);
        Assert.Equal(h.PersonId, Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
        Assert.Equal("no-store", h.Runners.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Create_AUserNamingSomebodyElse_IsRefusedAndNothingIsWritten()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var other = h.Actors.AddPerson("Annie");

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: other.Id));

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(OnlyAnAdminSentence, result.Value);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_AUserNamingSomebodyWhoDoesNotExist_IsRefusedTheSameWay()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: Guid.NewGuid()));

        // The same 403 as for a person who does, so ids cannot be probed.
        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(OnlyAnAdminSentence, result.Value);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Create_AUserWithNoPersonBehindTheCall_IsRefusedRatherThanWritingNoOwner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User, nobody: true);

        var refused = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir"));

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SUGGEST-NAME")]
    [InlineData("TOO-LONG")]
    public async Task Create_AUserWithANameThatCannotBeUsed_IsStillABadRequest(string? name)
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        if (name == "TOO-LONG") name = new string('x', EfApiKey.MaxNameLength + 1);

        var refused = await h.CreateAsync(new CreateRunnerRequest(name));

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Empty(await h.Keys.ListApiKeysAsync(default));
    }

    [Fact]
    public async Task Create_AUserWithANameAlreadyHeld_IsStillAConflict()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir")));

        var again = await h.CreateAsync(new CreateRunnerRequest("Abed Nadir"));

        Assert.IsType<ConflictObjectResult>(again.Result);
        Assert.Single(await h.Keys.ListApiKeysAsync(default));
    }

    [Fact]
    public async Task Create_AnAdminNamingSomebodyElse_StillGetsThemAsOwner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var other = h.Actors.AddPerson("Annie");

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: other.Id)));

        Assert.Equal(other.Id, minted.Runner.OwnerPersonId);
    }

    [Fact]
    public async Task Create_WithTheWallOff_ReadsNoOwnerRule()
    {
        var h = await NewAsync(wall: false);
        var other = h.Actors.AddPerson("Annie");

        var minted = Value(await h.CreateAsync(new CreateRunnerRequest("Abed Nadir", OwnerPersonId: other.Id)));

        Assert.Equal(other.Id, minted.Runner.OwnerPersonId);
    }

    [Fact]
    public async Task Suggest_AUserReadsTheNextCastName()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);

        Assert.Equal(RunnerCast.All[0], await h.SuggestAsync());
    }

    // ---- Suggesting a name ----

    [Fact]
    public async Task Suggest_OnAnEmptyBoard_IsTheFirstNameOnTheCastList()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        Assert.Equal(RunnerCast.All[0], await h.SuggestAsync());
    }

    [Fact]
    public async Task Suggest_AfterMintingThatName_IsTheNext()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        Value(await h.CreateAsync(new CreateRunnerRequest(await h.SuggestAsync())));

        Assert.Equal(RunnerCast.All[1], await h.SuggestAsync());
    }

    [Fact]
    public async Task Suggest_SkipsANameOnlyAHeartbeatHolds()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(RunnerCast.All[0], new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Equal(RunnerCast.All[1], await h.SuggestAsync());
    }

    [Fact]
    public async Task Suggest_SkipsAKeyNameWhateverItsCase()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var lowered = RunnerCast.All[0].ToLowerInvariant();
        Assert.NotEqual(RunnerCast.All[0], lowered);
        await h.AddKeyAsync(lowered);

        Assert.Equal(RunnerCast.All[1], await h.SuggestAsync());
    }

    [Fact]
    public async Task Suggest_SkipsARevokedKeysName()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(RunnerCast.All[0]);
        await h.RevokeKeyAsync(key.Id);

        Assert.Equal(RunnerCast.All[1], await h.SuggestAsync());
    }

    [Fact]
    public async Task Suggest_WithEveryCastNameTaken_NumbersTheFirst()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        foreach (var name in RunnerCast.All) await h.AddKeyAsync(name);

        Assert.Equal($"{RunnerCast.All[0]} 2", await h.SuggestAsync());
    }

    // ---- Editing a runner that has a key ----

    [Fact]
    public async Task Patch_WithAKey_WritesTheConfigRowAndMirrorsItOntoTheBeat()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var epic = await h.FileAsync();
        Assert.Equal("AER-1", epic.Key);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(
            Under: "aer-1", MaxRuns: "3", MaxSpend: "4.5", MaxTokens: "2m", MaxTokensPerHour: "500k",
            UntilAt: "2026-09-12T17:00:00Z", Tags: ["GPU ", " linux"], State: "paused"));

        var config = await h.Db.RunnerConfigs.AsNoTracking().SingleAsync();
        Assert.Equal(key.Id, config.ApiKeyId);
        Assert.Equal("AER-1", config.Under);
        Assert.Equal(3, config.MaxRuns);
        Assert.Equal(4.5m, config.MaxSpend);
        Assert.Equal(2_000_000, config.MaxTokens);
        Assert.Equal(500_000, config.MaxTokensPerHour);
        Assert.Equal(new DateTimeOffset(2026, 9, 12, 17, 0, 0, TimeSpan.Zero), config.UntilAt);
        Assert.Equal(["gpu", "linux"], RunnerTagColumn.Read(config.Tags));

        var row = await h.RowAsync();
        Assert.Equal("AER-1", row.Under);
        Assert.Equal(3, row.MaxRuns);
        Assert.Equal(4.5m, row.MaxSpend);
        Assert.Equal(2_000_000, row.MaxTokens);
        Assert.Equal(500_000, row.MaxTokensPerHour);
        Assert.Equal(config.UntilAt, row.UntilAt);
        Assert.Equal("gpu\nlinux", row.Tags);
        Assert.Equal("paused", row.State);

        Assert.Equal("paused", patched.State);
        Assert.Equal("AER-1", patched.Under);
        Assert.Equivalent(await h.GetAsync(Runner), patched);
    }

    [Fact]
    public async Task Patch_WithAKeyAndNoBeat_WritesOnlyTheConfig()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(
            MaxRuns: "7", Tags: ["gpu"], State: "paused"));

        var config = await h.Db.RunnerConfigs.AsNoTracking().SingleAsync();
        Assert.Equal(key.Id, config.ApiKeyId);
        Assert.Equal(7, config.MaxRuns);
        Assert.Empty(await h.Db.LegacyRunners.ToListAsync());
        Assert.Equal(7, patched.MaxRuns);
        Assert.Equal(["gpu"], patched.Tags);
        Assert.Equivalent(await h.GetAsync(Runner), patched);
    }

    [Fact]
    public async Task Patch_WithAKey_ButOnlyBeatFields_LeavesTheConfigAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        await h.PatchAsync(Runner, new RunnerPatchRequest(State: "paused"));

        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
        Assert.Equal("paused", (await h.RowAsync()).State);
    }

    [Fact]
    public async Task Patch_WithAKey_UpdatesAnExistingConfigRow()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3", Tags: ["a"]));

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: ""));

        var config = await h.Db.RunnerConfigs.AsNoTracking().SingleAsync();
        Assert.Null(config.MaxRuns);
        Assert.Equal(["a"], RunnerTagColumn.Read(config.Tags));
        Assert.Equal(h.Time.GetUtcNow(), config.UpdatedAt);
    }

    [Fact]
    public async Task Patch_WithNoKey_WritesTheBeatAndNeverMakesAConfigRow()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "2", Tags: ["gpu"], State: "paused"));

        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
        var row = await h.RowAsync();
        Assert.Equal(2, row.MaxRuns);
        Assert.Equal("gpu", row.Tags);
        Assert.Equal("paused", row.State);
        Assert.Equal(2, patched.MaxRuns);
    }

    [Fact]
    public async Task Patch_ByTheOwnerOfAKey_IsAllowed()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "1"));

        Assert.Equal(1, patched.MaxRuns);
    }

    [Fact]
    public async Task Patch_ByAnotherPerson_OfAKeysRunner_Is403AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxRuns: "1"), default);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("Alice", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_ByAnAdmin_OfAnotherPersonsKey_IsAllowed()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "1"));

        Assert.Equal(1, patched.MaxRuns);
    }

    [Fact]
    public async Task Patch_ByAKey_IsRefusedAndWritesNothing()
    {
        var h = await NewAsync(program: true, wall: true);
        await h.AddKeyAsync(Runner);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxRuns: "1"), default);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_OfARevokedKeysRunner_IsAConflict_EvenForANonOwner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        await h.RevokeKeyAsync(key.Id);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxRuns: "1"), default);

        Assert.IsType<ConflictObjectResult>(refusal.Result);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_OfANameNeitherAKeyNorABeatHolds_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(MaxRuns: "1"), default);

        Assert.IsType<NotFoundResult>(refusal.Result);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    // ---- The column rule ----

    [Fact]
    public async Task Patch_WithOnlyModeAndTwoIds_AnswersThemAndAGetAgrees()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        var doing = h.Db.Statuses.Add(new EfHatchStatus { Name = "doing", SortOrder = 20 }).Entity;
        var review = h.Db.Statuses.Add(new EfHatchStatus { Name = "review", SortOrder = 30 }).Entity;
        await h.Db.SaveChangesAsync();

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(StatusMode: "only", StatusIds: [doing.Id, review.Id]));

        Assert.Equal("only", patched.StatusMode);
        Assert.Equal([doing.Id, review.Id], patched.StatusIds);
        Assert.Equivalent(await h.GetAsync(Runner), patched);
    }

    [Fact]
    public async Task Patch_WithAllModeAndANonEmptyList_AnswersAllAndAnEmptyList()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(StatusMode: "all", StatusIds: [999]));

        Assert.Equal("all", patched.StatusMode);
        Assert.Empty(patched.StatusIds);
    }

    [Fact]
    public async Task Patch_WithOnlyOneOfModeOrIds_Is400()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);

        var modeOnly = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "all"), default);
        Assert.IsType<BadRequestObjectResult>(modeOnly.Result);
        Assert.Contains("mode and a list together", Reason(modeOnly.Result), StringComparison.Ordinal);

        var idsOnly = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusIds: [1]), default);
        Assert.IsType<BadRequestObjectResult>(idsOnly.Result);
        Assert.Contains("mode and a list together", Reason(idsOnly.Result), StringComparison.Ordinal);

        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_WithAnUnknownModeOrAnUnknownId_Is400NamingWhatWasWrong()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);

        var badMode = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "sometimes", StatusIds: [1]), default);
        Assert.IsType<BadRequestObjectResult>(badMode.Result);
        Assert.Contains("sometimes", Reason(badMode.Result), StringComparison.Ordinal);

        var badId = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "except", StatusIds: [999]), default);
        Assert.IsType<BadRequestObjectResult>(badId.Result);
        Assert.Contains("999", Reason(badId.Result), StringComparison.Ordinal);

        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_ColumnRule_ByAViewerOrAKey_Is403()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var byViewer = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "all", StatusIds: []), default);
        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)byViewer.Result!).StatusCode);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());

        var hKey = await NewAsync(program: true, wall: true);
        await hKey.AddKeyAsync(Runner);
        var byKey = await hKey.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "all", StatusIds: []), default);
        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)byKey.Result!).StatusCode);
        Assert.Empty(await hKey.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_WithNoKey_RefusesTheColumnRuleFields_ButOtherFieldsStillSave()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(StatusMode: "all", StatusIds: []), default);
        Assert.IsType<BadRequestObjectResult>(refusal.Result);
        Assert.Contains("no key", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "2"));
        Assert.Equal(2, patched.MaxRuns);
    }

    // ---- Preferred ----

    [Fact]
    public async Task Patch_Preferred_ByAnAdmin_ReadsBackOnPatchAndOnGet()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(Preferred: true));

        Assert.True(patched.Preferred);
        Assert.True((await h.GetAsync(Runner))!.Preferred);
        Assert.True((await h.Db.RunnerConfigs.SingleAsync(c => c.ApiKeyId == key.Id)).Preferred);
    }

    [Fact]
    public async Task Patch_LeavingPreferredOut_LeavesItAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        await h.PatchAsync(Runner, new RunnerPatchRequest(Preferred: true));

        var other = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "2"));
        Assert.True(other.Preferred);
        Assert.Equal(2, other.MaxRuns);

        var cleared = await h.PatchAsync(Runner, new RunnerPatchRequest(Preferred: false));
        Assert.False(cleared.Preferred);
        Assert.False((await h.GetAsync(Runner))!.Preferred);
    }

    [Fact]
    public async Task Patch_Preferred_ByAKey_Is403()
    {
        var h = await NewAsync(program: true, wall: true);
        await h.AddKeyAsync(Runner);

        var byKey = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Preferred: true), default);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)byKey.Result!).StatusCode);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_Preferred_ByAPersonWhoCannotControlTheRunner_Is403()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Preferred: true), default);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_Preferred_WithNoKey_Is400_ButOtherFieldsStillSave()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = await h.Runners.PatchRunner(Runner, new RunnerPatchRequest(Preferred: true), default);
        Assert.IsType<BadRequestObjectResult>(refusal.Result);
        Assert.Contains("no key", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());

        var patched = await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "2"));
        Assert.Equal(2, patched.MaxRuns);
        Assert.False(patched.Preferred);
    }

    [Fact]
    public async Task GetList_CarriesPreferredOnEveryRow()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync("marked");
        await h.AddKeyAsync("unmarked");
        await h.PatchAsync("marked", new RunnerPatchRequest(Preferred: true));
        await h.BeatAsync("beat-only", new RunnerHeartbeatRequest(Kind: "loop"));

        var rows = (await h.ListAllAsync()).ToDictionary(r => r.Name, r => r.Preferred);

        Assert.True(rows["marked"]);
        Assert.False(rows["unmarked"]);
        Assert.False(rows["beat-only"]);
    }

    [Fact]
    public async Task Get_AfterAColumnIsDeleted_DropsItsIdFromStatusIds()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        var doing = h.Db.Statuses.Add(new EfHatchStatus { Name = "doing", SortOrder = 20 }).Entity;
        await h.Db.SaveChangesAsync();

        await h.PatchAsync(Runner, new RunnerPatchRequest(StatusMode: "only", StatusIds: [doing.Id]));

        h.Db.Statuses.Remove(doing);
        await h.Db.SaveChangesAsync();

        var dto = await h.GetAsync(Runner);
        Assert.Empty(dto!.StatusIds);
    }

    // ---- Refused models ----

    [Fact]
    public async Task PutRefused_ByTheOwnerOfAKey_WritesTheConfigRow_AndReadsBackSortedOrdinally()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var dto = Value(await h.PutRefusedAsync(Runner, ["sonnet", "haiku"]));

        Assert.Equal(["haiku", "sonnet"], dto.RefusedModels);
        var config = await h.Db.RunnerConfigs.AsNoTracking().SingleAsync();
        // Stored in the order given - only the answer is sorted.
        Assert.Equal(["sonnet", "haiku"], RunnerTagColumn.Read(config.RefusedModels));
    }

    [Fact]
    public async Task PutRefused_ByAnotherPerson_OfAKeysRunner_Is403AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var refusal = await h.PutRefusedAsync(Runner, ["haiku"]);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("Alice", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_ByAnAdmin_OfAnotherPersonsKey_IsAllowed()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var dto = Value(await h.PutRefusedAsync(Runner, ["haiku"]));

        Assert.Equal(["haiku"], dto.RefusedModels);
    }

    [Fact]
    public async Task PutRefused_ByItsOwnKey_IsAllowed()
    {
        var h = await NewAsync(program: true, wall: true);
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;

        var dto = Value(await h.PutRefusedAsync(key.Name, ["haiku"]));

        Assert.Equal(["haiku"], dto.RefusedModels);
    }

    [Fact]
    public async Task PutRefused_ByAnotherKey_Is403AndNamesWhoseRunnerItIs()
    {
        var h = await NewAsync(program: true, wall: true);
        var bob = h.Actors.AddPerson("Bob");
        await h.AddKeyAsync(Runner, bob.Id);

        var refusal = await h.PutRefusedAsync(Runner, ["haiku"]);

        Assert.Equal(StatusCodes.Status403Forbidden, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("Bob", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Contains("a key may write only its own", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_OfARevokedKeysRunner_IsAConflict()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        await h.RevokeKeyAsync(key.Id);

        var refusal = await h.PutRefusedAsync(Runner, ["haiku"]);

        Assert.IsType<ConflictObjectResult>(refusal.Result);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_OfANameNoKeyAnswersTo_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var refusal = await h.PutRefusedAsync(Runner, ["haiku"]);

        Assert.IsType<NotFoundResult>(refusal.Result);
    }

    [Fact]
    public async Task PutRefused_WithAWallOff_IsAllowedByAnybody()
    {
        var h = await NewAsync();
        await h.AddKeyAsync(Runner);

        var dto = Value(await h.PutRefusedAsync(Runner, ["haiku"]));

        Assert.Equal(["haiku"], dto.RefusedModels);
    }

    [Fact]
    public async Task PutRefused_WithAbsentModels_Is400AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var refusal = await h.Runners.PutRefusedModels(Runner, new RunnerRefusedModelsWriteRequest(null), default);

        Assert.Equal("models is required - send [] to clear", Reason(refusal.Result));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_WithNoBodyAtAll_Is400()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var refusal = await h.Runners.PutRefusedModels(Runner, null, default);

        Assert.Equal("models is required - send [] to clear", Reason(refusal.Result));
    }

    [Fact]
    public async Task PutRefused_WithABlankEntry_Is400AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var refusal = await h.PutRefusedAsync(Runner, ["haiku", " "]);

        Assert.Equal("a model cannot be blank", Reason(refusal.Result));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_WithAnUnknownModel_Is400WithTheRulesSentence()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var refusal = await h.PutRefusedAsync(Runner, ["nonsense"]);

        Assert.Equal(ModelFamilies.Default.Refusal("nonsense"), Reason(refusal.Result));
    }

    [Fact]
    public async Task PutRefused_WithAPinnedIdOfAnotherAgentThanTheBeats_Is400()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Agent: "claude"));

        var refusal = await h.PutRefusedAsync(Runner, ["gpt-6-luna"]);

        var owner = ModelFamilies.Default.AgentOf("gpt-6-luna");
        Assert.Equal($"\"gpt-6-luna\" is {Article(owner!)} {owner} model - this runner's agent is claude", Reason(refusal.Result));
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task PutRefused_WithNoReportedAgent_SkipsTheFamilyCrossCheck()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var dto = Value(await h.PutRefusedAsync(Runner, ["gpt-6-luna"]));

        Assert.Equal(["gpt-6-luna"], dto.RefusedModels);
    }

    [Fact]
    public async Task PutRefused_FallsBackToTheFirstLiveSessionsAgent_WhenTheBeatHasNone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var key = await h.AddKeyAsync(Runner, h.PersonId);
        var session = await h.SeedSessionAsync(key.Id, EfHatchRunner.LoopKind, where: "host:/one");
        session.Agent = "claude";
        await h.Db.SaveChangesAsync();

        var refusal = await h.PutRefusedAsync(Runner, ["gpt-6-luna"]);

        var owner = ModelFamilies.Default.AgentOf("gpt-6-luna");
        Assert.Equal($"\"gpt-6-luna\" is {Article(owner!)} {owner} model - this runner's agent is claude", Reason(refusal.Result));
    }

    [Fact]
    public async Task PutRefused_ResendingTheSameListInTheSameOrder_WritesNothingAndLeavesUpdatedAtAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);
        await h.PutRefusedAsync(Runner, ["haiku", "sonnet"]);
        var before = (await h.Db.RunnerConfigs.AsNoTracking().SingleAsync()).UpdatedAt;

        h.Time.Advance(TimeSpan.FromMinutes(5));
        var dto = Value(await h.PutRefusedAsync(Runner, ["haiku", "sonnet"]));

        Assert.Equal(["haiku", "sonnet"], dto.RefusedModels);
        Assert.Equal(before, (await h.Db.RunnerConfigs.AsNoTracking().SingleAsync()).UpdatedAt);
    }

    [Fact]
    public async Task PutRefused_WithADifferentOrder_IsNotANoOp_AndUpdatesUpdatedAt()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);
        await h.PutRefusedAsync(Runner, ["haiku", "sonnet"]);
        var before = (await h.Db.RunnerConfigs.AsNoTracking().SingleAsync()).UpdatedAt;

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.PutRefusedAsync(Runner, ["sonnet", "haiku"]);

        Assert.NotEqual(before, (await h.Db.RunnerConfigs.AsNoTracking().SingleAsync()).UpdatedAt);
    }

    [Fact]
    public async Task PutRefused_WithNoHeldListAndNoneSent_CreatesNoRow()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        var dto = Value(await h.PutRefusedAsync(Runner, []));

        Assert.Empty(dto.RefusedModels);
        Assert.Empty(await h.Db.RunnerConfigs.ToListAsync());
    }

    [Fact]
    public async Task Patch_LeavesRefusedModelsAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);
        await h.PutRefusedAsync(Runner, ["haiku"]);

        await h.PatchAsync(Runner, new RunnerPatchRequest(MaxRuns: "3"));

        var config = await h.Db.RunnerConfigs.AsNoTracking().SingleAsync();
        Assert.Equal(["haiku"], RunnerTagColumn.Read(config.RefusedModels));
    }

    [Fact]
    public async Task PutRefused_RidesTheRowHeartbeatBack()
    {
        var h = await NewAsync(program: true, wall: true);
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;
        await h.PutRefusedAsync(key.Name, ["haiku"]);

        var beat = await h.BeatAsync(key.Name, new RunnerHeartbeatRequest(Kind: "loop"));
        Assert.Equal(["haiku"], beat.RefusedModels);
    }

    // Needs Postgres: HeartbeatSessionAsync's MarkGoneAsync runs a conditional
    // UPDATE the in-memory provider refuses - see SkippableFact's own.
    [SkippableFact]
    public async Task PutRefused_RidesTheSessionHeartbeatBackToo()
    {
        var h = await NewAsync(program: true, wall: true, connectionString: await ConnectAsync());
        var key = await h.AddKeyAsync(h.Caller.Key!.Name);
        h.Caller.Key = key;
        await h.PutRefusedAsync(key.Name, ["haiku"]);

        var session = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: "host:/one")));

        Assert.Equal(["haiku"], session.RefusedModels);
    }

    [Fact]
    public async Task AHeartbeat_FromACallerWithNoKey_AnswersRefusedModelsNull()
    {
        var h = await NewAsync();

        var beat = await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Null(beat.RefusedModels);
    }

    [Fact]
    public async Task AHeartbeat_FromAKeyWithNoConfigRow_AnswersRefusedModelsEmpty()
    {
        var h = await NewAsync(program: true);

        var beat = await h.BeatAsync(h.Caller.Key!.Name, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.Empty(beat.RefusedModels!);
    }

    private static string Article(string word) => "aeiou".Contains(word[0]) ? "an" : "a";

    // ---- Revoking and handing over a runner ----

    [Fact]
    public async Task Revoke_StopsTheKey_AndTheRunnerStaysListed()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);

        Assert.IsType<NoContentResult>(await h.RevokeAsync(Runner));

        var key = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.NotNull(key.RevokedAt);
        Assert.Equal(Runner, Assert.Single(await h.ListAllAsync()).Name);
    }

    [Fact]
    public async Task Revoke_OfANameNoKeyAnswersTo_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.IsType<NotFoundResult>(await h.RevokeAsync(Runner));
        Assert.IsType<NotFoundResult>(await h.RevokeAsync("nobody:/at/all"));
    }

    // ---- Rotating a runner's secret ----

    [Fact]
    public async Task Rotate_ANewSecret_TheOldOneStopsVerifying_AndTheNewOneIsTheSameKey()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var minted = Value(await h.CreateAsync(new CreateRunnerRequest(Runner)));

        var rotated = Value(await h.RotateAsync(Runner));

        Assert.Null(await h.Keys.VerifyApiKeyAsync(minted.Secret, default));
        var verified = await h.Keys.VerifyApiKeyAsync(rotated.Secret, default);
        Assert.NotNull(verified);
        Assert.Equal(minted.Runner.ApiKeyId, verified!.Id);
        Assert.Equal(Runner, verified.Name);
    }

    [Fact]
    public async Task Rotate_UpdatesPrefixAndRotatedAt_OnTheAnswerAndOnGet()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var minted = Value(await h.CreateAsync(new CreateRunnerRequest(Runner)));
        Assert.Null(minted.Runner.RotatedAt);

        var rotated = Value(await h.RotateAsync(Runner));

        Assert.NotNull(rotated.Runner.RotatedAt);
        Assert.NotEqual(minted.Runner.Prefix, rotated.Runner.Prefix);

        var fetched = await h.GetAsync(Runner);
        Assert.Equal(rotated.Runner.Prefix, fetched?.Prefix);
        Assert.Equal(rotated.Runner.RotatedAt, fetched?.RotatedAt);
    }

    [Fact]
    public async Task Rotate_KeepsOwnerTagsAndSessions()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var owner = h.Actors.AddPerson("Ada");
        Value(await h.CreateAsync(new CreateRunnerRequest(Runner, OwnerPersonId: owner.Id, Tags: ["gpu"])));
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        var before = await h.GetAsync(Runner);

        Value(await h.RotateAsync(Runner));

        var after = await h.GetAsync(Runner);
        Assert.Equal(before?.OwnerPersonId, after?.OwnerPersonId);
        Assert.Equal(before?.Tags, after?.Tags);
        Assert.Equal(before?.Sessions, after?.Sessions);
        Assert.Equal(Runner, Assert.Single(await h.ListAllAsync()).Name);
    }

    [Fact]
    public async Task Rotate_IsSentNoStore()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        Value(await h.CreateAsync(new CreateRunnerRequest(Runner)));

        Value(await h.RotateAsync(Runner));

        Assert.Equal("no-store", h.Runners.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Rotate_OfANameNoKeyAnswersTo_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.IsType<NotFoundResult>((await h.RotateAsync(Runner)).Result);
        Assert.IsType<NotFoundResult>((await h.RotateAsync("nobody:/at/all")).Result);
    }

    [Fact]
    public async Task Rotate_OfARevokedKey_Is409_AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        await h.RevokeKeyAsync(key.Id);
        var hashBefore = (await h.Keys.ListApiKeysAsync(default)).Single().Hash;

        var refused = await h.RotateAsync(Runner);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        var after = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Equal(hashBefore, after.Hash);
        Assert.Null(after.RotatedAt);
    }

    [Fact]
    public async Task Rotate_AKeyCaller_Is403()
    {
        var h = await NewAsync(program: true);
        var key = await h.AddKeyAsync(Runner);
        var hashBefore = key.Hash.ToArray();

        var refused = await h.RotateAsync(Runner);

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(hashBefore, Assert.Single(await h.Keys.ListApiKeysAsync(default)).Hash);
    }

    [Fact]
    public async Task Rotate_ANameWithSlashes_ReachedByItsEscapedSegment()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        Value(await h.CreateAsync(new CreateRunnerRequest(Runner)));

        var rotated = Value(await h.RotateAsync(Uri.EscapeDataString(Runner)));

        Assert.Equal(Runner, rotated.Runner.Name);
    }

    // ---- A user's own runner ----

    [Fact]
    public async Task Rotate_AUserOnTheirOwnRunner_Succeeds_NoStore_AndTheNewSecretVerifies()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var key = await h.AddKeyAsync(Runner, h.PersonId);
        var hashBefore = key.Hash.ToArray();

        var rotated = Value(await h.RotateAsync(Runner));

        Assert.Equal("no-store", h.Runners.Response.Headers.CacheControl.ToString());
        var after = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.NotEqual(hashBefore, after.Hash);
        Assert.NotNull(after.RotatedAt);
        var verified = await h.Keys.VerifyApiKeyAsync(rotated.Secret, default);
        Assert.Equal(key.Id, verified?.Id);
    }

    [Fact]
    public async Task Rotate_AUserOnSomeoneElsesRunner_Is403NamingTheOwner_AndChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        var hashBefore = key.Hash.ToArray();

        var refused = await h.RotateAsync(Runner);

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Contains("Alice", Reason(refused.Result), StringComparison.Ordinal);
        Assert.Contains(Runner, Reason(refused.Result), StringComparison.Ordinal);
        var after = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Equal(hashBefore, after.Hash);
        Assert.Null(after.RotatedAt);
    }

    [Fact]
    public async Task Rotate_AUserOnARunnerThatBelongsToNobody_Is403_AndChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var key = await h.AddKeyAsync(Runner);
        var hashBefore = key.Hash.ToArray();

        var refused = await h.RotateAsync(Runner);

        var result = Assert.IsAssignableFrom<ObjectResult>(refused.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        var after = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Equal(hashBefore, after.Hash);
        Assert.Null(after.RotatedAt);
    }

    [Fact]
    public async Task Rotate_AnAdmin_MayRotateSomeoneElsesAndAnOwnerlessRunner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);
        await h.AddKeyAsync("other:/ownerless");

        Value(await h.RotateAsync(Runner));
        Value(await h.RotateAsync("other:/ownerless"));
    }

    [Fact]
    public async Task Rotate_WithTheWallOff_MayRotateAnOwnerlessAndSomeoneElsesRunner()
    {
        var h = await NewAsync(wall: false);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);
        await h.AddKeyAsync("other:/ownerless");

        Value(await h.RotateAsync(Runner));
        Value(await h.RotateAsync("other:/ownerless"));
    }

    [Fact]
    public async Task Rotate_AnOwnerOfARevokedKey_Is409_AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var key = await h.AddKeyAsync(Runner, h.PersonId);
        await h.RevokeKeyAsync(key.Id);
        var hashBefore = (await h.Keys.ListApiKeysAsync(default)).Single().Hash.ToArray();

        var refused = await h.RotateAsync(Runner);

        Assert.IsType<ConflictObjectResult>(refused.Result);
        var after = Assert.Single(await h.Keys.ListApiKeysAsync(default));
        Assert.Equal(hashBefore, after.Hash);
        Assert.Null(after.RotatedAt);
    }

    [Fact]
    public async Task Rotate_AStrangerOnARevokedKey_Is403_NotTheKeysState()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        await h.RevokeKeyAsync(key.Id);

        var refused = await h.RotateAsync(Runner);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(refused.Result).StatusCode);
    }

    [Fact]
    public async Task Revoke_AUserOnTheirOwnRunner_Succeeds_TheRunnerStaysListed_AndASecondRevokeChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner, h.PersonId);

        Assert.IsType<NoContentResult>(await h.RevokeAsync(Runner));

        var first = Assert.Single(await h.Keys.ListApiKeysAsync(default)).RevokedAt;
        Assert.NotNull(first);
        Assert.Equal(Runner, Assert.Single(await h.ListAllAsync()).Name);

        h.Time.Advance(TimeSpan.FromMinutes(5));
        await h.RevokeAsync(Runner);

        Assert.Equal(first, Assert.Single(await h.Keys.ListApiKeysAsync(default)).RevokedAt);
    }

    [Fact]
    public async Task Revoke_AUserOnSomeoneElsesRunner_Is403NamingTheOwner_AndChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);

        var refused = await h.RevokeAsync(Runner);

        var result = Assert.IsAssignableFrom<ObjectResult>(refused);
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Contains("Alice", Reason(refused), StringComparison.Ordinal);
        Assert.Contains(Runner, Reason(refused), StringComparison.Ordinal);
        Assert.Null(Assert.Single(await h.Keys.ListApiKeysAsync(default)).RevokedAt);
    }

    [Fact]
    public async Task Revoke_AUserOnARunnerThatBelongsToNobody_Is403_AndChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        await h.AddKeyAsync(Runner);

        var refused = await h.RevokeAsync(Runner);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(refused).StatusCode);
        Assert.Null(Assert.Single(await h.Keys.ListApiKeysAsync(default)).RevokedAt);
    }

    [Fact]
    public async Task Revoke_AnAdmin_MayRevokeSomeoneElsesAndAnOwnerlessRunner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);
        await h.AddKeyAsync("other:/ownerless");

        Assert.IsType<NoContentResult>(await h.RevokeAsync(Runner));
        Assert.IsType<NoContentResult>(await h.RevokeAsync("other:/ownerless"));
    }

    [Fact]
    public async Task Revoke_WithTheWallOff_MayRevokeAnOwnerlessAndSomeoneElsesRunner()
    {
        var h = await NewAsync(wall: false);
        var alice = h.Actors.AddPerson("Alice");
        await h.AddKeyAsync(Runner, alice.Id);
        await h.AddKeyAsync("other:/ownerless");

        Assert.IsType<NoContentResult>(await h.RevokeAsync(Runner));
        Assert.IsType<NoContentResult>(await h.RevokeAsync("other:/ownerless"));
    }

    [Fact]
    public async Task SetOwner_SetsAndClearsTheKeysOwner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var ada = h.Actors.AddPerson("Ada");
        await h.AddKeyAsync(Runner);

        Assert.IsType<NoContentResult>(await h.SetOwnerAsync(Runner, ada.Id));
        Assert.Equal(ada.Id, Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
        Assert.Equal(ada.Id, (await h.GetAsync(Runner))!.OwnerPersonId);

        Assert.IsType<NoContentResult>(await h.SetOwnerAsync(Runner, null));
        Assert.Null(Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
    }

    [Fact]
    public async Task SetOwner_ToAPersonWhoDoesNotExist_Is400AndChangesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner, h.PersonId);

        Assert.IsType<BadRequestObjectResult>(await h.SetOwnerAsync(Runner, Guid.NewGuid()));

        Assert.Equal(h.PersonId, Assert.Single(await h.Keys.ListApiKeysAsync(default)).OwnerPersonId);
    }

    [Fact]
    public async Task SetOwner_OfANameNoKeyAnswersTo_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var ada = h.Actors.AddPerson("Ada");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));

        Assert.IsType<NotFoundResult>(await h.SetOwnerAsync(Runner, ada.Id));
    }

    // ---- The session heartbeat ----

    [Fact]
    public async Task SessionHeartbeat_WithNoKey_Is403BeforeAnyDatabaseCall()
    {
        var h = await NewAsync(nobody: true);

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop"));

        var refusal = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(403, refusal.StatusCode);
    }

    // ---- The election, answered on the beat itself (HA-2129) ----

    [SkippableFact]
    public async Task ASessionBeat_FromTheElectedKey_AnswersDrivesOnItsOwnResponse()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;

        var elected = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], elected.Value!.Drives);
    }

    [SkippableFact]
    public async Task ASessionBeat_FromAKeyTheElectionPassesOver_AnswersNoDrives()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var two = await h.AddKeyAsync("here:/two-session");
        h.Caller.Key = two;
        var notElected = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Empty(notElected.Value!.Drives!);
    }

    // ---- A runner whose forge fails is not elected (HA-2708) ----

    private const string ForgeRemote = "git@example.com:o/r.git";

    [SkippableFact]
    public async Task ASessionBeat_SayingTheForgeFails_IsNotElected_AndTheOtherRunnerIs_UntilItSaysWorksAgain()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var older = await h.AddKeyAsync("here:/older");
        h.Caller.Key = older;
        var first = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote]));
        Assert.Equal(["AER"], first.Value!.Drives);

        var younger = await h.AddKeyAsync("here:/younger");
        h.Caller.Key = younger;
        h.Time.Advance(TimeSpan.FromSeconds(10));
        var waiting = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote]));
        Assert.Empty(waiting.Value!.Drives!);

        // The beat that says it fails is answered without the project, and the
        // other runner is told it drives on its own next beat.
        h.Caller.Key = older;
        var failing = await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Remotes: [ForgeRemote], Forge: "fails", ForgeWhy: "signed out"));
        Assert.Empty(failing.Value!.Drives!);

        h.Caller.Key = younger;
        var elected = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote]));
        Assert.Equal(["AER"], elected.Value!.Drives);

        // Saying it works again brings it back, and being older it wins the project back.
        h.Caller.Key = older;
        var back = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote], Forge: "works"));
        Assert.Equal(["AER"], back.Value!.Drives);
    }

    [SkippableFact]
    public async Task ASessionBeat_SayingTheForgeWorks_OrNothing_IsElectedAsBefore()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var one = await h.AddKeyAsync("here:/one");
        h.Caller.Key = one;

        var works = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote], Forge: "works"));
        Assert.Equal(["AER"], works.Value!.Drives);

        var two = await h.AddKeyAsync("here:/two");
        await h.Db.RunnerSessions.Where(s => s.ApiKeyId == one.Id).ExecuteDeleteAsync();
        h.Caller.Key = two;
        var silent = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote]));
        Assert.Equal(["AER"], silent.Value!.Drives);
    }

    [SkippableFact]
    public async Task AKeyWithTwoLiveSessions_OneSayingTheForgeFails_IsNotElected()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var key = await h.AddKeyAsync("here:/two-sessions");
        h.Caller.Key = key;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote], Forge: "works"));

        var other = NewSession(key.Id, h.Time.GetUtcNow(), "host:/checkouts/other", remotes: ForgeRemote);
        other.Forge = RunnerForge.Fails;
        h.Db.RunnerSessions.Add(other);
        await h.Db.SaveChangesAsync();

        var runners = new Runners(
            Options.Create(new HatchOptions { RunnerGoneAfterSeconds = Horizon }),
            Options.Create(new AuthOptions { Enabled = false }),
            new StubRevision("dev", 0));
        var drivers = await runners.DriversAsync(h.Db, h.Keys, h.Time.GetUtcNow(), default);

        Assert.Empty(drivers.GetValueOrDefault("here:/two-sessions", []));
    }

    [SkippableFact]
    public async Task AProjectWhoseOnlyRunnerFails_HasNoDriver_AndIsNeverPassedOver()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600, connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();
        var one = await h.AddKeyAsync("here:/one");
        h.Caller.Key = one;

        var beat = await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Remotes: [ForgeRemote], Forge: "fails", ForgeWhy: "signed out"));
        Assert.Empty(beat.Value!.Drives!);

        h.Time.Advance(TimeSpan.FromMinutes(10));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: [ForgeRemote], Forge: "fails", ForgeWhy: "signed out"));

        var runners = new Runners(
            Options.Create(new HatchOptions { RunnerGoneAfterSeconds = 3600 }),
            Options.Create(new AuthOptions { Enabled = false }),
            new StubRevision("dev", 0));
        Assert.Empty(await runners.ProjectDriversAsync(h.Db, h.Keys, h.Time.GetUtcNow(), default));
        Assert.Null((await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);
        Assert.DoesNotContain(await h.EventsAsync(IssueKey.Format("AER", head.Number)), e => e.Kind == EfHatchIssueEvent.DriverStalled);
    }

    // ---- What the loop was told, kept beside the election (AR-80) ----

    [SkippableFact]
    public async Task ASessionBeat_StoresWhatItWasTold_AndEmptyWhenItWasToldNothing()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var two = await h.AddKeyAsync("here:/two-session");
        h.Caller.Key = two;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var stored = await h.Db.RunnerSessions.AsNoTracking().ToListAsync();
        Assert.Equal("AER", stored.Single(s => s.ApiKeyId == one.Id).DrivesTold);
        Assert.Equal("", stored.Single(s => s.ApiKeyId == two.Id).DrivesTold);
    }

    [SkippableFact]
    public async Task TheRunnersList_CarriesWhatTheLiveSessionWasTold_NotWhatTheElectionSaysNow()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        // The loop was told it drives the project; blank what it was told, as a
        // server answering every beat with nothing would have, and the election
        // run again on the read still elects it.
        var session = await h.Db.RunnerSessions.SingleAsync();
        session.DrivesTold = "";
        await h.Db.SaveChangesAsync();

        var row = await h.OneAsync();
        Assert.Equal(["AER"], row.Drives);
        Assert.NotNull(row.DrivesTold);
        Assert.Empty(row.DrivesTold!);
    }

    [Fact]
    public async Task TheRunnersList_HasNoDrivesTold_ForASessionNeverAnswered()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("session-only");
        h.Db.RunnerSessions.Add(NewSession(key.Id, Now, Runner));
        await h.Db.SaveChangesAsync();

        Assert.Null((await h.OneAsync()).DrivesTold);
    }

    // ---- A restart of the train, told to the loops that hold a checkout ----

    private static readonly RunnerHeartbeatRequest HoldsTheCheckout = new(Kind: "loop", Remotes: ["git@example.com:o/r.git"]);
    private static readonly RunnerHeartbeatRequest HoldsAnother = new(Kind: "loop", Remotes: ["git@example.com:o/other.git"]);

    /// <summary>What a press of the restart leaves on the project: the number up one, who asked, and nobody heard.</summary>
    private static async Task PressRestartAsync(Harness h)
    {
        var project = await h.Db.Projects.SingleAsync();
        project.TrainRestartSeq++;
        project.TrainRestartBy = "Ada";
        project.TrainRestartAt = h.Time.GetUtcNow();
        project.TrainRestartHeard = "[]";
        await h.Db.SaveChangesAsync();
    }

    /// <summary>What the restart route writes when a loop says it heard: this runner, once.</summary>
    private static async Task HearRestartAsync(Harness h, string runner)
    {
        var project = await h.Db.Projects.SingleAsync();
        TrainRestarts.Hear(project, runner, h.Time.GetUtcNow());
        await h.Db.SaveChangesAsync();
    }

    private static string Told(IReadOnlyList<TrainRestartToldDto>? told) =>
        string.Join(",", (told ?? []).Select(t => $"{t.Project}:{t.Sequence}"));

    [Fact]
    public async Task ABareBeat_IsToldTheRestartOfAProjectItHoldsACheckoutFor_OnTheFirstBeatAndTheLater()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await PressRestartAsync(h);

        // A first beat is the seeded path; the second is the ordinary one. Both carry it.
        Assert.Equal("AER:1", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));
        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal("AER:1", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));
    }

    [Fact]
    public async Task ABareBeat_WithNoCheckoutForTheProject_IsToldNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await PressRestartAsync(h);

        Assert.Equal("", Told((await h.BeatAsync("here:/other", HoldsAnother)).Restarts));
        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal("", Told((await h.BeatAsync("here:/other", HoldsAnother)).Restarts));
        Assert.Equal("", Told((await h.BeatAsync("here:/none", new RunnerHeartbeatRequest(Kind: "loop"))).Restarts));
    }

    [Fact]
    public async Task ATrainNobodyHasRestarted_TellsNoOne()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");

        Assert.Equal("", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));
        Assert.Equal("", Told((await h.GetAsync("here:/one"))!.Restarts));
    }

    [Fact]
    public async Task TheRunnerRead_CarriesTheRestartToo_AndAnUnknownRunnerIsToldNothing()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync("here:/one", HoldsTheCheckout);
        await h.BeatAsync("here:/other", HoldsAnother);
        await PressRestartAsync(h);

        Assert.Equal("AER:1", Told((await h.GetAsync("here:/one"))!.Restarts));
        Assert.Equal("", Told((await h.GetAsync("here:/other"))!.Restarts));
        Assert.Null(await h.GetAsync("here:/nobody"));
    }

    [Fact]
    public async Task ARestart_IsNotToldAgain_OnceTheRunnerHasSaidItHeard()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await PressRestartAsync(h);
        Assert.Equal("AER:1", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));

        await HearRestartAsync(h, "here:/one");
        h.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal("", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));
        Assert.Equal("", Told((await h.GetAsync("here:/one"))!.Restarts));

        // A second press is a new restart, and is told afresh.
        await PressRestartAsync(h);
        Assert.Equal("AER:2", Told((await h.BeatAsync("here:/one", HoldsTheCheckout)).Restarts));
    }

    [Fact]
    public async Task AProjectsOtherLoops_AreToldSeparately()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync("here:/one", HoldsTheCheckout);
        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.BeatAsync("here:/two", HoldsTheCheckout);
        await PressRestartAsync(h);

        await HearRestartAsync(h, "here:/one");

        Assert.Equal("", Told((await h.GetAsync("here:/one"))!.Restarts));
        Assert.Equal("AER:1", Told((await h.GetAsync("here:/two"))!.Restarts));
    }

    [Fact]
    public async Task TellingARestart_MovesNoLastSeenTime_AndReadsNoNewTable()
    {
        var h = await NewAsync();
        await h.BindRepositoryAsync("https://example.com/o/r");
        await h.BeatAsync("here:/one", HoldsTheCheckout);
        await PressRestartAsync(h);
        var seen = Stored(h, "here:/one").LastSeenAt;

        h.Time.Advance(TimeSpan.FromSeconds(10));
        await h.GetAsync("here:/one");

        Assert.Equal(seen, Stored(h, "here:/one").LastSeenAt);
    }

    [SkippableFact]
    public async Task ASessionBeat_IsToldTheRestart_ForAProjectItHoldsACheckoutFor_AndNotOnceItHeard()
    {
        var h = await NewAsync(connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        await PressRestartAsync(h);

        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;
        var told = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal("AER:1", Told(told.Value!.Restarts));

        var other = await h.AddKeyAsync("here:/other-session");
        h.Caller.Key = other;
        var none = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/other.git"]));
        Assert.Equal("", Told(none.Value!.Restarts));

        await HearRestartAsync(h, "here:/one-session");
        h.Caller.Key = one;
        var heard = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        Assert.Equal("", Told(heard.Value!.Restarts));
    }

    // ---- The stall watch, run off a session beat (HA-2129) ----

    [SkippableFact]
    public async Task ASessionBeat_PastTheStallWindow_PassesTheDriverOverAndWritesOneDriverStalledEvent()
    {
        var h = await NewAsync(runnerGoneAfterSeconds: 3600, connectionString: await ConnectAsync());
        await h.BindRepositoryAsync("https://example.com/o/r");
        var head = await h.SeedMergingHeadAsync();

        var one = await h.AddKeyAsync("here:/one-session");
        h.Caller.Key = one;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        var two = await h.AddKeyAsync("here:/two-session");
        h.Caller.Key = two;
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        h.Time.Advance(TimeSpan.FromMinutes(10));
        var passedOver = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));

        Assert.Equal(["AER"], passedOver.Value!.Drives);
        Assert.Equal("here:/one-session", (await h.Db.Projects.AsNoTracking().SingleAsync()).TrainStalledDriver);

        var key = IssueKey.Format("AER", head.Number);
        var @event = Assert.Single(await h.EventsAsync(key), e => e.Kind == EfHatchIssueEvent.DriverStalled);
        Assert.Equal("here:/one-session", JsonDocument.Parse(@event.Payload!).RootElement.GetProperty("passedOver").GetString());
        Assert.Equal("here:/two-session", JsonDocument.Parse(@event.Payload!).RootElement.GetProperty("elected").GetString());
    }

    // ---- A session beat retires the rows its checkout has renamed away from ----

    private const string RenamedWhere = "host:/checkouts/one";

    private static EfHatchRunner Renamed(string name, Guid? owner, string? where = RenamedWhere, string kind = EfHatchRunner.LoopKind) => new()
    {
        Name = name, Kind = kind, Where = where, ForPersonId = owner, State = EfHatchRunner.Running,
        FirstSeenAt = Now.AddHours(-1), LastSeenAt = Now, Remotes = "example.com/o/r",
    };

    /// <summary>Whether a row counts as live, and which projects it is elected to drive - the two things a retired row loses.</summary>
    private static async Task<(bool Live, IReadOnlyList<string> Drives)> StandingAsync(Harness h, string name, bool wall)
    {
        var runners = new Runners(
            Options.Create(new HatchOptions { RunnerGoneAfterSeconds = Horizon }),
            Options.Create(new AuthOptions { Enabled = wall }),
            new StubRevision("dev", 0));
        var joined = await global::Hatch.Api.Modules.Hatch.Runner.JoinAsync(h.Db, h.Keys, default);
        var live = joined.Single(r => r.Name == name).IsLive(runners, new RunnerSessions(runners), h.Time.GetUtcNow());
        var drivers = await runners.DriversAsync(h.Db, h.Keys, h.Time.GetUtcNow(), default);

        return (live, drivers.GetValueOrDefault(name, []));
    }

    [Fact]
    public async Task JoinAsync_SkipsAnAdoptedRow()
    {
        var h = await NewAsync(wall: true);
        var row = Tagged("old:/one", Guid.NewGuid(), "");
        row.AdoptedAt = Now;
        row.AdoptedInto = "worker";
        h.Db.LegacyRunners.Add(row);
        await h.Db.SaveChangesAsync();

        var joined = await global::Hatch.Api.Modules.Hatch.Runner.JoinAsync(h.Db, h.Keys, default);

        Assert.DoesNotContain(joined, r => r.Name == "old:/one");
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALoopBeatUnderANewName_RetiresTheOldRowAtOnce_AndItIsNeitherLiveNorElected()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        await h.BindRepositoryAsync("https://example.com/o/r");
        h.Db.LegacyRunners.Add(Renamed("old:/one", h.PersonId));
        await h.Db.SaveChangesAsync();

        // Before the beat the old row is live and drives the project.
        var before = await StandingAsync(h, "old:/one", wall: true);
        Assert.True(before.Live);
        Assert.Equal(["AER"], before.Drives);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        var old = await h.Db.LegacyRunners.AsNoTracking().SingleAsync(r => r.Name == "old:/one");
        Assert.Equal(Now, old.RetiredAt);
        Assert.Equal("hatch", old.RetiredBy);
        var after = await StandingAsync(h, "old:/one", wall: true);
        Assert.False(after.Live);
        Assert.Empty(after.Drives);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ARowFromAnotherCheckoutOrOwnerOrKind_IsNeverRetired()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Renamed("elsewhere", h.PersonId, where: "host:/checkouts/two"));
        h.Db.LegacyRunners.Add(Renamed("nowhere", h.PersonId, where: null));
        h.Db.LegacyRunners.Add(Renamed("someone-elses", Guid.NewGuid()));
        h.Db.LegacyRunners.Add(Renamed("unowned", null));
        h.Db.LegacyRunners.Add(Renamed("a-pass", h.PersonId, kind: EfHatchRunner.OnceKind));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        foreach (var row in await h.Db.LegacyRunners.AsNoTracking().ToListAsync())
        {
            Assert.Null(row.RetiredAt);
            Assert.Null(row.RetiredBy);
        }
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABeatWithNoWhere_RetiresNothing()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Renamed("old:/one", h.PersonId));
        h.Db.LegacyRunners.Add(Renamed("nowhere", h.PersonId, where: null));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true));

        Assert.All(await h.Db.LegacyRunners.AsNoTracking().ToListAsync(), r => Assert.Null(r.RetiredAt));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ARetiredRowWhoseNameIsTheKeys_IsUnretiredByTheBeat()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        var back = Renamed("hatch", h.PersonId);
        back.RetiredAt = Now.AddMinutes(-5);
        back.RetiredBy = "other:/one";
        h.Db.LegacyRunners.Add(back);
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        var row = await h.Db.LegacyRunners.AsNoTracking().SingleAsync();
        Assert.Null(row.RetiredAt);
        Assert.Null(row.RetiredBy);
        Assert.True((await StandingAsync(h, "hatch", wall: true)).Live);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AOnceBesideALoop_RetiresNothing_AndALaterLoopBeatDoesNotMoveTheStamp()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Renamed("old:/one", h.PersonId));
        await h.Db.SaveChangesAsync();

        // The pass shares the loop's name and its (key, where): it speaks for
        // no rename, so the old row is left exactly as it was.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: RenamedWhere));
        Assert.Null((await h.Db.LegacyRunners.AsNoTracking().SingleAsync()).RetiredAt);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: RenamedWhere));
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: RenamedWhere));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: RenamedWhere));

        Assert.Equal(Now, (await h.Db.LegacyRunners.AsNoTracking().SingleAsync()).RetiredAt);
    }

    private static EfHatchRunner Tagged(string name, Guid? owner, string tags, int minutesAgo = 0, string? retiredBy = null, string? where = RenamedWhere)
    {
        var row = Renamed(name, owner, where);
        row.Tags = tags;
        row.LastSeenAt = Now.AddMinutes(-minutesAgo);
        if (retiredBy is not null) { row.RetiredAt = Now.AddMinutes(-5); row.RetiredBy = retiredBy; }
        return row;
    }

    private static async Task<EfHatchRunnerConfig?> ConfigOfAsync(Harness h) =>
        await h.Db.RunnerConfigs.AsNoTracking().SingleOrDefaultAsync(c => c.ApiKeyId == h.Caller.Key!.Id);

    [SkippableFact]
    public async Task SessionHeartbeat_TaggedRowsItRetires_AndNoConfig_CarryTheirTagsOntoANewConfig()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Tagged("old:/one", h.PersonId, "gpu\nbackend"));
        await h.Db.SaveChangesAsync();

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        var config = await ConfigOfAsync(h);
        Assert.NotNull(config);
        Assert.Equal(["gpu", "backend"], RunnerTagColumn.Read(config.Tags));
        Assert.Equal(["backend", "gpu"], Value(result).Tags!.Order());
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnExistingConfigWithNoTags_IsLeftAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        var earlier = Now.AddDays(-3);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = h.Caller.Key!.Id, Tags = "[]", UpdatedAt = earlier });
        h.Db.LegacyRunners.Add(Tagged("old:/one", h.PersonId, "gpu"));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        var config = await ConfigOfAsync(h);
        Assert.Equal("[]", config!.Tags);
        Assert.Equal(earlier, config.UpdatedAt);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnExistingTaggedConfig_IsLeftAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = h.Caller.Key!.Id, Tags = RunnerTagColumn.Write(["mine"]), UpdatedAt = Now });
        h.Db.LegacyRunners.Add(Tagged("old:/one", h.PersonId, "gpu"));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        Assert.Equal(["mine"], RunnerTagColumn.Read((await ConfigOfAsync(h))!.Tags));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnAlreadyRetiredRowAndOneRetiredNow_GiveTheirUnion()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Tagged("earlier:/two", h.PersonId, "gpu\nshared", minutesAgo: 30, retiredBy: "hatch", where: "host:/checkouts/two"));
        h.Db.LegacyRunners.Add(Tagged("old:/one", h.PersonId, "shared\nbackend", minutesAgo: 1));
        h.Db.LegacyRunners.Add(Tagged("other-key:/three", h.PersonId, "not-mine", minutesAgo: 30, retiredBy: "someone-else", where: "host:/checkouts/three"));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        Assert.Equal(["shared", "backend", "gpu"], RunnerTagColumn.Read((await ConfigOfAsync(h))!.Tags));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_RowsWithNoTags_CreateNoConfig()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Renamed("old:/one", h.PersonId));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        Assert.Null(await ConfigOfAsync(h));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_MoreTagsThanTheLimit_CarryTheMostRecentlyHeardUpToTheLimit()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Tagged("older:/one", h.PersonId, "a1\na2\na3\na4\na5", minutesAgo: 10));
        h.Db.LegacyRunners.Add(Tagged("newer:/two", h.PersonId, "b1\nb2\nb3\nb4\nb5", minutesAgo: 1));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        var tags = RunnerTagColumn.Read((await ConfigOfAsync(h))!.Tags);
        Assert.Equal(RunnerTags.MaxCount, tags.Count);
        Assert.Equal(["b1", "b2", "b3", "b4", "b5", "a1", "a2", "a3"], tags);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AOnceBeat_CarriesNothing()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, wall: true, keyOwner: PersonRole.User, connectionString: connectionString);
        h.Db.LegacyRunners.Add(Tagged("old:/one", h.PersonId, "gpu"));
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: RenamedWhere));

        Assert.Null(await ConfigOfAsync(h));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_WithNoOwnerAndTheWallUp_RetiresNothing_AndWithTheWallOffMatchesNullToNull()
    {
        var connectionString = await ConnectAsync();
        var up = await NewAsync(program: true, wall: true, connectionString: connectionString);
        up.Db.LegacyRunners.Add(Renamed("old:/one", null));
        await up.Db.SaveChangesAsync();

        await up.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        Assert.Null((await up.Db.LegacyRunners.AsNoTracking().SingleAsync()).RetiredAt);

        var connectionString2 = await ConnectAsync();
        var off = await NewAsync(program: true, connectionString: connectionString2);
        off.Db.LegacyRunners.Add(Renamed("old:/one", null));
        await off.Db.SaveChangesAsync();

        await off.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: RenamedWhere));

        Assert.Equal("hatch", (await off.Db.LegacyRunners.AsNoTracking().SingleAsync()).RetiredBy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatAtAFreeWhere_InsertsOneRowAndNarrowsItsBounds()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = h.Caller.Key!.Id, MaxRuns = 5, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, MaxRuns: 10));

        var instruction = Value(result);
        Assert.NotNull(instruction.SessionId);
        Assert.Equal(5, instruction.MaxRuns);
        Assert.Equal(1, await h.Db.RunnerSessions.CountAsync());
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatAtAnOccupiedWhere_Is409AndWritesNothing()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));
        var before = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();

        h.Time.Advance(TimeSpan.FromSeconds(20));
        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        var refusal = Assert.IsType<ConflictObjectResult>(result.Result);
        var held = Assert.IsType<RunnerSessionRefusalDto>(refusal.Value);
        Assert.Contains("hatch is already the runner on", held.Error, StringComparison.Ordinal);
        Assert.Equal(before.LastSeenAt, held.LastSeenAt);
        Assert.Equal(Horizon - 20, held.GoneInSeconds);
        Assert.Equal(1, await h.Db.RunnerSessions.CountAsync());
        var after = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(before.LastSeenAt, after.LastSeenAt);
    }

    [SkippableFact]
    public async Task EndSession_EndsThisKeysOwnSessionAndIsIdempotent()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));
        var id = (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Id;

        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsType<NoContentResult>(await h.Runners.EndSession(id, default));
        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsType<NoContentResult>(await h.Runners.EndSession(id, default));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(Now.AddSeconds(10), row.EndedAt);
    }

    [SkippableFact]
    public async Task EndSession_AnotherKeysSessionOrNoSuchId_Is404()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        var other = await h.AddKeyAsync("here:/other");
        var theirs = await h.SeedSessionAsync(other.Id, "loop", "here:/others");

        Assert.IsType<NotFoundResult>(await h.Runners.EndSession(theirs.Id, default));
        Assert.IsType<NotFoundResult>(await h.Runners.EndSession(int.MaxValue, default));
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == theirs.Id)).EndedAt);
    }

    [Fact]
    public async Task EndSession_WithNoKey_Is403()
    {
        var h = await NewAsync(nobody: true);

        var result = await h.Runners.EndSession(1, default);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatRightAfterEnd_SeedsANewSession()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));
        var first = (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Id;
        await h.Runners.EndSession(first, default);

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        Assert.IsType<RunnerInstructionDto>(result.Value);
        var rows = await h.Db.RunnerSessions.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.NotNull(rows[0].EndedAt);
        Assert.Null(rows[1].EndedAt);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatAfterTheGoneHorizon_SeedsANewSession()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));
        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        Assert.IsType<RunnerInstructionDto>(result.Value);
        Assert.Equal(2, await h.Db.RunnerSessions.CountAsync());
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ANonFreshBeat_JoinsTheLiveSessionRatherThanInsertingAnother()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));

        Assert.Equal(1, await h.Db.RunnerSessions.CountAsync());
        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(Now.AddMinutes(1), row.LastSeenAt);
        Assert.Equal(Now, row.StartedAt);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AOnceBeat_JoinsALoopSessionWithoutChangingItsKindAndElseInsertsItsOwn()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: Runner));

        Assert.Equal(1, await h.Db.RunnerSessions.CountAsync());
        Assert.Equal(EfHatchRunner.LoopKind, (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Kind);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: "here:/checkouts/two"));

        Assert.Equal(2, await h.Db.RunnerSessions.CountAsync());
        Assert.Equal(EfHatchRunner.OnceKind, (await h.Db.RunnerSessions.AsNoTracking()
            .SingleAsync(s => s.Where == "here:/checkouts/two")).Kind);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ASecondBeat_ChangesRefusesDangerousAndProjects()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, RefusesDangerous: true, Projects: ["AER"]));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: Runner, RefusesDangerous: false, Projects: ["FIL"]));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.False(row.RefusesDangerous);
        Assert.Equal("FIL", row.Projects);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABeatThatSaysNothing_LeavesRefusesDangerousAndProjectsAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, RefusesDangerous: true, Projects: ["AER"]));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.True(row.RefusesDangerous);
        Assert.Equal("AER", row.Projects);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_TagsOnABeat_AreIgnored()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Tags: ["fast"]));

        Value(result);
        Assert.Equal(1, await h.Db.RunnerSessions.CountAsync());
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatWithTheMachineFields_StoresAllSevenAndProjectsThem()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();

        await h.SessionBeatAsync(
            new RunnerHeartbeatRequest(
                Kind: "loop", Fresh: true, Where: Runner, Os: "linux", Arch: "x64", AgentVersion: "1.2.3",
                Container: true, Username: "ada", ProcessStartedAt: Now.AddMinutes(-5)),
            ip: "203.0.113.9");

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("linux", row.Os);
        Assert.Equal("x64", row.Arch);
        Assert.Equal("1.2.3", row.AgentVersion);
        Assert.True(row.Container);
        Assert.Equal("ada", row.Username);
        Assert.Equal(Now.AddMinutes(-5), row.ProcessStartedAt);
        Assert.Equal("203.0.113.9", row.Ip);

        var session = Assert.Single((await h.OneAsync()).Sessions);
        Assert.Equal("linux", session.Os);
        Assert.Equal("x64", session.Arch);
        Assert.Equal("1.2.3", session.AgentVersion);
        Assert.True(session.Container);
        Assert.Equal("ada", session.Username);
        Assert.Equal(Now.AddMinutes(-5), session.ProcessStartedAt);
        Assert.Equal("203.0.113.9", session.Ip);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnOlderClisBeatWithNoMachineFields_LeavesThemNullButStoresTheIp()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner), ip: "203.0.113.9");

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(row.Os);
        Assert.Null(row.Arch);
        Assert.Null(row.AgentVersion);
        Assert.Null(row.Username);
        Assert.Null(row.ProcessStartedAt);
        Assert.Null(row.Container);
        Assert.Equal("203.0.113.9", row.Ip);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABodyNamingIp_NeverSetsIt()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        var request = JsonSerializer.Deserialize<RunnerHeartbeatRequest>(
            """{"kind":"loop","where":"here:/checkouts/one","fresh":true,"ip":"6.6.6.6"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        await h.SessionBeatAsync(request, ip: "203.0.113.9");

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("203.0.113.9", row.Ip);
        Assert.Null(typeof(RunnerHeartbeatRequest).GetProperty("Ip"));
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterBeatOmittingTheMachineFields_LeavesThemAloneButMovesTheIp()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(
            new RunnerHeartbeatRequest(
                Kind: "loop", Fresh: true, Where: Runner, Os: "linux", Arch: "x64", AgentVersion: "1.2.3",
                Container: true, Username: "ada", ProcessStartedAt: Now.AddMinutes(-5)),
            ip: "203.0.113.9");

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner), ip: "203.0.113.10");

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("linux", row.Os);
        Assert.Equal("x64", row.Arch);
        Assert.Equal("1.2.3", row.AgentVersion);
        Assert.True(row.Container);
        Assert.Equal("ada", row.Username);
        Assert.Equal(Now.AddMinutes(-5), row.ProcessStartedAt);
        Assert.Equal("203.0.113.10", row.Ip);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnOsLongerThanTheColumn_IsTruncated()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Os: new string('x', 200)));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(64, row.Os!.Length);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatNamingTheAccelerator_StoresItOnTheSessionAndProjectsItUnchanged()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner,
            AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(25_769_803_776L, row.AcceleratorMemoryBytes);
        Assert.Equal(2, row.AcceleratorDeviceCount);
        Assert.Equal("cuda", row.AcceleratorBackend);

        var session = Assert.Single((await h.OneAsync()).Sessions);
        Assert.Equal(25_769_803_776L, session.AcceleratorMemoryBytes);
        Assert.Equal(2, session.AcceleratorDeviceCount);
        Assert.Equal("cuda", session.AcceleratorBackend);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterBeatNamingNoAccelerator_LeavesTheSessionAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner,
            AcceleratorMemoryBytes: 25_769_803_776L, AcceleratorDeviceCount: 2, AcceleratorBackend: "cuda"));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));

        var session = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(25_769_803_776L, session.AcceleratorMemoryBytes);
        Assert.Equal(2, session.AcceleratorDeviceCount);
        Assert.Equal("cuda", session.AcceleratorBackend);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_Pulling_IsWrittenAndClearedByALoopBeat_AndLeftAloneByAOnceBeat()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Pulling: true));

        var session = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.True(session.Pulling);

        // A `once` beat shares the loop session's (key, where) and must not clear it.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: Runner));
        Assert.True((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Pulling);

        // A loop beat that does not say it is pulling clears it at once.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));
        Assert.False((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Pulling);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnAcceleratorBackendLongerThanTheColumn_IsTruncated()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, AcceleratorBackend: new string('b', 200)));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(EfHatchRunner.MaxAcceleratorBackendLength, row.AcceleratorBackend!.Length);
    }

    [SkippableFact]
    public async Task GetRunners_StampsEndedAtOnASessionPastTheHorizon()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        h.Time.Advance(TimeSpan.FromSeconds(Horizon + 1));
        await h.ListAllAsync();

        Assert.Equal(h.Time.GetUtcNow(), (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).EndedAt);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_NamingModelsAndHas_StoresThemNewlineJoined()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "claude", Models: ["haiku", "sonnet"], Has: ["dotnet", "node"]));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("haiku\nsonnet", row.Models);
        Assert.Equal("dotnet\nnode", row.Has);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterBeatNamingNewOnes_Overwrites()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "claude", Models: ["haiku"], Has: ["dotnet"]));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Where: Runner, Agent: "claude", Models: ["sonnet"], Has: ["node"]));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("sonnet", row.Models);
        Assert.Equal("node", row.Has);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_NamingAnImage_StoresAndProjectsIt()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Image: "ghcr.io/o/r/hatch-runner:abc123"));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", row.Image);

        var session = Assert.Single((await h.OneAsync()).Sessions);
        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", session.Image);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_NamingALauncher_StoresAndProjectsIt()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, LauncherVersion: 0));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(0, row.LauncherVersion);

        // The session carries the raw number; only the runner answers behind.
        var session = Assert.Single((await h.OneAsync()).Sessions);
        Assert.Equal(0, session.LauncherVersion);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AFreshBeatOnANewSessionWithNoImage_StoresNone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        // A fresh session - a restart onto the generic image - carries nothing
        // forward from any prior incarnation: there is no row yet for it to
        // read one off.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(row.Image);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterBeatWithNoImage_LeavesThePriorOneAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Image: "ghcr.io/o/r/hatch-runner:abc123"));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("ghcr.io/o/r/hatch-runner:abc123", row.Image);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnImageLongerThanTheColumn_IsTruncated()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Image: new string('i', EfHatchRunner.MaxImageLength + 20)));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(EfHatchRunner.MaxImageLength, row.Image!.Length);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABeatOmittingThem_LeavesThemUntouched()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "claude", Models: ["haiku"], Has: ["dotnet"]));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("haiku", row.Models);
        Assert.Equal("dotnet", row.Has);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABadDependency_Is400AndWritesNoRow()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        var result = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Has: ["not a dependency"]));

        Assert.Equal(DependencySet.Normalise(["not a dependency"], out _), Reason(result.Result));
        Assert.Equal(0, await h.Db.RunnerSessions.CountAsync());
    }

    // ---- Hold: which local models fit this runner's own machine (HA-2424) ----

    [SkippableFact]
    public async Task SessionHeartbeat_AModelSmallerThanTheReportedMemory_IsHeld()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.Db.LocalModels.Add(new EfHatchLocalModel
        {
            OllamaId = "fake:1b", ContextLengthTokens = 8_000, MemoryFootprintBytes = 1_000_000_000L, CreatedBy = "Nathan", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var result = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "ollama", AcceleratorMemoryBytes: 2_000_000_000L)));

        Assert.Equal(["fake:1b"], result.Hold);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AModelBiggerThanTheReportedMemory_IsNotHeld()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.Db.LocalModels.Add(new EfHatchLocalModel
        {
            OllamaId = "fake:7b", ContextLengthTokens = 8_000, MemoryFootprintBytes = 5_000_000_000L, CreatedBy = "Nathan", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var result = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "ollama", AcceleratorMemoryBytes: 2_000_000_000L)));

        Assert.Empty(result.Hold);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AModelTheSessionRefuses_IsNotHeld()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();
        h.Db.LocalModels.Add(new EfHatchLocalModel
        {
            OllamaId = "fake:1b", ContextLengthTokens = 8_000, MemoryFootprintBytes = 1_000_000_000L, CreatedBy = "Nathan", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Agent: "ollama", AcceleratorMemoryBytes: 2_000_000_000L));

        await h.PutRefusedAsync(h.Caller.Key.Name, ["fake:1b"]);
        var result = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Agent: "ollama", AcceleratorMemoryBytes: 2_000_000_000L)));

        Assert.Empty(result.Hold);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_NamingNoAgentOrNoAcceleratorMemory_HoldsNothing()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        h.Db.LocalModels.Add(new EfHatchLocalModel
        {
            OllamaId = "fake:1b", ContextLengthTokens = 8_000, MemoryFootprintBytes = 1_000_000_000L, CreatedBy = "Nathan", CreatedAt = Now,
        });
        await h.Db.SaveChangesAsync();

        var noAgent = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, AcceleratorMemoryBytes: 2_000_000_000L)));
        Assert.Empty(noAgent.Hold);

        var noMemory = Value(await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: "another", Agent: "ollama")));
        Assert.Empty(noMemory.Hold);
    }

    [Fact]
    public async Task GetRunner_OfABeatLessKeyWithALiveSession_ShowsItsModelsAndHas()
    {
        var h = await NewAsync();
        var key = await h.AddKeyAsync("hatch");
        await h.SeedSessionAsync(key.Id, "loop", Runner, models: "haiku\nsonnet", has: "dotnet");

        var dto = await h.GetAsync("hatch");

        Assert.Equal(["haiku", "sonnet"], dto!.Models);
        Assert.Equal(["dotnet"], dto.Has);
    }

    // ---- Session controls ----

    [Fact]
    public async Task PatchSession_SetsOneSessionsStateAndLeavesItsSiblingAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var one = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        var two = await h.SeedSessionAsync(key.Id, "loop", "here:/two");

        await h.PatchSessionAsync(Runner, one.Id, new RunnerSessionPatchRequest(State: "paused"));

        Assert.Equal("paused", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == one.Id)).State);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == two.Id)).State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("halt")]
    public async Task PatchSession_ABadOrAbsentState_Is400AndWritesNothing(string? sent)
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PatchRunnerSession(Runner, session.Id, new RunnerSessionPatchRequest(State: sent), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("a runner is running, paused, stopping", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task PatchSession_UnknownName_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        var refusal = await h.Runners.PatchRunnerSession("nowhere:/tree", 1, new RunnerSessionPatchRequest(State: "paused"), default);

        Assert.IsType<NotFoundResult>(refusal.Result);
    }

    [Fact]
    public async Task PatchSession_IdUnderAnotherKey_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        var other = await h.AddKeyAsync("here:/other");
        var session = await h.SeedSessionAsync(other.Id, "loop");

        var refusal = await h.Runners.PatchRunnerSession(Runner, session.Id, new RunnerSessionPatchRequest(State: "paused"), default);

        Assert.IsType<NotFoundResult>(refusal.Result);
    }

    [Fact]
    public async Task PatchSession_ByAnotherPerson_Is403NamingTheOwnerAndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PatchRunnerSession(Runner, session.Id, new RunnerSessionPatchRequest(State: "paused"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("Alice", Reason(refusal.Result), StringComparison.Ordinal);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task PatchSession_ByAnAdmin_IsAllowed()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        await h.PatchSessionAsync(Runner, session.Id, new RunnerSessionPatchRequest(State: "paused"));

        Assert.Equal("paused", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task PatchSession_ByAKey_Is403AndWritesNothing()
    {
        var h = await NewAsync(program: true, wall: true);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PatchRunnerSession(Runner, session.Id, new RunnerSessionPatchRequest(State: "paused"), default);

        Assert.Equal(403, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task OrderSession_Work_LandsOnTheSessionRowNotTheBeatOrSibling()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop"));
        var one = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        var two = await h.SeedSessionAsync(key.Id, "loop", "here:/two");
        var issue = await h.FileAsync();

        await h.OrderSessionAsync(Runner, one.Id, new RunnerOrderRequest("work", issue.Key));

        var ordered = await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == one.Id);
        Assert.Equal("work", ordered.OrderKind);
        Assert.Equal(issue.Key, ordered.OrderKey);
        Assert.Equal("Nathan", ordered.OrderedBy);
        Assert.NotNull(ordered.OrderedAt);

        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == two.Id)).OrderKind);
        Assert.Null((await h.RowAsync()).OrderKind);
    }

    [Fact]
    public async Task OrderSession_Pass_LandsOnTheSessionRowWithNoKey()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        await h.OrderSessionAsync(Runner, session.Id, new RunnerOrderRequest("pass"));

        var ordered = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("pass", ordered.OrderKind);
        Assert.Null(ordered.OrderKey);
    }

    [Fact]
    public async Task OrderSession_Work_WritesTheOrderedEvent()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        var issue = await h.FileAsync();

        await h.OrderSessionAsync(Runner, session.Id, new RunnerOrderRequest("work", issue.Key));

        var last = Assert.Single(await h.EventsAsync(issue.Key), e => e.Kind == EfHatchIssueEvent.Ordered);
        Assert.Equal("Nathan", last.Actor);
        Assert.Contains(Runner, last.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_ABadKind_Is400()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("sleep"), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("an order is work, pass", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_WorkWithNoKey_Is400()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("work"), default);

        Assert.Equal(400, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("work names an issue", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_WorkNamingAnIssueThatDoesNotExist_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("work", "AER-999"), default);

        Assert.Equal(404, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("AER-999", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_AOnceSession_Is409()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "once");

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("single increment", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_AStoppingSession_Is409()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        session.State = EfHatchRunner.Stopping;
        await h.Db.SaveChangesAsync();

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        Assert.Contains("stopping", Reason(refusal.Result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderSession_AHeldOrder_Is409UntilWithdrawn()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        var issue = await h.FileAsync();
        await h.OrderSessionAsync(Runner, session.Id, new RunnerOrderRequest("work", issue.Key));

        var refusal = await h.Runners.PostRunnerSessionOrder(Runner, session.Id, new RunnerOrderRequest("pass"), default);

        Assert.Equal(409, ((ObjectResult)refusal.Result!).StatusCode);
        var reason = Reason(refusal.Result);
        Assert.Contains("work", reason, StringComparison.Ordinal);
        Assert.Contains(issue.Key, reason, StringComparison.Ordinal);
        Assert.Contains("withdraw it first", reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteSessionOrder_ClearsOnlyThatSessionsOrder()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var one = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        var two = await h.SeedSessionAsync(key.Id, "loop", "here:/two");
        var issue = await h.FileAsync();
        await h.OrderSessionAsync(Runner, one.Id, new RunnerOrderRequest("work", issue.Key));
        await h.OrderSessionAsync(Runner, two.Id, new RunnerOrderRequest("pass"));

        var result = await h.WithdrawSessionAsync(Runner, one.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == one.Id)).OrderKind);
        Assert.Equal("pass", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == two.Id)).OrderKind);
    }

    [Fact]
    public async Task DeleteSessionOrder_OnAnUnorderedSession_Is204AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        var seenAt = session.LastSeenAt;

        var result = await h.WithdrawSessionAsync(Runner, session.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(seenAt, (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).LastSeenAt);
    }

    // ---- Lifting a board pause (HA-2458) ----

    private static async Task PauseAsync(Harness h, EfHatchRunnerSession session, DateTimeOffset until, string kind = RunnerAgentDownKinds.BoardPaused, int streak = 0)
    {
        session.AgentDownUntil = until;
        session.AgentDownKind = kind;
        session.AgentDownLine = "3 sessions in a row ended in error without spending a token, the last on AER-1";
        session.PauseStreak = streak;
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task LiftPause_ClearsTheFieldsAndTheStreak_AndLeavesASiblingAtAnotherCheckoutAlone()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var one = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        var two = await h.SeedSessionAsync(key.Id, "loop", "here:/two");
        await PauseAsync(h, one, Now.AddMinutes(30));
        await PauseAsync(h, two, Now.AddMinutes(30));

        var result = await h.LiftPauseAsync(Runner, one.Id);

        Assert.IsType<NoContentResult>(result);
        var lifted = await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == one.Id);
        Assert.Null(lifted.AgentDownUntil);
        Assert.Null(lifted.AgentDownKind);
        Assert.Null(lifted.AgentDownLine);
        Assert.Equal(0, lifted.PauseStreak);

        var untouched = await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == two.Id);
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, untouched.AgentDownKind);
        Assert.NotNull(untouched.AgentDownUntil);
    }

    [Fact]
    public async Task LiftPause_AtTheSameCheckout_ClearsAnEndedRowToo()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var ended = await h.SeedSessionAsync(key.Id, "loop", "here:/one", endedAt: Now);
        var live = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        await PauseAsync(h, ended, Now.AddMinutes(30));
        await PauseAsync(h, live, Now.AddMinutes(30));

        var result = await h.LiftPauseAsync(Runner, live.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == ended.Id)).AgentDownUntil);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == live.Id)).AgentDownUntil);
    }

    [Fact]
    public async Task LiftPause_AllowsTheNextHeartbeatToReadTheStoredState()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop", Runner);
        await PauseAsync(h, session, Now.AddMinutes(30));

        // While the board's own pause is still live, the runner's own report is ignored.
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, AgentDown: false));
        Assert.Equal(
            RunnerAgentDownKinds.BoardPaused, (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).AgentDownKind);

        await h.LiftPauseAsync(Runner, session.Id);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, AgentDown: false));

        var after = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(after.AgentDownKind);
        Assert.Null(after.AgentDownUntil);
    }

    [Theory]
    [InlineData(RunnerAgentDownKinds.NotStarting)]
    [InlineData(RunnerAgentDownKinds.SignedOut)]
    public async Task LiftPause_OnTheRunnersOwnPause_Is409AndWritesNothing(string kind)
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        await PauseAsync(h, session, Now.AddMinutes(30), kind: kind);

        var refusal = Assert.IsType<ConflictObjectResult>(await h.LiftPauseAsync(Runner, session.Id));

        Assert.Equal(409, refusal.StatusCode);
        Assert.Contains("the runner's own", refusal.Value!.ToString(), StringComparison.Ordinal);
        var untouched = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(kind, untouched.AgentDownKind);
        Assert.NotNull(untouched.AgentDownUntil);
    }

    [Fact]
    public async Task LiftPause_OnASessionNotPaused_Is204AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        var seenAt = session.LastSeenAt;

        var result = await h.LiftPauseAsync(Runner, session.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(seenAt, (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).LastSeenAt);
    }

    [Fact]
    public async Task LiftPause_OnAPauseThatHasPassed_Is204AndWritesNothing()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        await PauseAsync(h, session, Now.AddMinutes(-1));

        var result = await h.LiftPauseAsync(Runner, session.Id);

        Assert.IsType<NoContentResult>(result);
        var untouched = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, untouched.AgentDownKind);
        Assert.Equal(Now.AddMinutes(-1), untouched.AgentDownUntil);
    }

    [Fact]
    public async Task LiftPause_ByAKey_Is403AndWritesNothing()
    {
        var h = await NewAsync(program: true, wall: true);
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        await PauseAsync(h, session, Now.AddMinutes(30));

        var refusal = Assert.IsType<ObjectResult>(await h.LiftPauseAsync(Runner, session.Id));

        Assert.Equal(403, refusal.StatusCode);
        var untouched = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(RunnerAgentDownKinds.BoardPaused, untouched.AgentDownKind);
    }

    [Fact]
    public async Task LiftPause_ByAKeylessRunnerWithTheWallOff_Is403()
    {
        var h = await NewAsync(wall: false, nobody: true);
        h.Caller.Local = new Actor(ActorKind.Key, Guid.NewGuid(), "a-runner");
        var key = await h.AddKeyAsync(Runner);
        var session = await h.SeedSessionAsync(key.Id, "loop");
        await PauseAsync(h, session, Now.AddMinutes(30));

        var refusal = Assert.IsType<ObjectResult>(await h.LiftPauseAsync(Runner, session.Id));

        Assert.Equal(403, refusal.StatusCode);
    }

    [Fact]
    public async Task LiftPause_UnknownName_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        Assert.IsType<NotFoundResult>(await h.LiftPauseAsync("nowhere:/tree", 1));
    }

    [Fact]
    public async Task LiftPause_IdUnderAnotherKey_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        await h.AddKeyAsync(Runner);
        var other = await h.AddKeyAsync("here:/other");
        var session = await h.SeedSessionAsync(other.Id, "loop");

        Assert.IsType<NotFoundResult>(await h.LiftPauseAsync(Runner, session.Id));
    }

    [Fact]
    public async Task PauseAll_OnlyPausesLiveLoopSessionsUnderThisKey()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        var other = await h.AddKeyAsync("here:/other");

        var liveOne = await h.SeedSessionAsync(key.Id, "loop", "here:/one");
        var liveTwo = await h.SeedSessionAsync(key.Id, "loop", "here:/two");
        var once = await h.SeedSessionAsync(key.Id, "once", "here:/once");
        var ended = await h.SeedSessionAsync(key.Id, "loop", "here:/ended", endedAt: Now);
        var pastHorizon = await h.SeedSessionAsync(
            key.Id, "loop", "here:/past", lastSeenAt: Now - TimeSpan.FromSeconds(Horizon + 1));
        var othersSession = await h.SeedSessionAsync(other.Id, "loop", "here:/others");

        var result = await h.PauseAllAsync(Runner);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal("paused", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == liveOne.Id)).State);
        Assert.Equal("paused", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == liveTwo.Id)).State);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == once.Id)).State);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == ended.Id)).State);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == pastHorizon.Id)).State);
        Assert.Equal("running", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync(s => s.Id == othersSession.Id)).State);
    }

    [Fact]
    public async Task StopAll_SetsStoppingOnEveryLiveLoopSession()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        await h.SeedSessionAsync(key.Id, "loop");

        await h.StopAllAsync(Runner);

        Assert.Equal("stopping", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).State);
    }

    [Fact]
    public async Task PauseAll_WithNoLiveSessions_IsStill204()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);
        var key = await h.AddKeyAsync(Runner);
        await h.SeedSessionAsync(key.Id, "once");

        Assert.IsType<NoContentResult>(await h.PauseAllAsync(Runner));
    }

    [Fact]
    public async Task PauseAll_UnknownName_Is404()
    {
        var h = await NewAsync(wall: true, role: PersonRole.Admin);

        Assert.IsType<NotFoundResult>(await h.PauseAllAsync("nowhere:/tree"));
    }

    [Fact]
    public async Task PauseAll_ByAnotherPerson_Is403NamingTheOwner()
    {
        var h = await NewAsync(wall: true, role: PersonRole.User);
        var alice = h.Actors.AddPerson("Alice");
        var key = await h.AddKeyAsync(Runner, alice.Id);
        await h.SeedSessionAsync(key.Id, "loop");

        var refusal = Assert.IsType<ObjectResult>(await h.PauseAllAsync(Runner));

        Assert.Equal(403, refusal.StatusCode);
        Assert.Contains("Alice", refusal.Value!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StopAll_ByAKey_Is403()
    {
        var h = await NewAsync(program: true, wall: true);
        var key = await h.AddKeyAsync(Runner);
        await h.SeedSessionAsync(key.Id, "loop");

        var refusal = Assert.IsType<ObjectResult>(await h.StopAllAsync(Runner));

        Assert.Equal(403, refusal.StatusCode);
    }

    [Fact]
    public void TheSessionControlRoutes_ArePersonOnly()
    {
        Assert.False(Guard(nameof(RunnersController.PatchRunnerSession))!.AcceptKey);
        Assert.False(Guard(nameof(RunnersController.PostRunnerSessionOrder))!.AcceptKey);
        Assert.False(Guard(nameof(RunnersController.DeleteRunnerSessionOrder))!.AcceptKey);
        Assert.False(Guard(nameof(RunnersController.DeleteRunnerSessionPause))!.AcceptKey);
        Assert.False(Guard(nameof(RunnersController.PauseAll))!.AcceptKey);
        Assert.False(Guard(nameof(RunnersController.StopAll))!.AcceptKey);
    }

    // ---- Signing ----

    private const string OtherRunner = "here:/checkouts/two";

    /// <summary>The key the session beats are made under, written to the core database so the runner is keyed.</summary>
    private static async Task KeyTheCallerAsync(Harness h)
    {
        h.CoreDb.ApiKeys.Add(new EfApiKey
        {
            Id = h.Caller.Key!.Id, Name = h.Caller.Key.Name, Hash = h.Caller.Key.Hash, Prefix = h.Caller.Key.Prefix, CreatedAt = Now,
        });
        await h.CoreDb.SaveChangesAsync();
    }

    [SkippableTheory]
    [InlineData("works", "works", null)]
    [InlineData("off", "off", null)]
    [InlineData("fails", "fails", "no secret key")]
    [InlineData(" WORKS ", "works", null)]
    public async Task SessionHeartbeat_ASigningWord_IsStoredAndCarriedOnTheRunner(string sent, string stored, string? why)
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: sent, SigningWhy: why));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(stored, row.Signing);
        Assert.Equal(why, row.SigningWhy);
        var runner = await h.OneAsync();
        Assert.Equal(stored, runner.Signing);
        Assert.Equal(why, runner.SigningWhy);
    }

    [SkippableTheory]
    [InlineData("works")]
    [InlineData("off")]
    public async Task SessionHeartbeat_AReasonBesideAnyWordButFails_IsDropped(string word)
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: word, SigningWhy: "stale"));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(word, row.Signing);
        Assert.Null(row.SigningWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnUnknownSigningWord_IsStoredAsNoAnswerAndTheBeatIsAccepted()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        var seeded = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: "maybe", SigningWhy: "x"));
        Assert.IsType<RunnerInstructionDto>(seeded.Value);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Signing);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Signing: "works"));
        var touched = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Signing: "perhaps", SigningWhy: "x"));

        Assert.IsType<RunnerInstructionDto>(touched.Value);
        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(row.Signing);
        Assert.Null(row.SigningWhy);
        Assert.Null((await h.OneAsync()).Signing);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABeatWithNoSigning_LeavesTheStoredAnswerAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: "fails", SigningWhy: "no agent"));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("fails", row.Signing);
        Assert.Equal("no agent", row.SigningWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterBeat_ChangesTheAnswerAndDropsAnOldReason()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: "fails", SigningWhy: "no agent"));
        Assert.Equal("no agent", (await h.OneAsync()).SigningWhy);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Signing: "works"));

        var runner = await h.OneAsync();
        Assert.Equal("works", runner.Signing);
        Assert.Null(runner.SigningWhy);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).SigningWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AReasonPastTwoHundredCharacters_IsCutAndKeptToOneLine()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Signing: "fails", SigningWhy: new string('x', 500) + "\nsecond line"));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(new string('x', 200), row.SigningWhy);
    }

    [SkippableFact]
    public async Task ARunnerServingTwoLiveSessions_ReadsAsTheWorstOfThem()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: "works"));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: OtherRunner, Signing: "off"));
        Assert.Equal("off", (await h.OneAsync()).Signing);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Signing: "fails", SigningWhy: "no agent"));
        var runner = await h.OneAsync();
        Assert.Equal("fails", runner.Signing);
        Assert.Equal("no agent", runner.SigningWhy);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Signing: "works"));
        Assert.Equal("off", (await h.OneAsync()).Signing);
    }

    [SkippableFact]
    public async Task ARunnerThatNeverSaid_CarriesNoSigning()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        var runner = await h.OneAsync();
        Assert.Null(runner.Signing);
        Assert.Null(runner.SigningWhy);
    }

    [SkippableFact]
    public async Task AKeyWithAConfigRow_StillCarriesTheSigningItsSessionSaid()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = h.Caller.Key!.Id, MaxRuns = 5, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Signing: "fails", SigningWhy: "no agent"));

        var runner = await h.OneAsync();
        Assert.Equal("fails", runner.Signing);
        Assert.Equal("no agent", runner.SigningWhy);
    }

    // ---- Forge ----

    [SkippableTheory]
    [InlineData("works", "works", null, null)]
    [InlineData("fails", "fails", "bad credentials", "bad credentials")]
    [InlineData(" FAILS ", "fails", "bad credentials", "bad credentials")]
    [InlineData("works", "works", "stale", null)]
    public async Task SessionHeartbeat_AForgeWord_IsStoredOnTheSessionAndCarriedOnTheRunner(string sent, string stored, string? why, string? keptWhy)
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: sent, ForgeWhy: why));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(stored, row.Forge);
        Assert.Equal(keptWhy, row.ForgeWhy);
        var runner = await h.OneAsync();
        Assert.Equal(stored, runner.Forge);
        Assert.Equal(keptWhy, runner.ForgeWhy);
        var session = Assert.Single(runner.Sessions);
        Assert.Equal(stored, session.Forge);
        Assert.Equal(keptWhy, session.ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AForgeReasonPastTwoHundredCharacters_IsCutAndKeptToOneLine()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Forge: "fails", ForgeWhy: new string('x', 500) + "\nsecond line"));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal(new string('x', 200), row.ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AForgeTwoLineReason_IsKeptToTheFirstLine()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Forge: "fails", ForgeWhy: "bad credentials\nsecond line"));

        Assert.Equal("bad credentials", (await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALaterForgeWorks_ClearsTheReason()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "fails", ForgeWhy: "bad credentials"));
        Assert.Equal("bad credentials", (await h.OneAsync()).ForgeWhy);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "works"));

        var runner = await h.OneAsync();
        Assert.Equal("works", runner.Forge);
        Assert.Null(runner.ForgeWhy);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ABeatWithNoForge_LeavesBothAlone()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "fails", ForgeWhy: "bad credentials"));

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "once", Where: Runner));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("fails", row.Forge);
        Assert.Equal("bad credentials", row.ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_AnUnknownForgeWord_IsStoredAsNoAnswerAndTheBeatIsAccepted()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        var seeded = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "maybe", ForgeWhy: "x"));
        Assert.IsType<RunnerInstructionDto>(seeded.Value);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).Forge);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "works"));
        var touched = await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "perhaps", ForgeWhy: "x"));

        Assert.IsType<RunnerInstructionDto>(touched.Value);
        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(row.Forge);
        Assert.Null(row.ForgeWhy);
        Assert.Null((await h.OneAsync()).Forge);
    }

    [SkippableFact]
    public async Task ARunnerServingTwoLiveSessions_ReadsTheWorstForge_AndAnEndedSessionDoesNotCount()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "works"));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: OtherRunner, Forge: "works"));
        Assert.Equal("works", (await h.OneAsync()).Forge);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "fails", ForgeWhy: "bad credentials"));
        var runner = await h.OneAsync();
        Assert.Equal("fails", runner.Forge);
        Assert.Equal("bad credentials", runner.ForgeWhy);
        Assert.Equal(["fails", "works"], runner.Sessions.Select(x => x.Forge).Order());

        var failing = await h.Db.RunnerSessions.SingleAsync(x => x.Forge == "fails");
        failing.EndedAt = Now;
        await h.Db.SaveChangesAsync();

        runner = await h.OneAsync();
        Assert.Equal("works", runner.Forge);
        Assert.Null(runner.ForgeWhy);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ALimitedForge_IsStoredWithItsTimeAndReadBackOnRowRunnerAndSession()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        var until = Now.AddMinutes(40);

        // Sent with an offset: the board keeps the instant, in UTC.
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Forge: " Limited ", ForgeWhy: "stale", ForgeUntil: until.ToOffset(TimeSpan.FromHours(5))));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Equal("limited", row.Forge);
        Assert.Null(row.ForgeWhy);
        Assert.Equal(until, row.ForgeUntil);
        Assert.Equal(TimeSpan.Zero, row.ForgeUntil!.Value.Offset);
        var runner = await h.OneAsync();
        Assert.Equal("limited", runner.Forge);
        Assert.Equal(until, runner.ForgeUntil);
        var session = Assert.Single(runner.Sessions);
        Assert.Equal("limited", session.Forge);
        Assert.Equal(until, session.ForgeUntil);
    }

    [SkippableTheory]
    [InlineData(null)]
    [InlineData(-60)]
    [InlineData(0)]
    public async Task SessionHeartbeat_ALimitedForgeWithNoTimeOrAPastOne_IsStoredAsNothing(int? secondsFromNow)
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(
            Kind: "loop", Fresh: true, Where: Runner, Forge: "limited",
            ForgeUntil: secondsFromNow is { } s ? Now.AddSeconds(s) : null));

        var row = await h.Db.RunnerSessions.AsNoTracking().SingleAsync();
        Assert.Null(row.Forge);
        Assert.Null(row.ForgeWhy);
        Assert.Null(row.ForgeUntil);
        Assert.Null((await h.OneAsync()).Forge);
    }

    [SkippableFact]
    public async Task SessionHeartbeat_ATimeBesideAnotherWord_IsNotKept_AndALaterWordClearsIt()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "works", ForgeUntil: Now.AddHours(1)));
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).ForgeUntil);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "limited", ForgeUntil: Now.AddHours(1)));
        Assert.Equal(Now.AddHours(1), (await h.OneAsync()).ForgeUntil);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "works"));
        var runner = await h.OneAsync();
        Assert.Equal("works", runner.Forge);
        Assert.Null(runner.ForgeUntil);
        Assert.Null((await h.Db.RunnerSessions.AsNoTracking().SingleAsync()).ForgeUntil);
    }

    [SkippableFact]
    public async Task ALimitedForge_ReadsNoWordOnceItsTimePasses_EvenForALoopThatStoppedBeating()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "limited", ForgeUntil: Now.AddSeconds(30)));
        Assert.Equal("limited", (await h.OneAsync()).Forge);

        h.Time.Advance(TimeSpan.FromSeconds(31));

        var runner = await h.OneAsync();
        Assert.Null(runner.Forge);
        Assert.Null(runner.ForgeUntil);
        var session = Assert.Single(runner.Sessions);
        Assert.Null(session.Forge);
        Assert.Null(session.ForgeUntil);
    }

    [SkippableFact]
    public async Task ARunnerServingTwoLiveSessions_ReadsTheLatestLimit_AndFailsBeatsLimited()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "limited", ForgeUntil: Now.AddMinutes(10)));
        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: OtherRunner, Forge: "limited", ForgeUntil: Now.AddMinutes(30)));
        var runner = await h.OneAsync();
        Assert.Equal("limited", runner.Forge);
        Assert.Equal(Now.AddMinutes(30), runner.ForgeUntil);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Where: Runner, Forge: "fails", ForgeWhy: "bad credentials"));
        runner = await h.OneAsync();
        Assert.Equal("fails", runner.Forge);
        Assert.Equal("bad credentials", runner.ForgeWhy);
        Assert.Null(runner.ForgeUntil);
    }

    [Fact]
    public void ALimitedForge_IsNotAForgeThatFails_ForDispatch()
    {
        var limited = NewSession(Guid.NewGuid(), Now, Runner);
        limited.Forge = "limited";
        limited.ForgeUntil = Now.AddHours(1);

        var declaration = RunnerDeclaration.ForgeDeclarationOf("runner", [limited], Now);

        Assert.Equal("limited", declaration.State);
        Assert.False(declaration.Fails);
    }

    [SkippableFact]
    public async Task ARunnerThatNeverSaid_CarriesNoForge()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner));

        var runner = await h.OneAsync();
        Assert.Null(runner.Forge);
        Assert.Null(runner.ForgeWhy);
        Assert.Null(Assert.Single(runner.Sessions).Forge);
    }

    [SkippableFact]
    public async Task AKeyWithAConfigRow_StillCarriesTheForgeItsSessionSaid()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);
        await KeyTheCallerAsync(h);
        h.Db.RunnerConfigs.Add(new EfHatchRunnerConfig { ApiKeyId = h.Caller.Key!.Id, MaxRuns = 5, UpdatedAt = Now });
        await h.Db.SaveChangesAsync();

        await h.SessionBeatAsync(new RunnerHeartbeatRequest(Kind: "loop", Fresh: true, Where: Runner, Forge: "fails", ForgeWhy: "bad credentials"));

        var runner = await h.OneAsync();
        Assert.Equal("fails", runner.Forge);
        Assert.Equal("bad credentials", runner.ForgeWhy);
    }

    [SkippableFact]
    public async Task TheLegacyRoute_IgnoresBothForgeFields()
    {
        var connectionString = await ConnectAsync();
        var h = await NewAsync(program: true, connectionString: connectionString);

        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Kind: "loop", Forge: "fails", ForgeWhy: "bad credentials"));

        var runner = await h.OneAsync();
        Assert.Null(runner.Forge);
        Assert.Null(runner.ForgeWhy);
    }

    private static async Task<string> ConnectAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the session heartbeat calls MarkGoneAsync and " +
            "TrimHistoryAsync, which EF's in-memory provider cannot execute. Run `make test-api-db`, or " +
            "point the variable at a scratch database.");

        return await HatchDatabase.PrepareAsync();
    }

    // ---- Harness ----

    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The horizon these tests judge against, short enough to step over inside one.</summary>
    private const int Horizon = 60;

    // ---- A scoped caller and a project they cannot see ----

    [Fact]
    public async Task AHeldClaimOnAHiddenIssue_ShowsNoClaimAndNoChatter_ToAScopedViewer()
    {
        var h = await NewAsync();
        var visible = await h.AddProjectAsync("AAA");
        var hidden = await h.AddProjectAsync("BBB");
        var issue = await h.FileAsync(projectId: hidden);
        await h.ClaimAsync(issue.Key, Runner, chatter: "make test-api");
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest(Line: "claimed a ticket", Where: Runner));

        var everything = await h.OneAsync();
        Assert.Equal(issue.Key, everything.ClaimKey);

        var (runners, _) = h.ScopedTo(ScopeSeed.Only(visible));
        var scoped = Assert.Single(Value(await runners.GetRunners(default, live: true)));

        Assert.Equal(Runner, scoped.Name);
        Assert.Null(scoped.ClaimKey);
        Assert.Null(scoped.ClaimStatus);
        Assert.NotEqual("make test-api", scoped.Line);
    }

    [Fact]
    public async Task DrivesTold_NamingAHiddenProject_IsCutToTheViewersOwn()
    {
        var h = await NewAsync();
        var visible = await h.AddProjectAsync("AAA");
        await h.AddProjectAsync("BBB");
        var key = await h.AddKeyAsync("session-only");
        var session = NewSession(key.Id, Now, Runner);
        session.DrivesTold = "AAA\nBBB";
        h.Db.RunnerSessions.Add(session);
        await h.Db.SaveChangesAsync();

        Assert.Equal(["AAA", "BBB"], (await h.OneAsync()).DrivesTold);

        var (runners, _) = h.ScopedTo(ScopeSeed.Only(visible));
        var scoped = Assert.Single(Value(await runners.GetRunners(default, live: true)));

        Assert.Equal(["AAA"], scoped.DrivesTold);
    }

    [Fact]
    public async Task APatchedUnder_NamingAHiddenOrAnAbsentIssue_IsTheSame404()
    {
        var h = await NewAsync();
        var visible = await h.AddProjectAsync("AAA");
        var hidden = await h.AddProjectAsync("BBB");
        Assert.Equal("AAA-1", (await h.FileAsync(projectId: visible)).Key);
        Assert.Equal("BBB-1", (await h.FileAsync(projectId: hidden)).Key);
        await h.BeatAsync(Runner, new RunnerHeartbeatRequest());

        var (runners, _) = h.ScopedTo(ScopeSeed.Only(visible));

        var behindTheScope = await runners.PatchRunner(Runner, new RunnerPatchRequest(Under: "BBB-1"), default);
        var absent = await runners.PatchRunner(Runner, new RunnerPatchRequest(Under: "BBB-99"), default);

        Assert.IsType<NotFoundObjectResult>(behindTheScope.Result);
        Assert.IsType<NotFoundObjectResult>(absent.Result);
        Assert.Equal("there is no issue BBB-1", Reason(behindTheScope.Result));
        Assert.Equal("there is no issue BBB-99", Reason(absent.Result));

        // Nothing was written, and the one the viewer can see is taken.
        Assert.Null((await h.OneAsync()).Under);
        Assert.Equal("AAA-1", Value(await runners.PatchRunner(Runner, new RunnerPatchRequest(Under: "AAA-1"), default)).Under);
    }

    [Fact]
    public async Task ACreateOrARekey_OntoAHiddenProjectsKey_Is409NotAnException()
    {
        var h = await NewAsync();
        var visible = await h.AddProjectAsync("AAA");
        await h.AddProjectAsync("BBB");

        var (_, projects) = h.ScopedTo(ScopeSeed.Only(visible));

        var created = await projects.CreateProject(new ProjectCreateRequest("BBB", "Another"), default);
        Assert.IsType<ConflictObjectResult>(created.Result);
        Assert.Equal("BBB is already taken", Reason(created.Result));

        var rekeyed = await projects.PatchProject(visible, new ProjectPatchRequest(null, Key: "bbb"), default);
        Assert.IsType<ConflictObjectResult>(rekeyed.Result);
        Assert.Equal("BBB is already taken", Reason(rekeyed.Result));

        Assert.Equal("AAA", (await h.Db.Projects.SingleAsync(p => p.Id == visible)).Key);
    }

    private sealed class Harness
    {
        public required RunnersController Runners { get; init; }
        public required IssuesController Issues { get; init; }
        public required HatchContext Db { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required int ProjectId { get; init; }
        public required StubActorDirectory Actors { get; init; }
        public required Guid PersonId { get; init; }
        public required StubCaller Caller { get; init; }
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required Func<HatchContext, RunnersController> BuildRunners { get; init; }
        public required Func<HatchContext, ProjectsController> BuildProjects { get; init; }
        public required Func<AttentionController> BuildAttention { get; init; }

        /// <summary>A fresh <see cref="TrainReadyCheck"/> over the shared store - fresh because its own cache between <c>ReadAsync</c> and <c>DescribeAsync</c> is good for one sweep only.</summary>
        public required Func<TrainReadyCheck> BuildGooseCheck { get; init; }

        /// <summary>One sweep of the goose's <c>train-ready</c> check: run it, then save - <see cref="FindingCheck.RunAsync"/> never saves on its own.</summary>
        public async Task SweepGooseAsync()
        {
            await BuildGooseCheck().RunAsync(default);
            await Db.SaveChangesAsync();
        }

        private int nextRepoOrder;

        /// <summary>
        /// The same store asked through a caller who may see only <paramref name="visible"/>: a second
        /// <see cref="RunnersController"/> and <see cref="ProjectsController"/> over a scoped context.
        /// </summary>
        public (RunnersController Runners, ProjectsController Projects) ScopedTo(VisibleProjects visible)
        {
            var scoped = ScopeSeed.Request(Options, visible);
            return (BuildRunners(scoped), BuildProjects(scoped));
        }

        public async Task<IssueDto> FileAsync(string title = "a thing", int? projectId = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(projectId ?? ProjectId, "task", title, null, null, null, null), default));

        /// <summary>A project beside the shared one, written straight to the table, and its id.</summary>
        public async Task<int> AddProjectAsync(string key)
        {
            var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();
            return project.Id;
        }

        /// <summary>A remote bound to the shared project, written straight to the table - WorkControllerTests's own pattern.</summary>
        public async Task<EfHatchProjectRepository> BindRepositoryAsync(string remote)
        {
            var (canonical, _) = RemoteIdentity.Canonical(remote);
            var repo = new EfHatchProjectRepository
            {
                ProjectId = ProjectId,
                Remote = remote,
                Canonical = canonical!,
                SortOrder = nextRepoOrder++,
                CreatedAt = Now,
            };

            Db.ProjectRepositories.Add(repo);
            await Db.SaveChangesAsync();
            return repo;
        }

        public async Task AddMemberAsync(Guid personId, string role)
        {
            Db.ProjectMembers.Add(new EfHatchProjectMember
            {
                ProjectId = ProjectId, PersonId = personId, Role = role, CreatedAt = Now,
            });
            await Db.SaveChangesAsync();
        }

        public async Task RemoveMemberAsync(Guid personId)
        {
            Db.ProjectMembers.RemoveRange(Db.ProjectMembers.Where(m => m.ProjectId == ProjectId && m.PersonId == personId));
            await Db.SaveChangesAsync();
        }

        /// <summary>A loop beat for the shared project's remote, as the key of <paramref name="who"/> - or of nobody, for null.</summary>
        public async Task<RunnerInstructionDto> LoopBeatAsync(string name, Actor? who)
        {
            Actors.Principal = who;
            return await BeatAsync(name, new RunnerHeartbeatRequest(Kind: "loop", Remotes: ["git@example.com:o/r.git"]));
        }

        public async Task<RunnerInstructionDto> BeatAsync(string name, RunnerHeartbeatRequest request) =>
            Value(await Runners.Heartbeat(name, request, default));

        /// <summary>What a claim's own heartbeat does to the runner holding it: its row reads live now, and no beat runs.</summary>
        public async Task TouchRunnerAsync(string name)
        {
            var row = await Db.LegacyRunners.SingleAsync(r => r.Name == name);
            row.LastSeenAt = Time.GetUtcNow();
            await Db.SaveChangesAsync();
        }

        public async Task<ActionResult<RunnerInstructionDto>> SessionBeatAsync(RunnerHeartbeatRequest request, string? ip = null)
        {
            if (ip is not null)
                Runners.ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(ip) } },
                };
            return await Runners.SessionHeartbeat(request, default);
        }

        public async Task<RunnerDto> PatchAsync(string name, RunnerPatchRequest request) =>
            Value(await Runners.PatchRunner(name, request, default));

        public async Task<ActionResult<RunnerDto>> PutRefusedAsync(string name, IReadOnlyList<string>? models) =>
            await Runners.PutRefusedModels(name, new RunnerRefusedModelsWriteRequest(models), default);

        public async Task<IActionResult> RevokeAsync(string name) => await Runners.RevokeRunner(name, default);

        /// <summary>Rotates a runner's secret, with the response the controller writes its headers to.</summary>
        public async Task<ActionResult<RunnerMintedDto>> RotateAsync(string name)
        {
            Runners.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            return await Runners.RotateRunner(name, default);
        }

        public async Task<IActionResult> SetOwnerAsync(string name, Guid? personId) =>
            await Runners.SetRunnerOwner(name, new RunnerOwnerRequest(personId), default);

        public async Task<RunnerDto> OrderAsync(string name, RunnerOrderRequest request) =>
            Value(await Runners.PostRunnerOrder(name, request, default));

        public async Task<ActionResult> WithdrawAsync(string name) => await Runners.DeleteRunnerOrder(name, default);

        public async Task<RunnerDto> PatchSessionAsync(string name, int id, RunnerSessionPatchRequest request) =>
            Value(await Runners.PatchRunnerSession(name, id, request, default));

        public async Task<RunnerDto> OrderSessionAsync(string name, int id, RunnerOrderRequest request) =>
            Value(await Runners.PostRunnerSessionOrder(name, id, request, default));

        public async Task<ActionResult> WithdrawSessionAsync(string name, int id) =>
            await Runners.DeleteRunnerSessionOrder(name, id, default);

        public async Task<ActionResult> LiftPauseAsync(string name, int id) =>
            await Runners.DeleteRunnerSessionPause(name, id, default);

        public async Task<ActionResult> PauseAllAsync(string name) => await Runners.PauseAll(name, default);

        public async Task<ActionResult> StopAllAsync(string name) => await Runners.StopAll(name, default);

        /// <summary>A session written straight to the table - no heartbeat, no Postgres - for the session control tests, which judge a row they placed themselves rather than one a beat produced.</summary>
        public async Task<EfHatchRunnerSession> SeedSessionAsync(
            Guid apiKeyId, string kind, string? where = null, DateTimeOffset? lastSeenAt = null, DateTimeOffset? endedAt = null,
            string? models = null, string? has = null)
        {
            var session = new EfHatchRunnerSession
            {
                ApiKeyId = apiKeyId,
                Kind = kind,
                Where = where,
                State = EfHatchRunner.Running,
                StartedAt = Now,
                LastSeenAt = lastSeenAt ?? Now,
                EndedAt = endedAt,
                Models = models,
                Has = has,
            };
            Db.RunnerSessions.Add(session);
            await Db.SaveChangesAsync();
            return session;
        }

        /// <summary>An issue's own events, oldest first.</summary>
        public async Task<IReadOnlyList<EfHatchIssueEvent>> EventsAsync(string key)
        {
            var issue = await Find(key);
            return await Db.IssueEvents.Where(e => e.IssueId == issue.Id).OrderBy(e => e.At).ToListAsync();
        }

        /// <summary>
        /// A merges-column row with a clean, trunk-holding branch and a passed
        /// build - the shared project's own train head, with nothing standing
        /// in front of it - copied from WorkControllerTests's own
        /// <c>VerdictAsync</c>/<c>BuildAsync</c> pattern, since this harness has
        /// no merges column or checks of its own.
        /// </summary>
        public async Task<EfHatchIssue> SeedMergingHeadAsync(string title = "a thing", string remote = "https://example.com/o/r")
        {
            var merges = new EfHatchStatus { Name = "merges", SortOrder = 40, IsProtected = true, MergesPullRequest = true };
            Db.Add(merges);
            await Db.SaveChangesAsync();

            var created = Created(await Issues.CreateIssue(new IssueCreateRequest(ProjectId, "story", title, null, null, null, null), default));
            var issue = await Find(created.Key);
            issue.StatusId = merges.Id;
            issue.PullRequestUrl = $"{remote}/pull/1";
            await Db.SaveChangesAsync();

            var (canonical, _) = RemoteIdentity.Canonical(remote);
            Db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Trunk = "main",
                TrunkSha = new string('a', 40),
                Verdict = MergeVerdicts.Clean,
                Branch = "aer-1-thing",
                BranchSha = new string('b', 40),
                HoldsTrunk = true,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });
            Db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id,
                Remote = remote,
                Canonical = canonical!,
                Branch = "aer-1-thing",
                Sha = new string('b', 40),
                ShaSince = Now,
                Verdict = BuildVerdicts.Passed,
                CheckedAt = Now,
                Runner = "host:/checkout",
                CheckedBy = "runner",
            });
            await Db.SaveChangesAsync();

            return issue;
        }

        public required IAuthService Keys { get; init; }

        public required AppDbContext CoreDb { get; init; }

        public async Task<IReadOnlyList<RunnerDto>> ListAsync() => Value(await Runners.GetRunners(default, live: true));

        public async Task<IReadOnlyList<RunnerDto>> ListAllAsync() => Value(await Runners.GetRunners(default, live: false));

        /// <summary>The list <c>hatch runners</c> reads: the live runners and the quiet loops whose key still calls.</summary>
        public async Task<IReadOnlyList<RunnerDto>> ListQuietAsync() => Value(await Runners.GetRunners(default, live: true, quiet: true));

        /// <summary>The board's poll: the live runners, each carrying only its live sessions.</summary>
        public async Task<IReadOnlyList<RunnerDto>> ListLiveOnlyAsync() => Value(await Runners.GetRunners(default, live: true, ended: false));

        public async Task<RunnerDto?> GetAsync(string name)
        {
            var result = await Runners.GetRunner(name, default);
            return result.Result is NotFoundResult or NotFoundObjectResult ? null : Value(result);
        }

        /// <summary>The stretches the states route answers; null for a 404, and the sentence for a 400.</summary>
        public async Task<(IReadOnlyList<RunnerStateStretchDto>? Stretches, string? Refusal)> StatesAsync(
            string name, string? from = null, string? to = null)
        {
            var result = await Runners.GetRunnerStates(name, default, from, to);
            return result.Result switch
            {
                NotFoundResult or NotFoundObjectResult => (null, null),
                BadRequestObjectResult bad => (null, bad.Value as string),
                _ => (Value(result), null),
            };
        }

        /// <summary>Mints a runner as the harness's caller, with the response the controller writes its headers to.</summary>
        public async Task<ActionResult<RunnerMintedDto>> CreateAsync(CreateRunnerRequest request)
        {
            Runners.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            return await Runners.CreateRunner(request, default);
        }

        public async Task<string> SuggestAsync() => Value(await Runners.SuggestRunnerName(default));

        public async Task<RunnerDto> OneAsync() => Assert.Single(await ListAsync());

        /// <summary>A key with no beat - a runner never heard from yet, revocable with <see cref="RevokeKeyAsync"/>.</summary>
        public async Task<EfApiKey> AddKeyAsync(string name, Guid? ownerPersonId = null)
        {
            var created = await Keys.CreateApiKeyAsync(name, ownerPersonId, default);
            return created!.Key;
        }

        public async Task RevokeKeyAsync(Guid id) => await Keys.RevokeApiKeyAsync(id, default);

        /// <summary>
        /// The stored row itself, for the fields no wire DTO carries -
        /// <see cref="EfHatchRunner.ForPersonId"/>, <see cref="EfHatchRunner.Usage"/>
        /// and <see cref="EfHatchRunner.UsageReadAt"/> - none of which
        /// <see cref="RunnerDto"/> answers; see HA-134's "out of scope".
        /// </summary>
        public async Task<EfHatchRunner> RowAsync() => await Db.LegacyRunners.AsNoTracking().SingleAsync();

        /// <summary>
        /// A lease, written straight onto the row. The endpoint that normally
        /// writes one is built out of conditional UPDATEs the in-memory
        /// provider refuses - see HatchDatabase - and nothing here is testing
        /// the claim.
        /// </summary>
        public async Task ClaimAsync(string key, string runner, string? chatter = null, string? where = null)
        {
            var issue = await Find(key);
            issue.ClaimToken = Guid.NewGuid();
            issue.ClaimedBy = runner;
            issue.ClaimRunner = where ?? runner;
            issue.ClaimedAt = Time.GetUtcNow();
            issue.ClaimHeartbeatAt = Time.GetUtcNow();
            issue.ClaimChatter = chatter;
            issue.ClaimChatterAt = chatter is null ? null : Time.GetUtcNow();
            await Db.SaveChangesAsync();
        }

        public async Task ReleaseAsync(string key)
        {
            var issue = await Find(key);
            issue.ClaimToken = null;
            issue.ClaimRunner = null;
            issue.ClaimHeartbeatAt = null;
            issue.ClaimChatter = null;
            await Db.SaveChangesAsync();
        }

        private async Task<EfHatchIssue> Find(string key)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            return await Db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstAsync();
        }
    }

    private static async Task<Harness> NewAsync(
        bool program = false, bool wall = false, PersonRole role = PersonRole.User, Guid? personId = null,
        PersonRole? keyOwner = null, bool nobody = false, IHatchRevision? revision = null,
        long? defaultMaxTokens = null, long? defaultMaxTokensPerHour = null, ISiteSettingsService? siteSettings = null,
        string? connectionString = null, int? trainStallMinutes = null, int? runnerGoneAfterSeconds = null,
        StubRunnerBuilds? builds = null)
    {
        var options = connectionString is null
            ? new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
            : new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        var db = new HatchContext(options);

        var hatch = new EfHatchProject { Key = "AER", Name = "Hatch", CreatedAt = Now };
        db.Add(hatch);
        db.Add(new EfHatchStatus { Name = "inbox", SortOrder = 10 });
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var coreDb = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var keys = new AuthService(coreDb, Options.Create(new AuthOptions { Enabled = wall }), time, NullLogger<AuthService>.Instance);
        var claims = TestClaims.With();
        var runners = new Runners(
            Options.Create(new HatchOptions
            {
                RunnerGoneAfterSeconds = runnerGoneAfterSeconds ?? Horizon,
                TrainStallMinutes = trainStallMinutes ?? new HatchOptions().TrainStallMinutes,
            }),
            Options.Create(new AuthOptions { Enabled = wall }),
            revision ?? new StubRevision("dev", 0));
        var actors = new StubActorDirectory();

        var id = personId ?? Guid.NewGuid();
        var caller = nobody
            ? new StubCaller()
            : program
            ? new StubCaller
            {
                Key = new EfApiKey
                {
                    Id = Guid.NewGuid(),
                    Name = "hatch",
                    Hash = [1],
                    Prefix = "hatch_ak_x",
                    CreatedAt = Now,
                    OwnerPersonId = keyOwner is null ? null : id,
                    Owner = keyOwner is null ? null : new EfPerson { Id = id, Name = "Owner", Role = keyOwner.Value, CreatedAt = Now, UpdatedAt = Now },
                },
            }
            : new StubCaller { Person = new EfPerson { Id = id, Name = "Nathan", Role = role, CreatedAt = Now, UpdatedAt = Now } };

        var sessions = new RunnerSessions(runners);

        RunnersController BuildRunners(HatchContext context) =>
            new(context, runners, claims, caller, actors, time, Options.Create(new AuthOptions { Enabled = wall }),
                siteSettings ?? new StubSiteSettings(runnerDefaultMaxTokens: defaultMaxTokens, runnerDefaultMaxTokensPerHour: defaultMaxTokensPerHour), keys,
                sessions, new Dispatch(context, actors, claims, time), revision ?? new StubRevision("dev", 0), builds ?? new StubRunnerBuilds(),
                new RunnerStateLog(runners), global::Hatch.Api.Tests.Chat.RunnerFailureMessagesTests.For(context, time), new RunnerTakeovers(context, sessions, time), NullLogger<RunnersController>.Instance);

        ProjectsController BuildProjects(HatchContext context) =>
            new(context, time, caller, actors, new ProjectAccess(context, actors), NullLogger<ProjectsController>.Instance, new RankService(context), claims)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

        return new Harness
        {
            Runners = BuildRunners(db),
            Options = options,
            BuildRunners = BuildRunners,
            BuildProjects = BuildProjects,
            BuildAttention = () => new AttentionController(
                db, actors, runners, time, new Dispatch(db, actors, claims, time, keys, sessions), NewBackup(time), keys, new GooseWatch(time), Options.Create(new HatchOptions()), caller, sessions, Options.Create(new AuthOptions { Enabled = wall })),
            BuildGooseCheck = () => new TrainReadyCheck(
                db, new Dispatch(db, actors, claims, time, keys, sessions), runners, keys, Options.Create(new HatchOptions()), time),
            Issues = new IssuesController(db, new RankService(db), new StubActorDirectory(), claims, caller, time, new ProjectAccess(db, new StubActorDirectory())),
            Db = db,
            Time = time,
            ProjectId = hatch.Id,
            Actors = actors,
            PersonId = id,
            Keys = keys,
            Caller = caller,
            CoreDb = coreDb,
        };
    }

    /// <summary>A <see cref="BackupService"/> over a fake process, there only because the attention page asks it for its row.</summary>
    private static BackupService NewBackup(FakeTimeProvider time) =>
        new(Options.Create(new HatchOptions { BackupPath = "" }),
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            new NoBackupProcess(), new BackupStatus(time), time, NullLogger<BackupService>.Instance);

    private sealed class NoBackupProcess : IBackupProcess
    {
        public Task<BackupProcessResult> RunAsync(BackupProcessStart start, Stream stdout, CancellationToken ct) =>
            Task.FromResult(new BackupProcessResult(0, ""));
    }

    /// <summary>Site defaults a test can take away between two answers - what the settings page does.</summary>
    private sealed class MutableSiteSettings : ISiteSettingsService
    {
        public long? MaxTokens { get; set; }

        public long? MaxTokensPerHour { get; set; }

        public Task<SiteSettingsSnapshot> GetAsync(CancellationToken ct) =>
            new StubSiteSettings(runnerDefaultMaxTokens: MaxTokens, runnerDefaultMaxTokensPerHour: MaxTokensPerHour).GetAsync(ct);

        public void Invalidate()
        {
        }
    }

    /// <summary>Whoever is holding the phone: a person, or the key an agent carries.</summary>
    private sealed class StubCaller : ICallerIdentity
    {
        public EfPerson? Person { get; init; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? CallerIdentity.Unattributed);
    }

    private sealed class StubRevision(string revision, int sequence) : IHatchRevision
    {
        public string Revision { get; } = revision;
        public int Sequence { get; } = sequence;
        public DateTimeOffset? BuiltAt => null;
        public bool IsDevelopment => Revision == global::Hatch.Api.Services.HatchRevision.Development;
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    /// <summary>The plain-text reason on a refusal - what the UI puts on screen.</summary>
    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
