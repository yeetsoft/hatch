using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="MergeWork.Judge"/> measured off hand-built rows - no
/// <see cref="HatchContext"/> needed, the way <see cref="ColumnsTests"/>
/// tests a static helper with no rows of its own. There is no dedicated test
/// file for <see cref="ReviewWork.Judge"/> either; this one exists because
/// <see cref="MergeWork"/> is not yet wired into <c>WorkController</c>, which
/// is where <c>ReviewWork</c>'s own coverage lives.
/// </summary>
public class MergeWorkTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    static EfHatchProjectRepository Repo(string remote = "https://example.com/o/r", int sortOrder = 0) =>
        new() { Remote = remote, Canonical = RemoteIdentity.Canonical(remote).Item1!, SortOrder = sortOrder, CreatedAt = Now };

    static EfHatchMergeCheck Merge(
        string remote, string verdict, bool? holdsTrunk = null, string trunk = "main", string? playbookFilePath = null,
        string? dependencyFilePath = null) => new()
    {
        Remote = remote, Canonical = RemoteIdentity.Canonical(remote).Item1!, Trunk = trunk, TrunkSha = new string('a', 40),
        Verdict = verdict,
        Branch = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? "aer-1-thing" : null,
        BranchSha = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? new string('b', 40) : null,
        HoldsTrunk = holdsTrunk, PlaybookFilePath = playbookFilePath, DependencyFilePath = dependencyFilePath,
        CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
    };

    static EfHatchBuildCheck Build(string remote, string verdict, string? sha = null) => new()
    {
        Remote = remote, Canonical = RemoteIdentity.Canonical(remote).Item1!, Branch = "aer-1-thing",
        Sha = sha ?? new string('b', 40), ShaSince = Now, Verdict = verdict,
        Failing = EfHatchBuildCheck.WriteFailing([]), CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
    };

    const string Remote = "https://example.com/o/r";
    static readonly string OtherHead = new('c', 40);

    [Fact]
    public void ClosedPullRequest_HoldsAheadOfAConflict()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Conflicted) };

        var judgement = MergeWork.Judge(bound, merges, [], Now, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("closed without merging", judgement.Sentence);
    }

    [Fact]
    public void NoMergeCheck_PendingOnTheTrunkName()
    {
        var bound = new[] { Repo(Remote) };

        var judgement = MergeWork.Judge(bound, [], [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("the trunk", judgement.Sentence);
    }

    [Fact]
    public void AnyConflicted_Pushback()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Conflicted) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("conflicts", judgement.Sentence);
        Assert.Contains("review", judgement.Sentence);
    }

    [Fact]
    public void AnyConflicted_PushbackNamesTheGivenReviewColumn()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Conflicted) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now, reviewColumn: "code review");

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("code review", judgement.Sentence);
    }

    [Fact]
    public void AnyAmbiguous_Holds()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Ambiguous) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("more than one branch", judgement.Sentence);
    }

    [Fact]
    public void AllNone_Holds()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("no branch", judgement.Sentence);
    }

    [Fact]
    public void AllNone_WithARecordedBranch_NamesItAndChangesNothingElse()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.None) };

        var recorded = MergeWork.Judge(bound, merges, [], null, true, null, null, Now, recordedBranch: "ar-77-something");
        var plain = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, recorded.Kind);
        Assert.Equal("its recorded branch `ar-77-something` is not on origin", recorded.Sentence);
        Assert.Equal(WorkKinds.Hold, plain.Kind);
        Assert.Equal("no branch on origin is named for it", plain.Sentence);
    }

    [Fact]
    public void AllNone_WithABranchAlreadyInTheTrunk_SaysSoAndHowToFinishIt()
    {
        var bound = new[] { Repo(Remote) };
        var inTrunk = Merge(Remote, MergeVerdicts.None);
        inTrunk.Branch = "ar-77-something";
        inTrunk.BranchSha = new string('b', 40);

        var judgement = MergeWork.Judge(bound, [inTrunk], [], null, true, null, null, Now, recordedBranch: "ar-77-something", issueKey: "AER-9");

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Equal(
            "everything on its branch `ar-77-something` is already in main - declare it finished with no code " +
            "(`hatch pr AER-9 --clear`, then `hatch pr AER-9 --none \"why\"`)",
            judgement.Sentence);
    }

    [Fact]
    public void ACleanVerdictOnTheRecordedBranch_Merges_WhateverElseIsNamedForTheKey()
    {
        // The runner checked the pull request's own branch and found it clean; the board
        // never learns what else is on origin named for the key, so nothing can hold it.
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(
            bound, merges, builds, null, true, null, null, Now, recordedBranch: "feature/not-named-for-the-key");

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
    }

    [Fact]
    public void ARecordedBranchNotOnOrigin_IsHeldOnItsOwnName_NeverOnTheKeyNamingSentences()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now, recordedBranch: "feature/x");

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Equal("its recorded branch `feature/x` is not on origin", judgement.Sentence);
        Assert.DoesNotContain("is named for it", judgement.Sentence);
    }

    [Fact]
    public void ARecordedBranch_ChangesNoOtherSentence()
    {
        var bound = new[] { Repo(Remote) };

        foreach (var verdict in new[] { MergeVerdicts.Conflicted, MergeVerdicts.Ambiguous })
        {
            var merges = new[] { Merge(Remote, verdict) };
            Assert.Equal(
                MergeWork.Judge(bound, merges, [], null, true, null, null, Now).Sentence,
                MergeWork.Judge(bound, merges, [], null, true, null, null, Now, recordedBranch: "ar-77-something").Sentence);
        }
    }

    [Fact]
    public void CleanBuildFailed_PushbackRegardlessOfHoldsTrunk()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Failed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("failed", judgement.Sentence);
        Assert.Contains("review", judgement.Sentence);
    }

    [Fact]
    public void CleanNotHoldingTrunk_Updates()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Update, judgement.Kind);
        Assert.Contains("bringing its branch current from", judgement.Sentence);
    }

    [Fact]
    public void TwoRepositories_OneNotHoldingTrunk_Updates()
    {
        const string remoteB = "https://example.com/o/s";
        var bound = new[] { Repo(Remote, 0), Repo(remoteB, 1) };
        var merges = new[]
        {
            Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true),
            Merge(remoteB, MergeVerdicts.Clean, holdsTrunk: false),
        };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void UpdateBeforeMergeOff_CleanBehindTheTrunkBuildPassed_MergesAsItStands()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Equal("its branch merges cleanly with main and its build passes", judgement.Sentence);
    }

    // The three answers around a reported merge (HA-3413): the check a runner wrote
    // before the trunk moved reads Ready, the same row once the merge has marked it
    // reads as behind the trunk, and a project that does not bring branches current
    // reads Ready either way.
    [Fact]
    public void ACheckBeforeAMergeWasReported_StillHoldingTheTrunk_ReadsReady()
    {
        var judgement = MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true)], [Build(Remote, BuildVerdicts.Passed)],
            null, true, null, null, Now, updateBeforeMerge: true);

        Assert.Equal(MergeReasons.Ready, judgement.Reason);
    }

    [Fact]
    public void ACheckAfterAMergeWasReported_NoLongerHoldingTheTrunk_BringsItsBranchCurrent()
    {
        var judgement = MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false)], [Build(Remote, BuildVerdicts.Passed)],
            null, true, null, null, Now, updateBeforeMerge: true);

        Assert.Equal(WorkKinds.Update, judgement.Kind);
        Assert.Equal(MergeReasons.BehindTrunk, judgement.Reason);
        Assert.Contains("bringing its branch current from", judgement.Sentence);
    }

    [Fact]
    public void ACheckAfterAMergeWasReported_WithUpdateBeforeMergeOff_ReadsReady()
    {
        var judgement = MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false)], [Build(Remote, BuildVerdicts.Passed)],
            null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(MergeReasons.Ready, judgement.Reason);
    }

    [Fact]
    public void UpdateBeforeMergeOff_TwoRepositoriesOneBehind_MergesAsItStands()
    {
        const string remoteB = "https://example.com/o/s";
        var bound = new[] { Repo(Remote, 0), Repo(remoteB, 1) };
        var merges = new[]
        {
            Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true),
            Merge(remoteB, MergeVerdicts.Clean, holdsTrunk: false),
        };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed), Build(remoteB, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.StartsWith("its branch merges cleanly with main", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_HoldingTheTrunk_SaysItHoldsIt()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Equal("its branch holds main and its build passes", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_CleanBehindBuildRunning_WaitsForItsOwnBuild()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };
        var builds = new[] { Build(Remote, BuildVerdicts.Pending) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("still running", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_CleanBehindBuildFailed_StillPushesBack()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };
        var builds = new[] { Build(Remote, BuildVerdicts.Failed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("failed", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_Conflicted_StillPushesBack()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Conflicted) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("conflicts", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_CleanBehindPlaybookFlagged_StillHoldsForAPerson()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false, playbookFilePath: ".hatch/playbooks.yaml") };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains(".hatch/playbooks.yaml", judgement.Sentence);
    }

    [Fact]
    public void UpdateBeforeMergeOff_CleanBehindNoChecksAndNoneRequired_Merges()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };
        var none = Build(Remote, BuildVerdicts.None);
        none.ShaSince = Now - MergeWork.SettleWindow;
        var builds = new[] { none };

        var judgement = MergeWork.Judge(bound, merges, builds, null, false, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Equal("its branch merges cleanly with main; this project requires no checks", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPending_Pending()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Pending) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("still running", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkStaleBuild_Pending()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed, sha: new string('c', 40)) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("no runner has read its build on", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkNoBuildAtAll_Pending()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, null, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("no checks have run on it yet", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPassed_Merges()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Contains("its build passes", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPassedPlaybookFlagged_Holds()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true, playbookFilePath: ".hatch/playbooks.yaml") };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains(".hatch/playbooks.yaml", judgement.Sentence);
        Assert.Contains("a person merges it on the forge after reading it", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPassedDependencyFlagged_Holds()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true, dependencyFilePath: ".hatch/dependencies.json") };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains(".hatch/dependencies.json", judgement.Sentence);
        Assert.Contains("a person merges it on the forge after reading it", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPassedNoDependencyFlag_Merges()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
    }

    [Fact]
    public void CleanHoldsTrunkBuildPassedDependencyFlaggedFleetLacks_SentenceNamesIt()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true, dependencyFilePath: ".hatch/dependencies.json") };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(
            bound, merges, builds, null, true, null, null, Now, fleetLacks: "no live runner has postgres 18 or newer");

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.EndsWith(
            "a person merges it on the forge after reading it - no live runner has postgres 18 or newer",
            judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildNone_PendingUnderTheSettleWindow()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now.AddMinutes(10).AddSeconds(-1));

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("no checks ran on it", judgement.Sentence);
    }

    [Fact]
    public void CleanHoldsTrunkBuildNone_HoldsAtTheSettleWindow()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now.AddMinutes(10));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("no checks ran on it", judgement.Sentence);
    }

    static MergeWork.Judgement CleanNoChecksAt(
        TimeSpan after, bool checksRequired, string? mergeState, string? mergeStateSha, DateTimeOffset? pullRequestHeadSince = null)
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        return MergeWork.Judge(
            bound, merges, builds, null, checksRequired, mergeState, mergeStateSha, Now + after,
            pullRequestHeadSince: pullRequestHeadSince);
    }

    [Fact]
    public void DraftPullRequest_HoldsAheadOfAConflict()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Conflicted) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, MergeStates.Draft, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Equal("its pull request is a draft", judgement.Sentence);
    }

    [Fact]
    public void ClosedPullRequest_HoldsAheadOfADraft()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };

        var judgement = MergeWork.Judge(bound, merges, [], Now, true, MergeStates.Draft, null, Now);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("closed without merging", judgement.Sentence);
    }

    [Fact]
    public void NoChecksRequired_MergesAtTheSettleWindow()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), checksRequired: false, null, null);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Contains("requires no checks", judgement.Sentence);
    }

    [Fact]
    public void NoChecksRequired_PendingUnderTheSettleWindow()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(9), checksRequired: false, null, null);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
    }

    [Fact]
    public void ForgeCleanAtTheJudgedSha_Merges()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), true, MergeStates.Clean, new string('b', 40));

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Contains("nothing is required of it", judgement.Sentence);
    }

    [Fact]
    public void ForgeCleanAtAnotherSha_WaitsForTheForgeToCatchUp()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), true, MergeStates.Clean, OtherHead);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("waiting for the forge to catch up with its branch", judgement.Sentence);
    }

    [Fact]
    public void ForgeCleanAtAnotherSha_HoldsPastTheForgeCatchUpWindow()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(15), true, MergeStates.Clean, OtherHead);

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("has not caught up with its branch in 15 minutes", judgement.Sentence);
    }

    [Fact]
    public void ForgeBlockedAtTheJudgedSha_HoldsWithTheBlockedSentence()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), true, MergeStates.Blocked, new string('b', 40));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("blocked by the repository's rules", judgement.Sentence);
    }

    [Theory]
    [InlineData(MergeStates.Unstable)]
    [InlineData(null)]
    public void ForgeStateThatSaysNothingUseful_HoldsAsItAlwaysHas(string? state)
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), true, state, new string('b', 40));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.EndsWith("no checks ran on it", judgement.Sentence);
    }

    [Fact]
    public void FailedBuild_StaysPushbackWhateverTheForgeAndTheProjectSay()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Failed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, false, MergeStates.Clean, new string('b', 40), Now);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void PassedBuild_MergesWithNoForgeState()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, null, Now);

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
        Assert.Contains("its build passes", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_TipBuildNone_PendingNamesBothShas()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, OtherHead, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("ccccccc", judgement.Sentence);
        Assert.Contains("bbbbbbb", judgement.Sentence);
        Assert.DoesNotContain("no checks ran", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_TipBuildPassed_PendingNotMerge()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Passed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, OtherHead, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("waiting for the forge to catch up with its branch", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_TipBuildNoneAt16Minutes_Holds()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, OtherHead, Now.AddMinutes(16));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Contains("has not caught up with its branch in 15 minutes", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_TipBuildNoneAt14Minutes_StillPending()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.None) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, OtherHead, Now.AddMinutes(14));

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("waiting for the forge to catch up with its branch", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_NotHoldingTrunk_PendingNotUpdate()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, OtherHead, Now);

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("waiting for the forge to catch up with its branch", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_NoBuildChecksAtAllAt20Minutes_PendingWithNoClock()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };

        var judgement = MergeWork.Judge(bound, merges, [], null, true, null, OtherHead, Now.AddMinutes(20));

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("waiting for the forge to catch up with its branch", judgement.Sentence);
    }

    [Fact]
    public void OtherHead_TipBuildFailed_StillPushback()
    {
        var bound = new[] { Repo(Remote) };
        var merges = new[] { Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true) };
        var builds = new[] { Build(Remote, BuildVerdicts.Failed) };

        var judgement = MergeWork.Judge(bound, merges, builds, null, true, null, OtherHead, Now);

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    // The #983 timeline: the forge catches up with the tip 11 minutes after the
    // build was first heard of, so the settle window counts from there, not
    // from the build's own ShaSince.
    [Fact]
    public void SettleWindow_CountsFromTheForgeCatchingUp_PendingAt12Minutes()
    {
        var judgement = CleanNoChecksAt(
            TimeSpan.FromMinutes(12), true, null, new string('b', 40), pullRequestHeadSince: Now.AddMinutes(11));

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
        Assert.Contains("no checks ran on it", judgement.Sentence);
    }

    [Fact]
    public void SettleWindow_CountsFromTheForgeCatchingUp_PendingAt20Minutes()
    {
        var judgement = CleanNoChecksAt(
            TimeSpan.FromMinutes(20), true, null, new string('b', 40), pullRequestHeadSince: Now.AddMinutes(11));

        Assert.Equal(WorkKinds.Pending, judgement.Kind);
    }

    [Fact]
    public void SettleWindow_CountsFromTheForgeCatchingUp_HoldsAt22Minutes()
    {
        var judgement = CleanNoChecksAt(
            TimeSpan.FromMinutes(22), true, null, new string('b', 40), pullRequestHeadSince: Now.AddMinutes(11));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
    }

    [Fact]
    public void MatchingShaWithNoPullRequestHeadSince_HoldsAtTheSettleWindow()
    {
        var judgement = CleanNoChecksAt(TimeSpan.FromMinutes(10), true, null, new string('b', 40));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.EndsWith("no checks ran on it", judgement.Sentence);
    }

    [Fact]
    public void NullMergeStateShaWithPullRequestHeadSince_IsIgnored_HoldsAtTheSettleWindow()
    {
        var judgement = CleanNoChecksAt(
            TimeSpan.FromMinutes(10), true, null, null, pullRequestHeadSince: Now.AddMinutes(11));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.EndsWith("no checks ran on it", judgement.Sentence);
    }

    [Fact]
    public void PullRequestHeadSinceEarlierThanShaSince_CountsFromShaSince()
    {
        var judgement = CleanNoChecksAt(
            TimeSpan.FromMinutes(10), true, null, new string('b', 40), pullRequestHeadSince: Now.AddMinutes(-5));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.EndsWith("no checks ran on it", judgement.Sentence);
    }

    // ---- A failing trunk with an issue fixing it (HA-3327) ----

    static EfHatchBuildCheck FailedBuild(params string[] failing) =>
        new()
        {
            Remote = Remote, Canonical = RemoteIdentity.Canonical(Remote).Item1!, Branch = "aer-1-thing",
            Sha = new string('b', 40), ShaSince = Now, Verdict = BuildVerdicts.Failed,
            Failing = EfHatchBuildCheck.WriteFailing(failing.Select(n => new FailingCheckDto(n, null)).ToList()),
            CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
        };

    static TrunkOutageMap Outage(string? fix = "AER-12", bool open = true, string trunk = "main", params string[] checks) =>
        new(new Dictionary<(string Canonical, string Trunk), TrunkOutage>
        {
            [(RemoteIdentity.Canonical(Remote).Item1!, trunk)] =
                new(open, checks, new string('1', 40), Now, fix),
        });

    static MergeWork.Judgement Judged(
        EfHatchMergeCheck merge, EfHatchBuildCheck[] builds, TrunkOutageMap? outages, string? issueKey = "AER-21") =>
        MergeWork.Judge([Repo(Remote)], [merge], builds, null, true, null, null, Now, outages: outages, issueKey: issueKey);

    [Fact]
    public void FailingTrunkWithAFix_HoldsABranchBehindIt()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Equal("main is failing and AER-12 is fixing it - its branch is brought current once main passes", judgement.Sentence);
    }

    [Fact]
    public void TrunkPasses_ABranchBehindItIsUpdatedAgain()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(open: false, checks: ["api"]));

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void FailingTrunkNamingNoFix_ChangesNothing()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(fix: null, checks: ["api"]));

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void NoOutageMapAtAll_ChangesNothing()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], null);

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void FailingTrunkOnAnotherBranch_ChangesNothing()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(trunk: "release", checks: ["api"]));

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void FailingTrunk_AFixIssueIsJudgedAsToday_BehindTheTrunk()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(checks: ["api"]), issueKey: "AER-12");

        Assert.Equal(WorkKinds.Update, judgement.Kind);
        Assert.Equal("bringing its branch current from main", judgement.Sentence);
    }

    [Fact]
    public void FailingTrunk_AFixIssueWithAFailedBuild_IsPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api")], Outage(checks: ["api"]), issueKey: "AER-12");

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void FailingTrunk_ABuildFailingOnlyTheTrunksChecks_Holds()
    {
        var judgement = Judged(
            Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("web", "api")], Outage(checks: ["api", "web", "lint"]));

        Assert.Equal(WorkKinds.Hold, judgement.Kind);
        Assert.Equal(
            "its build on bbbbbbb fails as main does (api, web) - waiting for AER-12 to fix the trunk", judgement.Sentence);
    }

    [Fact]
    public void FailingTrunk_ABuildFailingACheckTheTrunkHasNot_IsPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("lint")], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Equal("its build on bbbbbbb failed - back to review to fix it", judgement.Sentence);
    }

    [Fact]
    public void FailingTrunk_ABuildFailingTwoChecksOfWhichOneIsTheTrunks_IsPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api", "lint")], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void FailingTrunk_ABuildNamingNoFailingCheck_IsPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild()], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void FailingTrunk_AConflictedBranchIsStillPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Conflicted), [], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
        Assert.Contains("conflicts", judgement.Sentence);
    }

    [Fact]
    public void FailingTrunk_ABranchHoldingTheTrunkWhoseBuildPassesStillMerges()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [Build(Remote, BuildVerdicts.Passed)], Outage(checks: ["api"]));

        Assert.Equal(WorkKinds.Merge, judgement.Kind);
    }

    [Fact]
    public void FailingTrunk_ABuildFailingTheTrunksChecksIsPushedBackWhenTheTrunkPasses()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api")], Outage(open: false, checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void NoIssueNamed_PushbackIsAsToday()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api")], Outage(fix: null, checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    // ---- An ended outage keeps what it failed (HA-3362) ----

    /// <summary>A trunk that passes again, having failed <paramref name="checks"/> until <paramref name="endedAt"/> (a minute past the builds' first sight by default).</summary>
    static TrunkOutageMap Ended(DateTimeOffset? endedAt = null, bool open = false, params string[] checks) =>
        new(new Dictionary<(string Canonical, string Trunk), TrunkOutage>
        {
            [(RemoteIdentity.Canonical(Remote).Item1!, "main")] =
                new(open, open ? checks : [], new string('1', 40), null, null, null,
                    new EndedOutage(checks, new string('2', 40), endedAt ?? Now.AddMinutes(1))),
        });

    [Fact]
    public void EndedOutage_FailedAsTheTrunkDid_IsUpdatedNotPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild("api")], Ended(checks: ["api", "web"]));

        Assert.Equal(WorkKinds.Update, judgement.Kind);
        Assert.Equal("bringing its branch current from main - its build on bbbbbbb failed as main did", judgement.Sentence);
    }

    [Fact]
    public void EndedOutage_UpdateBeforeMergeOff_IsStillUpdated()
    {
        var judgement = MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false)], [FailedBuild("api")], null, true, null, null, Now,
            updateBeforeMerge: false, outages: Ended(checks: ["api"]), issueKey: "AER-21");

        Assert.Equal(WorkKinds.Update, judgement.Kind);
    }

    [Fact]
    public void EndedOutage_ACheckOutsideIt_StaysPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild("api", "lint")], Ended(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void EndedOutage_AShaFirstHeardAfterThePass_StaysPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild("api")], Ended(Now.AddMinutes(-1), checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void EndedOutage_ABranchThatHoldsTheTrunk_StaysPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api")], Ended(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void EndedOutage_ATrunkFailingAgain_IsNotEnded()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild("api")], Ended(open: true, checks: ["api"]));

        // Failing again with no fix named: the open outage is not covered either.
        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    [Fact]
    public void EndedOutage_AFailedBuildWithNoCheckNamed_StaysPushedBack()
    {
        var judgement = Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild()], Ended(checks: ["api"]));

        Assert.Equal(WorkKinds.Pushback, judgement.Kind);
    }

    // ---- Every return carries a reason (HA-3416) ----

    static readonly string Tip = new('b', 40);

    static MergeWork.Judgement Clean(
        EfHatchBuildCheck[] builds, bool holdsTrunk = true, TimeSpan? after = null, bool checksRequired = true, string? mergeState = null,
        string? mergeStateSha = null, string? playbook = null, string? dependency = null, TrunkOutageMap? outages = null) =>
        MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk, playbookFilePath: playbook, dependencyFilePath: dependency)],
            builds, null, checksRequired, mergeState, mergeStateSha, Now + (after ?? TimeSpan.Zero), outages: outages, issueKey: "AER-21");

    /// <summary>One way to reach each reason, the kind it answers with and words its sentence has always had.</summary>
    internal static readonly Dictionary<string, (Func<MergeWork.Judgement> Judge, string Kind, string Words, string Question)> ReasonCases = new()
    {
        [MergeReasons.Ready] = (() => Clean([Build(Remote, BuildVerdicts.Passed)]), WorkKinds.Merge, "its build passes", ""),
        [MergeReasons.TrunkPassed] = (
            () => Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [FailedBuild("api")], Ended(checks: ["api"])),
            WorkKinds.Update, "failed as main did", MergeQuestions.BuildFailed),
        [MergeReasons.BehindTrunk] = (() => Clean([], holdsTrunk: false), WorkKinds.Update, "bringing its branch current from", MergeQuestions.HoldsTrunk),
        [MergeReasons.Conflict] = (
            () => MergeWork.Judge([Repo(Remote)], [Merge(Remote, MergeVerdicts.Conflicted)], [], null, true, null, null, Now),
            WorkKinds.Pushback, "conflicts", MergeQuestions.Conflict),
        [MergeReasons.BuildFailed] = (() => Clean([Build(Remote, BuildVerdicts.Failed)]), WorkKinds.Pushback, "failed", MergeQuestions.BuildFailed),
        [MergeReasons.Closed] = (
            () => MergeWork.Judge([Repo(Remote)], [], [], Now, true, null, null, Now), WorkKinds.Hold, "closed without merging", MergeQuestions.PrOpen),
        [MergeReasons.Draft] = (
            () => MergeWork.Judge([Repo(Remote)], [], [], null, true, MergeStates.Draft, null, Now), WorkKinds.Hold, "a draft", MergeQuestions.PrOpen),
        [MergeReasons.Ambiguous] = (
            () => MergeWork.Judge([Repo(Remote)], [Merge(Remote, MergeVerdicts.Ambiguous)], [], null, true, null, null, Now),
            WorkKinds.Hold, "more than one branch", MergeQuestions.OneBranch),
        [MergeReasons.NoBranch] = (
            () => MergeWork.Judge([Repo(Remote)], [Merge(Remote, MergeVerdicts.None)], [], null, true, null, null, Now),
            WorkKinds.Hold, "no branch", MergeQuestions.OneBranch),
        [MergeReasons.PlaybookFile] = (
            () => Clean([Build(Remote, BuildVerdicts.Passed)], playbook: ".hatch/playbooks.yaml"), WorkKinds.Hold, ".hatch/playbooks.yaml", MergeQuestions.ProtectedFile),
        [MergeReasons.DependencyFile] = (
            () => Clean([Build(Remote, BuildVerdicts.Passed)], dependency: ".hatch/dependencies.json"), WorkKinds.Hold,
            ".hatch/dependencies.json", MergeQuestions.ProtectedFile),
        [MergeReasons.ForgeStalled] = (
            () => Clean([Build(Remote, BuildVerdicts.None)], after: MergeWork.ForgeCatchUpWindow, mergeState: MergeStates.Clean, mergeStateSha: OtherHead),
            WorkKinds.Hold, "has not caught up with its branch", MergeQuestions.ForgeCaughtUp),
        [MergeReasons.ChecksMissing] = (
            () => Clean([Build(Remote, BuildVerdicts.None)], after: MergeWork.SettleWindow), WorkKinds.Hold, "no checks ran on it", MergeQuestions.BuildFinished),
        [MergeReasons.TrunkBuild] = (
            () => Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: true), [FailedBuild("api")], Outage(checks: ["api"])),
            WorkKinds.Hold, "fails as main does", MergeQuestions.BuildFailed),
        [MergeReasons.TrunkFailing] = (
            () => Judged(Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false), [], Outage(checks: ["api"])),
            WorkKinds.Hold, "main is failing", MergeQuestions.HoldsTrunk),
        [MergeReasons.Unchecked] = (
            () => MergeWork.Judge([Repo(Remote)], [], [], null, true, null, null, Now), WorkKinds.Pending, "no runner has checked its branch", MergeQuestions.Checked),
        [MergeReasons.BuildUnread] = (
            () => Clean([Build(Remote, BuildVerdicts.Passed, sha: OtherHead)]), WorkKinds.Pending, "no runner has read its build on", MergeQuestions.BuildFinished),
        [MergeReasons.ForgeCatchingUp] = (
            () => Clean([Build(Remote, BuildVerdicts.None)], mergeState: MergeStates.Clean, mergeStateSha: OtherHead),
            WorkKinds.Pending, "waiting for the forge to catch up", MergeQuestions.ForgeCaughtUp),
        [MergeReasons.BuildRunning] = (() => Clean([Build(Remote, BuildVerdicts.Pending)]), WorkKinds.Pending, "still running", MergeQuestions.BuildFinished),
        [MergeReasons.NoChecksYet] = (() => Clean([]), WorkKinds.Pending, "no checks have run on it yet", MergeQuestions.BuildFinished),
        [MergeReasons.NoChecksRan] = (() => Clean([Build(Remote, BuildVerdicts.None)]), WorkKinds.Pending, "no checks ran on it", MergeQuestions.BuildFinished),
    };

    public static TheoryData<string> EveryReason() => new(ReasonCases.Keys);

    [Theory]
    [MemberData(nameof(EveryReason))]
    public void EveryReturn_CarriesItsReason_WithItsKindAndItsSentence(string reason)
    {
        var (judge, kind, words, question) = ReasonCases[reason];

        var judgement = judge();

        Assert.Equal(reason, judgement.Reason);
        Assert.Equal(question, judgement.Question);
        Assert.DoesNotContain(judgement.Question, judgement.Asked!);
        Assert.Empty(judgement.Asked!.Except(MergeQuestions.Order));
        Assert.Equal(judgement.Asked.Count, judgement.Asked.Distinct().Count());
        Assert.Equal(kind, judgement.Kind);
        Assert.Contains(words, judgement.Sentence);
    }

    [Fact]
    public void EveryReason_IsReturnedByACase()
    {
        var all = typeof(MergeReasons)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.Equal(21, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Empty(all.Except(ReasonCases.Keys));
        Assert.Empty(ReasonCases.Keys.Except(all));
    }

    [Fact]
    public void Ready_HasNoQuestion_AndHasAskedAllTen()
    {
        var ready = Clean([Build(Remote, BuildVerdicts.Passed)]);

        Assert.Equal("", ready.Question);
        Assert.Equal(MergeQuestions.Order, ready.Asked);
        Assert.Equal(10, ready.Asked!.Count);
    }

    [Fact]
    public void Ready_WithTheUpdateOff_HasNotAskedWhetherTheBranchHoldsTheTrunk()
    {
        var ready = MergeWork.Judge(
            [Repo(Remote)], [Merge(Remote, MergeVerdicts.Clean, holdsTrunk: false)], [Build(Remote, BuildVerdicts.Passed)],
            null, true, null, null, Now, updateBeforeMerge: false);

        Assert.Equal(MergeReasons.Ready, ready.Reason);
        Assert.Equal("", ready.Question);
        Assert.Equal(9, ready.Asked!.Count);
        Assert.DoesNotContain(MergeQuestions.HoldsTrunk, ready.Asked);
        Assert.Empty(ready.Asked.Except(MergeQuestions.Order));
    }

    [Fact]
    public void ABuildStillRunning_IsDecidedByBuildFinished_AndHasNotAskedItYet()
    {
        var running = Clean([Build(Remote, BuildVerdicts.Pending)]);

        Assert.Equal(MergeQuestions.BuildFinished, running.Question);
        Assert.Equal(
            [MergeQuestions.PrOpen, MergeQuestions.Checked, MergeQuestions.Conflict, MergeQuestions.OneBranch,
             MergeQuestions.BuildFailed, MergeQuestions.ForgeCaughtUp, MergeQuestions.HoldsTrunk],
            running.Asked);
    }

    [Fact]
    public void ChecksMissing_IsTheReasonForBothHolds()
    {
        var blocked = Clean([Build(Remote, BuildVerdicts.None)], after: MergeWork.SettleWindow, mergeState: MergeStates.Blocked, mergeStateSha: Tip);

        Assert.Equal(MergeReasons.ChecksMissing, blocked.Reason);
        Assert.Contains("blocked by the repository's rules", blocked.Sentence);
    }

    [Fact]
    public void Ready_IsTheReasonForAllThreeMerges()
    {
        var none = Build(Remote, BuildVerdicts.None);
        var forgeClean = Clean([none], after: MergeWork.SettleWindow, mergeState: MergeStates.Clean, mergeStateSha: Tip);
        var noneRequired = Clean([none], after: MergeWork.SettleWindow, checksRequired: false);

        Assert.Equal(MergeReasons.Ready, forgeClean.Reason);
        Assert.Equal(MergeReasons.Ready, noneRequired.Reason);
    }
}
