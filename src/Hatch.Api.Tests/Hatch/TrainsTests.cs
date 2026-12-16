using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/trains</c>: every project's merge train in one read. The first group is the pure part - a state, a
/// mover, a lamp and a sentence from what the judge said - and needs nothing. The second reads the route through the
/// real controller on the in-memory provider, with the board version's own interceptors, so the sharing is shown too.
/// </summary>
public class TrainsTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly Dispatch.TrainSlot Head = new(1, true, null);
    private static Dispatch.TrainSlot Behind(int place = 2) => new(place, false, "AAA-1");

    // ---- A state, and who moves it next ----

    [Theory]
    [InlineData(WorkKinds.Merge, MergeReasons.Ready, true, TrainStates.Ready)]
    [InlineData(WorkKinds.Update, MergeReasons.BehindTrunk, true, TrainStates.BringingCurrent)]
    [InlineData(WorkKinds.Update, MergeReasons.TrunkPassed, true, TrainStates.BringingCurrent)]
    [InlineData(WorkKinds.Pending, MergeReasons.BuildRunning, true, TrainStates.WaitingOnChecks)]
    [InlineData(WorkKinds.Merge, MergeReasons.Ready, false, TrainStates.InLine)]
    [InlineData(WorkKinds.Update, MergeReasons.BehindTrunk, false, TrainStates.InLine)]
    [InlineData(WorkKinds.Pending, MergeReasons.Unchecked, false, TrainStates.InLine)]
    [InlineData(WorkKinds.Pushback, MergeReasons.Conflict, true, TrainStates.GoingBack)]
    [InlineData(WorkKinds.Pushback, MergeReasons.BuildFailed, false, TrainStates.GoingBack)]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkBuild, false, TrainStates.HeldTrunk)]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkFailing, false, TrainStates.HeldTrunk)]
    [InlineData(WorkKinds.Hold, MergeReasons.Draft, false, TrainStates.HeldPerson)]
    [InlineData(WorkKinds.Hold, MergeReasons.Closed, false, TrainStates.HeldPerson)]
    [InlineData(WorkKinds.Hold, MergeReasons.ChecksMissing, false, TrainStates.HeldPerson)]
    [InlineData(WorkKinds.Hold, MergeReasons.ForgeStalled, false, TrainStates.HeldPerson)]
    public void StateOf_IsDecidedFromTheKindAndTheReason(string kind, string reason, bool head, string expected)
    {
        Assert.Equal(expected, TrainsRead.StateOf(kind, reason, head ? Head : Behind()));
    }

    [Fact]
    public void EveryReasonTheJudgeHas_IsAStateOrAMover()
    {
        // A reason added to MergeReasons without a thought here would read as "held for a person". Each one is named below.
        var reasons = typeof(MergeReasons).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        var named = new[]
        {
            MergeReasons.Ready, MergeReasons.TrunkPassed, MergeReasons.BehindTrunk, MergeReasons.Conflict, MergeReasons.BuildFailed,
            MergeReasons.Closed, MergeReasons.Draft, MergeReasons.Ambiguous, MergeReasons.NoBranch, MergeReasons.PlaybookFile,
            MergeReasons.DependencyFile, MergeReasons.ForgeStalled, MergeReasons.ChecksMissing, MergeReasons.TrunkBuild,
            MergeReasons.TrunkFailing, MergeReasons.Unchecked, MergeReasons.BuildUnread, MergeReasons.ForgeCatchingUp,
            MergeReasons.BuildRunning, MergeReasons.NoChecksYet, MergeReasons.NoChecksRan,
        };

        Assert.Equal(named.Order(), reasons.Order());
    }

    [Fact]
    public void EveryReasonTheJudgeHas_NamesOneQuestionInTheOrder()
    {
        var questions = typeof(MergeQuestions).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        var reasons = typeof(MergeReasons).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.Equal(questions.Order(), MergeQuestions.Order.Order());
        Assert.Equal(MergeQuestions.Order.Length, MergeQuestions.Order.Distinct().Count());

        foreach (var reason in reasons.Where(r => r != MergeReasons.Ready))
        {
            var question = MergeWorkTests.ReasonCases[reason].Question;
            Assert.Contains(question, MergeQuestions.Order);
        }

        Assert.Equal("", MergeWorkTests.ReasonCases[MergeReasons.Ready].Question);
    }

    [Theory]
    [InlineData(WorkKinds.Merge, MergeReasons.Ready, "driver:the next time runner-1 looks")]
    [InlineData(WorkKinds.Update, MergeReasons.BehindTrunk, "driver:the next time runner-1 looks,forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.BuildRunning, "forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.ForgeCatchingUp, "forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.NoChecksYet, "forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.NoChecksRan, "forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.Unchecked, "runner:a runner")]
    [InlineData(WorkKinds.Pending, MergeReasons.BuildUnread, "runner:a runner")]
    [InlineData(WorkKinds.Pushback, MergeReasons.Conflict, "driver:the next time runner-1 looks")]
    public void MoversOf_TheHead_NamesWhoActsOnIt(string kind, string reason, string expected)
    {
        Assert.Equal(expected, Words(TrainsRead.MoversOf(kind, reason, Head, "runner-1", false, null, null)));
    }

    [Theory]
    [InlineData(WorkKinds.Merge, MergeReasons.Ready, "turn:its turn behind AAA-1")]
    [InlineData(WorkKinds.Update, MergeReasons.BehindTrunk, "turn:its turn behind AAA-1")]
    [InlineData(WorkKinds.Pending, MergeReasons.BuildRunning, "turn:its turn behind AAA-1,forge:the forge")]
    [InlineData(WorkKinds.Pending, MergeReasons.Unchecked, "turn:its turn behind AAA-1,runner:a runner")]
    [InlineData(WorkKinds.Hold, MergeReasons.Draft, "person:a person")]
    [InlineData(WorkKinds.Hold, MergeReasons.PlaybookFile, "person:a person")]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkBuild, "ticket:AAA-9,forge:the forge")]
    [InlineData(WorkKinds.Hold, MergeReasons.TrunkFailing, "ticket:AAA-9,forge:the forge")]
    [InlineData(WorkKinds.Pushback, MergeReasons.BuildFailed, "driver:the next time runner-1 looks")]
    public void MoversOf_ARowBehindTheHead_NamesItsTurnThenWhatItWaitsOn(string kind, string reason, string expected)
    {
        Assert.Equal(expected, Words(TrainsRead.MoversOf(kind, reason, Behind(), "runner-1", false, "AAA-9", null)));
    }

    [Fact]
    public void MoversOf_WithNoDriver_TheHeadAndAPushbackSayNobody()
    {
        Assert.Equal("nobody:nobody", Words(TrainsRead.MoversOf(WorkKinds.Merge, MergeReasons.Ready, Head, null, false, null, null)));
        Assert.Equal("nobody:nobody", Words(TrainsRead.MoversOf(WorkKinds.Pending, MergeReasons.BuildRunning, Head, null, false, null, null)));
        Assert.Equal("nobody:nobody", Words(TrainsRead.MoversOf(WorkKinds.Pushback, MergeReasons.Conflict, Behind(), null, false, null, null)));
    }

    [Fact]
    public void MoversOf_TheHeadOfAStandingTrain_SaysNobodyEvenWithADriver()
    {
        Assert.Equal("nobody:nobody", Words(TrainsRead.MoversOf(WorkKinds.Merge, MergeReasons.Ready, Head, "runner-1", true, null, null)));
        Assert.Equal("turn:its turn behind AAA-1", Words(TrainsRead.MoversOf(WorkKinds.Merge, MergeReasons.Ready, Behind(), "runner-1", true, null, null)));
    }

    [Fact]
    public void MoversOf_ATrunkHoldWithNoNamedFix_NamesOnlyTheForge()
    {
        Assert.Equal("forge:the forge", Words(TrainsRead.MoversOf(WorkKinds.Hold, MergeReasons.TrunkBuild, Behind(), "runner-1", false, null, null)));
    }

    [Fact]
    public void MoversOf_WithAKnownInterval_SaysHowOftenTheDriverLooks()
    {
        Assert.Equal(
            "driver:runner-1 looks again every 20 seconds",
            Words(TrainsRead.MoversOf(WorkKinds.Merge, MergeReasons.Ready, Head, "runner-1", false, null, 20)));
        Assert.Equal(
            "driver:runner-1 looks again every 20 seconds,forge:the forge",
            Words(TrainsRead.MoversOf(WorkKinds.Update, MergeReasons.BehindTrunk, Head, "runner-1", false, null, 20)));
        Assert.Equal(
            "driver:runner-1 looks again every 20 seconds",
            Words(TrainsRead.MoversOf(WorkKinds.Pushback, MergeReasons.Conflict, Behind(), "runner-1", false, null, 20)));
        Assert.Equal(
            "forge:the forge",
            Words(TrainsRead.MoversOf(WorkKinds.Pending, MergeReasons.BuildRunning, Head, "runner-1", false, null, 20)));
    }

    [Fact]
    public void RideMovers_NameTheStory()
    {
        Assert.Equal("ticket:AAA-4", Words(TrainsRead.RideMovers("AAA-4")));
    }

    private static string Words(IReadOnlyList<TrainMoverDto> movers) => string.Join(",", movers.Select(m => $"{m.Kind}:{m.Words}"));

    // ---- The lamp, and its sentence ----

    private static EfHatchProject Project(Action<EfHatchProject>? edit = null)
    {
        var project = new EfHatchProject { Id = 1, Key = "AAA", Name = "A", CreatedAt = Now };
        edit?.Invoke(project);
        return project;
    }

    private static Dispatch.TrainRow Row(
        EfHatchProject project, int number, string kind, string reason, Dispatch.TrainSlot slot, string sentence = "the judge's sentence")
    {
        var issue = new EfHatchIssue
        {
            Id = number, ProjectId = project.Id, Project = project, Number = number, Type = "story", Title = $"row {number}",
            StatusId = 1, Rank = number, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
        };

        return new Dispatch.TrainRow(issue, slot, new MergeWork.Judgement(kind, sentence, reason), PriorityLevels.Normal, null, false, false);
    }

    private static Dispatch.ProjectTrain Train(EfHatchProject project, params Dispatch.TrainRow[] rows) => new(project, rows, []);

    [Fact]
    public void LampOf_NothingApproved_IsEmpty()
    {
        Assert.Equal(TrainLamps.Empty, TrainsRead.LampOf(Train(Project()), hasDriver: true));
        Assert.Equal(TrainLamps.Empty, TrainsRead.LampOf(Train(Project()), hasDriver: false));
    }

    [Fact]
    public void LampOf_AHeadReadyAndALiveDriver_IsMoving()
    {
        var project = Project();
        var train = Train(project, Row(project, 1, WorkKinds.Merge, MergeReasons.Ready, Head));
        var update = Train(project, Row(project, 1, WorkKinds.Update, MergeReasons.BehindTrunk, Head));

        Assert.Equal(TrainLamps.Moving, TrainsRead.LampOf(train, hasDriver: true));
        Assert.Equal(TrainLamps.Moving, TrainsRead.LampOf(update, hasDriver: true));
    }

    [Fact]
    public void LampOf_AHeadWaitingOnTheForge_IsWaiting()
    {
        var project = Project();
        var train = Train(project, Row(project, 1, WorkKinds.Pending, MergeReasons.BuildRunning, Head));

        Assert.Equal(TrainLamps.Waiting, TrainsRead.LampOf(train, hasDriver: true));
    }

    [Fact]
    public void LampOf_EveryRowHeldOrGoingBack_IsWaiting_WhateverTheRoster()
    {
        var project = Project();
        var train = Train(project,
            Row(project, 1, WorkKinds.Hold, MergeReasons.Draft, new Dispatch.TrainSlot(1, false, null)),
            Row(project, 2, WorkKinds.Pushback, MergeReasons.Conflict, new Dispatch.TrainSlot(2, false, null)));

        Assert.Equal(TrainLamps.Waiting, TrainsRead.LampOf(train, hasDriver: false));
        Assert.Equal(TrainLamps.Waiting, TrainsRead.LampOf(train, hasDriver: true));
    }

    [Fact]
    public void LampOf_AWorkableRowAndNoRunnerToDriveIt_IsStanding()
    {
        var project = Project();
        var train = Train(project, Row(project, 1, WorkKinds.Merge, MergeReasons.Ready, Head));

        Assert.Equal(TrainLamps.Standing, TrainsRead.LampOf(train, hasDriver: false));
    }

    [Fact]
    public void LampOf_ADriverPassedOverOnTheHeadThatIsStillThere_IsStanding()
    {
        var project = Project(p =>
        {
            p.TrainStalledDrivers = RunnerTagColumn.Write(["runner-1"]);
            p.TrainWatchedIssueId = 1;
        });
        var train = Train(project, Row(project, 1, WorkKinds.Merge, MergeReasons.Ready, Head));

        Assert.Equal(TrainLamps.Standing, TrainsRead.LampOf(train, hasDriver: true));
    }

    [Fact]
    public void LampOf_APassOverOnAnotherHead_IsNotStanding()
    {
        var project = Project(p =>
        {
            p.TrainStalledDrivers = RunnerTagColumn.Write(["runner-1"]);
            p.TrainWatchedIssueId = 99;
        });
        var train = Train(project, Row(project, 1, WorkKinds.Merge, MergeReasons.Ready, Head));

        Assert.Equal(TrainLamps.Moving, TrainsRead.LampOf(train, hasDriver: true));
    }

    [Fact]
    public void LampOf_OnlyTasksRidingAStory_IsWaiting()
    {
        var project = Project();
        var train = new Dispatch.ProjectTrain(project, [], [new Dispatch.TrainRide(7, "AAA-4")]);

        Assert.Equal(TrainLamps.Waiting, TrainsRead.LampOf(train, hasDriver: false));
    }

    [Fact]
    public void NextOf_SaysWhatHappensNext_ForEachLamp()
    {
        var project = Project(p =>
        {
            p.TrainStalledDrivers = RunnerTagColumn.Write(["runner-1"]);
            p.TrainWatchedIssueId = 1;
        });
        var plain = Project();

        var merge = Train(plain, Row(plain, 1, WorkKinds.Merge, MergeReasons.Ready, Head));
        var update = Train(plain, Row(plain, 1, WorkKinds.Update, MergeReasons.BehindTrunk, Head));
        var waiting = Train(plain, Row(plain, 1, WorkKinds.Pending, MergeReasons.BuildRunning, Head, "its build on abc is still running"));
        var allHeld = Train(plain, Row(plain, 1, WorkKinds.Hold, MergeReasons.Draft, new Dispatch.TrainSlot(1, false, null)));
        var passedOver = Train(project, Row(project, 1, WorkKinds.Merge, MergeReasons.Ready, Head));

        Assert.Equal("runner-1 merges AAA-1, the head of AAA's train.", TrainsRead.NextOf(merge, TrainLamps.Moving, "runner-1", null, null));
        Assert.Equal("runner-1 brings AAA-1, the head of AAA's train, current with its trunk.", TrainsRead.NextOf(update, TrainLamps.Moving, "runner-1", null, null));
        Assert.Equal(
            "AAA-1 heads AAA's train and waits - its build on abc is still running (driver runner-1, runner-2 next in line).",
            TrainsRead.NextOf(waiting, TrainLamps.Waiting, "runner-1", "runner-2", null));
        Assert.Equal(
            "AAA-1 heads AAA's train and waits - its build on abc is still running (no driver).",
            TrainsRead.NextOf(waiting, TrainLamps.Waiting, null, null, null));
        Assert.Equal(
            "None of AAA's 1 approved ticket can merge yet: each is held, going back or riding a story.",
            TrainsRead.NextOf(allHeld, TrainLamps.Waiting, "runner-1", null, null));
        Assert.Equal(
            "No live runner can drive AAA, so AAA-1 stands ready and waits for one.",
            TrainsRead.NextOf(merge, TrainLamps.Standing, null, null, null));
        Assert.Equal(
            "AAA-1 has stood ready on AAA's train; the board passed runner-1 over and waits on runner-2.",
            TrainsRead.NextOf(passedOver, TrainLamps.Standing, "runner-2", null, null));
        Assert.Equal(
            "runner-1 merges AAA-1, the head of AAA's train, within 20 seconds.",
            TrainsRead.NextOf(merge, TrainLamps.Moving, "runner-1", null, 20));
        Assert.Equal(
            "runner-1 brings AAA-1, the head of AAA's train, current with its trunk, within 20 seconds.",
            TrainsRead.NextOf(update, TrainLamps.Moving, "runner-1", null, 20));
        Assert.Equal(
            "AAA-1 heads AAA's train and waits - its build on abc is still running (driver runner-1, runner-2 next in line).",
            TrainsRead.NextOf(waiting, TrainLamps.Waiting, "runner-1", "runner-2", 20));
        Assert.Equal("Nothing is approved on AAA, so there is nothing to merge.", TrainsRead.NextOf(Train(plain), TrainLamps.Empty, null, null, null));
    }

    [Fact]
    public void NextOf_AProjectThatLandsOnItsTrunk_SaysSo()
    {
        var project = Project(p => p.Landing = Landings.Trunk);

        Assert.Equal("AAA lands on its trunk, so it has no merge train to wait in.", TrainsRead.NextOf(Train(project), TrainLamps.Empty, null, null, null));
    }

    [Fact]
    public void BuildOf_ReadsTheStoredVerdict()
    {
        EfHatchTrunkBuild Row(string verdict, string? failing = null) => new()
        {
            Remote = "r", Canonical = "r", Trunk = "main", Sha = "a", ShaSince = Now, Verdict = verdict, Failing = failing,
            CheckedAt = Now, Runner = "x", CheckedBy = "x",
        };
        var failingJson = EfHatchBuildCheck.WriteFailing([new FailingCheckDto("lint", null)]);

        Assert.Equal(TrainBuilds.Unknown, TrainsRead.BuildOf(null));
        Assert.Equal(TrainBuilds.Passes, TrainsRead.BuildOf(Row(BuildVerdicts.Passed)));
        Assert.Equal(TrainBuilds.Runs, TrainsRead.BuildOf(Row(BuildVerdicts.Pending)));
        Assert.Equal(TrainBuilds.Fails, TrainsRead.BuildOf(Row(BuildVerdicts.Failed, failingJson)));
        Assert.Equal(TrainBuilds.Fails, TrainsRead.BuildOf(Row(BuildVerdicts.Pending, failingJson)));
    }

    [Theory]
    [InlineData("""{"from":"merges","to":"done","merged":true}""", true)]
    [InlineData("""{"from":"merges","to":"done","merged":true,"with":"AAA-4"}""", false)]
    [InlineData("""{"from":"merges","to":"done"}""", false)]
    [InlineData("""{"merged":false}""", false)]
    [InlineData("not json", false)]
    [InlineData(null, false)]
    public void MarkedMergedAlone_IsATicketsOwnMerge_NotOneItWasCarriedInWith(string? payload, bool expected)
    {
        Assert.Equal(expected, Ballot.MarkedMergedAlone(payload));
    }

    [Fact]
    public void TheWireWords_AreKebabCase_AndEachListHoldsEveryConstant()
    {
        foreach (var all in new[]
                 {
                     TrainLamps.All, TrainStates.All, TrainMovers.All, TrainTags.All, TrainBuilds.All, TrainBoardings.All, TrainChecks.All,
                 })
            Assert.All(all, word => Assert.Matches("^[a-z]+(-[a-z]+)*$", word));

        Assert.Equal(4, TrainLamps.All.Count);
        Assert.Equal(13, TrainStates.All.Count);
        Assert.Equal(3, TrainBoardings.All.Count);
        Assert.Equal(7, TrainMovers.All.Count);
        Assert.Equal(3, TrainTags.All.Count);
        Assert.Equal(4, TrainBuilds.All.Count);
        Assert.Equal(3, TrainChecks.All.Count);
    }

    // ---- The election, in words ----

    private static ElectedRunner Elected(
        string name, string? failedTest = null, string? cause = null, int? bound = null, bool drives = false) =>
        new(name, null, null, [], failedTest, cause, bound, drives);

    [Fact]
    public void WordsOf_NotHeard_NamesTheConfiguredBound()
    {
        var runner = Elected("r", failedTest: DriverWalk.Heard, cause: DriverWalk.NotHeard);

        Assert.Equal("Cannot drive. Not heard from in 90 seconds.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_NotHeard_AWholeMinuteBound_SaysMinutes()
    {
        var runner = Elected("r", failedTest: DriverWalk.Heard, cause: DriverWalk.NotHeard);

        Assert.Equal("Cannot drive. Not heard from in 2 minutes.", TrainsRead.WordsOf(runner, "AAA", null, 0, 120, null, null));
    }

    [Fact]
    public void WordsOf_NeverHeard()
    {
        var runner = Elected("r", failedTest: DriverWalk.Heard, cause: DriverWalk.NeverHeard);

        Assert.Equal("Cannot drive. It has never been heard from.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_NotLoop()
    {
        var runner = Elected("r", failedTest: DriverWalk.Loop, cause: DriverWalk.NotLoop);

        Assert.Equal("Cannot drive. It does not run as a loop.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_Retired()
    {
        var runner = Elected("r", failedTest: DriverWalk.Loop, cause: DriverWalk.Retired);

        Assert.Equal("Cannot drive. It is retired.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_AgentDown()
    {
        var runner = Elected("r", failedTest: DriverWalk.Agent, cause: DriverWalk.AgentDown);

        Assert.Equal("Cannot drive. Its agent is down.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_ForgeFails()
    {
        var runner = Elected("r", failedTest: DriverWalk.Forge, cause: DriverWalk.ForgeFails);

        Assert.Equal("Cannot drive. Its forge sign-in fails.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_NoCheckout_OneRepository_IsSingular()
    {
        var runner = Elected("r", failedTest: DriverWalk.Checkout, cause: DriverWalk.NoCheckout, bound: 1);

        Assert.Equal("Cannot drive. It holds no checkout of AAA's repository.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_NoCheckout_SeveralRepositories_IsPlural()
    {
        var runner = Elected("r", failedTest: DriverWalk.Checkout, cause: DriverWalk.NoCheckout, bound: 2);

        Assert.Equal("Cannot drive. It holds no checkout of AAA's repositories.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_Sees()
    {
        var runner = Elected("r", failedTest: DriverWalk.Merge, cause: DriverWalk.Sees);

        Assert.Equal("Cannot drive. Its key's owner cannot see AAA.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_Owns()
    {
        var runner = Elected("r", failedTest: DriverWalk.Merge, cause: DriverWalk.Owns);

        Assert.Equal(
            "Cannot drive. Its key belongs to nobody who owns or approves AAA.", TrainsRead.WordsOf(runner, "AAA", null, 0, 90, null, null));
    }

    [Fact]
    public void WordsOf_TrainStalled_NamesWhoDrivesInsteadAndWhen()
    {
        var runner = Elected("r", failedTest: DriverWalk.PassedOver, cause: DriverWalk.TrainStalled);
        var at = new DateTimeOffset(2026, 9, 2, 12, 11, 0, TimeSpan.Zero);

        Assert.Equal("Passed over at 12:11 UTC. Britta drives instead.", TrainsRead.WordsOf(runner, "AAA", "r", 2, 90, at, "Britta"));
    }

    [Fact]
    public void WordsOf_Drives_Alone_SaysTheOnlyRunner()
    {
        var runner = Elected("r", drives: true);

        Assert.Equal("Drives. It is the only runner that can drive AAA.", TrainsRead.WordsOf(runner, "AAA", null, 1, 90, null, "r"));
    }

    [Fact]
    public void WordsOf_Drives_WithOthers_NamesHowManyCanDrive()
    {
        var runner = Elected("r", drives: true);

        Assert.Equal("Drives. It has run longest of the 3 that can drive.", TrainsRead.WordsOf(runner, "AAA", null, 3, 90, null, "r"));
    }

    [Fact]
    public void WordsOf_Drives_HandedBackFromAPassOver_NamesWhen()
    {
        var runner = Elected("r", drives: true);
        var at = new DateTimeOffset(2026, 9, 2, 12, 11, 0, TimeSpan.Zero);

        Assert.Equal(
            "Passed over at 12:11 UTC. Nobody else can drive, so the board handed the train back.",
            TrainsRead.WordsOf(runner, "AAA", "r", 1, 90, at, "r"));
    }

    [Fact]
    public void WordsOf_PassesAllSeven_NotFirst_SaysWhoHasRunLonger()
    {
        var runner = Elected("r");

        Assert.Equal("Can drive. Britta has run longer.", TrainsRead.WordsOf(runner, "AAA", null, 2, 90, null, "Britta"));
    }

    // ---- The route ----

    private static string RunnerName() => $"runner-{Guid.NewGuid():N}";

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {result.Result?.GetType().Name ?? "nothing"}");

    private const string RemoteUrl = "https://example.com/o/r";
    private const string SecondRemoteUrl = "https://example.com/o/second";

    private sealed class Rig
    {
        public required DbContextOptions<HatchContext> Options { get; init; }
        public required BoardVersion Version { get; init; }
        public required FakeTimeProvider Time { get; init; }
        public required TrainShare Share { get; init; }
        public required int MergesId { get; init; }
        public required int ReviewId { get; init; }
        public required int DoneId { get; init; }
        public required int InProgressId { get; init; }
        public Dictionary<string, int> Projects { get; } = [];

        public StubActorDirectory Actors { get; } = new();
        public StubCallerIdentity Caller { get; } = new();
        public IOptions<AuthOptions> Auth { get; set; } = Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = true });

        private readonly StubHatchRevision revision = new();

        public IAuthService Keys { get; } = new AuthService(
            new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
            Microsoft.Extensions.Options.Options.Create(new AuthOptions()), new FakeTimeProvider(Now), NullLogger<AuthService>.Instance);

        public HatchContext Open(VisibleProjects? visible = null) => ScopeSeed.Request(Options, visible ?? VisibleProjects.Everything);

        public Runners Runners() =>
            new(Microsoft.Extensions.Options.Options.Create(new HatchOptions()),
                Microsoft.Extensions.Options.Options.Create(new AuthOptions { Enabled = true }), revision);

        public TrainsController Trains(VisibleProjects? visible = null, bool shared = false)
        {
            var db = Open(visible);
            var runners = Runners();
            return new TrainsController(
                db, Actors, TestClaims.With(), Time, runners, Keys, new RunnerSessions(runners), Caller, Auth,
                new DriverPress(db, Actors, Caller, Auth), shared ? Share : null);
        }

        public WorkController Work(VisibleProjects? visible = null)
        {
            var db = Open(visible);
            var runners = Runners();
            return new WorkController(
                db, Actors, TestClaims.With(), Time, Microsoft.Extensions.Options.Options.Create(new HatchOptions()), new RankService(db),
                new WorkControllerTests.StubCallerIdentity
                {
                    Key = new EfApiKey { Name = "hatch-loop", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now },
                },
                runners, Keys, new RunnerSessions(runners));
        }

        public async Task<TrainsDto> ReadAsync(VisibleProjects? visible = null, bool shared = false) =>
            Value(await Trains(visible, shared).Get(default));

        /// <summary>A write through a context that carries the board version's interceptors.</summary>
        public async Task WriteAsync(Func<HatchContext, Task> write)
        {
            await using var db = new HatchContext(Options);
            await write(db);
            await db.SaveChangesAsync();
        }

        public async Task<int> ProjectAsync(string key, Action<EfHatchProject>? edit = null, params (string Remote, string? Branch)[] repos)
        {
            var id = 0;
            await WriteAsync(async db =>
            {
                var project = new EfHatchProject { Key = key, Name = key, CreatedAt = Now };
                edit?.Invoke(project);
                db.Add(project);
                await db.SaveChangesAsync();
                id = project.Id;

                var order = 0;
                foreach (var (remote, branch) in repos)
                {
                    var (canonical, _) = RemoteIdentity.Canonical(remote);
                    db.Add(new EfHatchProjectRepository
                    {
                        ProjectId = project.Id, Remote = remote, Canonical = canonical!, BaseBranch = branch, SortOrder = order++, CreatedAt = Now,
                    });
                }
            });
            Projects[key] = id;
            return id;
        }

        public async Task<EfHatchIssue> IssueAsync(
            string project, int number, int statusId, long rank = 1, string type = "story", string? pullRequest = "auto", Action<EfHatchIssue>? edit = null)
        {
            EfHatchIssue? issue = null;
            await WriteAsync(async db =>
            {
                issue = new EfHatchIssue
                {
                    ProjectId = Projects[project], Number = number, Type = type, Title = $"{project} row {number}", Description = "",
                    StatusId = statusId, Rank = rank, CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
                    PullRequestUrl = pullRequest == "auto" ? $"https://example.com/o/r/pull/{Projects[project]}{number}" : pullRequest,
                };
                edit?.Invoke(issue);
                db.Issues.Add(issue);
                await Task.CompletedTask;
            });
            return issue!;
        }

        public Task MergeCheckAsync(EfHatchIssue issue, string verdict) => WriteAsync(async db =>
        {
            var (canonical, _) = RemoteIdentity.Canonical(RemoteUrl);
            db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = issue.Id, Remote = RemoteUrl, Canonical = canonical!, Trunk = "main", TrunkSha = new string('a', 40), Verdict = verdict,
                Branch = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? "a-branch" : null,
                BranchSha = verdict is MergeVerdicts.Clean or MergeVerdicts.Conflicted ? new string('b', 40) : null,
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Task.CompletedTask;
        });

        public Task BuildCheckAsync(EfHatchIssue issue, string verdict) => WriteAsync(async db =>
        {
            var (canonical, _) = RemoteIdentity.Canonical(RemoteUrl);
            db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = issue.Id, Remote = RemoteUrl, Canonical = canonical!, Branch = "a-branch", Sha = new string('b', 40),
                ShaSince = Now.AddHours(-2), Verdict = verdict, Failing = EfHatchBuildCheck.WriteFailing([]),
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Task.CompletedTask;
        });

        public Task LandingAsync(EfHatchIssue issue, string? containedBy = "c") => WriteAsync(async db =>
        {
            var (canonical, _) = RemoteIdentity.Canonical(RemoteUrl);
            db.Landings.Add(new EfHatchLanding
            {
                IssueId = issue.Id, Remote = RemoteUrl, Canonical = canonical!, Trunk = "main", Sha = new string('d', 40),
                ContainedBy = containedBy is null ? null : new string(containedBy[0], 40), RecordedAt = Now, RecordedBy = "runner", CheckedAt = Now,
            });
            await Task.CompletedTask;
        });

        public Task TrunkBuildAsync(string verdict, string sha) => WriteAsync(async db =>
        {
            var (canonical, _) = RemoteIdentity.Canonical(RemoteUrl);
            db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                Remote = RemoteUrl, Canonical = canonical!, Trunk = "main", Sha = new string(sha[0], 40), ShaSince = Now.AddHours(-2), Verdict = verdict,
                Failing = EfHatchBuildCheck.WriteFailing([]), CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            await Task.CompletedTask;
        });

        public async Task LoopRunnerAsync(string name, DateTimeOffset? lastSeen = null, int? mergeInterval = null, Guid? forPersonId = null)
        {
            await WriteAsync(async db =>
            {
                db.LegacyRunners.Add(new EfHatchRunner
                {
                    Name = name, Kind = EfHatchRunner.LoopKind, FirstSeenAt = Now.AddDays(-1), LastSeenAt = lastSeen ?? Now,
                    State = EfHatchRunner.Running, Standing = true, MergeIntervalSeconds = mergeInterval, ForPersonId = forPersonId,
                });
                await Task.CompletedTask;
            });
        }
    }

    private static async Task<Rig> NewAsync(int shareSeconds = 5)
    {
        var version = new BoardVersion();
        var options = new DbContextOptionsBuilder<HatchContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(version.Interceptors).Options;
        var time = new FakeTimeProvider(Now);

        int merges = 0, done = 0, doing = 0, reviewing = 0;
        await using (var db = new HatchContext(options))
        {
            var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            var progress = new EfHatchStatus { Name = "in progress", SortOrder = 30 };
            var review = new EfHatchStatus { Name = "review", SortOrder = 35 };
            var mergesStatus = new EfHatchStatus { Name = "merges", SortOrder = 37, IsProtected = true, MergesPullRequest = true };
            var doneStatus = new EfHatchStatus { Name = "done", SortOrder = 40, IsTerminal = true };
            db.AddRange(todo, progress, review, mergesStatus, doneStatus);
            await db.SaveChangesAsync();
            merges = mergesStatus.Id;
            done = doneStatus.Id;
            doing = progress.Id;
            reviewing = review.Id;
        }

        return new Rig
        {
            Options = options,
            Version = version,
            Time = time,
            MergesId = merges,
            ReviewId = reviewing,
            DoneId = done,
            InProgressId = doing,
            Share = new TrainShare(version, time, Microsoft.Extensions.Options.Options.Create(new HatchOptions { ReviewShareSeconds = shareSeconds })),
        };
    }

    [Fact]
    public async Task AProjectTheCallerCannotSee_IsNotInTheAnswer_AndALinesProjectNeverIs()
    {
        var rig = await NewAsync();
        var a = await rig.ProjectAsync("AAA");
        await rig.ProjectAsync("BBB");
        await rig.ProjectAsync("LST", p => p.Kind = ProjectKinds.List);

        var all = await rig.ReadAsync();
        var some = await rig.ReadAsync(ScopeSeed.Only(a));
        var none = await rig.ReadAsync(VisibleProjects.Nothing);

        Assert.Equal(["AAA", "BBB"], all.Trains.Select(t => t.Project));
        Assert.Equal(["AAA"], some.Trains.Select(t => t.Project));
        Assert.Empty(none.Trains);
        Assert.DoesNotContain("BBB", JsonSerializer.Serialize(some));
    }

    [Fact]
    public async Task TheEntries_AreStandingThenWaitingThenMovingThenEmpty_AndByKeyInsideEach()
    {
        var rig = await NewAsync();
        await rig.LoopRunnerAsync(RunnerName());

        // Moving: a clean row at the head, and a live runner to drive it.
        await rig.ProjectAsync("MVA");
        var moving = await rig.IssueAsync("MVA", 1, rig.MergesId);
        await rig.MergeCheckAsync(moving, MergeVerdicts.Clean);

        // Waiting: its only row is a draft, held for a person.
        await rig.ProjectAsync("WTB");
        await rig.IssueAsync("WTB", 1, rig.MergesId, edit: i => i.PullRequestClosedAt = Now.AddHours(-1));

        // Standing: a clean head the board has passed a driver over on.
        await rig.ProjectAsync("STC");
        var standing = await rig.IssueAsync("STC", 1, rig.MergesId);
        await rig.MergeCheckAsync(standing, MergeVerdicts.Clean);
        await rig.WriteAsync(async db =>
        {
            var project = await db.Projects.SingleAsync(p => p.Key == "STC");
            project.TrainStalledDrivers = RunnerTagColumn.Write(["gone-runner"]);
            project.TrainWatchedIssueId = standing.Id;
        });

        // Empty, twice, and a second moving one that sorts before the first by key.
        await rig.ProjectAsync("EMD");
        await rig.ProjectAsync("EMA");
        await rig.ProjectAsync("MVA2");
        var movingToo = await rig.IssueAsync("MVA2", 1, rig.MergesId);
        await rig.MergeCheckAsync(movingToo, MergeVerdicts.Clean);

        var answer = await rig.ReadAsync();

        Assert.Equal(
            [("STC", TrainLamps.Standing), ("WTB", TrainLamps.Waiting), ("MVA", TrainLamps.Moving), ("MVA2", TrainLamps.Moving), ("EMA", TrainLamps.Empty), ("EMD", TrainLamps.Empty)],
            answer.Trains.Select(t => (t.Project, t.Lamp)));
    }

    [Fact]
    public async Task TheBounds_AreWhatTheBoardUsed()
    {
        var rig = await NewAsync(shareSeconds: 7);
        var runners = rig.Runners();

        var answer = await rig.ReadAsync(shared: true);

        Assert.Equal(new TrainBoundsDto(runners.GoneAfterSeconds, runners.TrainStallSeconds, 7), answer.Bounds);
    }

    [Fact]
    public async Task TheDriver_IsTheOneTheElectionNames_FromTheSameRoster()
    {
        var rig = await NewAsync();
        var first = RunnerName();
        var second = RunnerName();
        await rig.LoopRunnerAsync(first, Now.AddSeconds(-30));
        await rig.LoopRunnerAsync(second, Now.AddSeconds(-10));
        await rig.WriteAsync(async db =>
        {
            foreach (var r in db.LegacyRunners) r.FirstSeenAt = r.Name == first ? Now.AddDays(-30) : Now.AddDays(-1);
            await Task.CompletedTask;
        });
        var a = await rig.ProjectAsync("AAA");
        var row = await rig.IssueAsync("AAA", 1, rig.MergesId);
        await rig.MergeCheckAsync(row, MergeVerdicts.Clean);

        await using var db = rig.Open();
        var elected = await rig.Runners().ProjectDriversAsync(db, rig.Keys, Now, default);
        var roster = await rig.Runners().ProjectRosterAsync(db, rig.Keys, Now, default);

        var driver = Assert.Single((await rig.ReadAsync()).Trains).Driver;

        Assert.Equal(elected[a].Name, driver.Name);
        Assert.Equal(elected[a].LastSeenAt, driver.LastHeardAt);
        Assert.Equal(roster[a][1].Name, driver.NextInLine);
    }

    [Fact]
    public async Task ANoDriverTrain_SaysNoDriver()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");

        var driver = Assert.Single((await rig.ReadAsync()).Trains).Driver;

        Assert.Null(driver.Name);
        Assert.Null(driver.LastHeardAt);
        Assert.Null(driver.NextInLine);
        Assert.Null(driver.LastWords);
    }

    [Fact]
    public async Task TheLastWords_AreTheDriversNewestCommentOnTheHead_NotADraft_AndCutShort()
    {
        var rig = await NewAsync();
        var runner = RunnerName();
        await rig.LoopRunnerAsync(runner);
        await rig.ProjectAsync("AAA");
        var head = await rig.IssueAsync("AAA", 1, rig.MergesId);
        await rig.MergeCheckAsync(head, MergeVerdicts.Clean);
        await rig.WriteAsync(async db =>
        {
            db.Comments.AddRange(
                new EfHatchComment { IssueId = head.Id, Author = runner, Body = "older words", CreatedAt = Now.AddHours(-3) },
                new EfHatchComment { IssueId = head.Id, Author = runner, Body = new string('x', 500), CreatedAt = Now.AddHours(-2) },
                new EfHatchComment { IssueId = head.Id, Author = runner, Body = "a draft", Kind = EfHatchComment.Draft, CreatedAt = Now.AddHours(-1) },
                new EfHatchComment { IssueId = head.Id, Author = "somebody else", Body = "not the driver", CreatedAt = Now.AddMinutes(-1) });
            await Task.CompletedTask;
        });

        var words = Assert.Single((await rig.ReadAsync()).Trains).Driver.LastWords;

        Assert.NotNull(words);
        Assert.Equal(new string('x', 300) + ".", words.Text);
        Assert.Equal(Now.AddHours(-2), words.At);
    }

    [Fact]
    public async Task TheDriversMergeInterval_ReadsInTheDriverTheNextSentenceAndTheMovers()
    {
        var rig = await NewAsync();
        var runner = RunnerName();
        await rig.LoopRunnerAsync(runner, mergeInterval: 20);
        await rig.ProjectAsync("AAA");
        var head = await rig.IssueAsync("AAA", 1, rig.MergesId, rank: 1);
        await rig.MergeCheckAsync(head, MergeVerdicts.Clean);

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(runner, train.Driver.Name);
        Assert.Equal(20, train.Driver.MergeIntervalSeconds);
        Assert.Equal(TrainLamps.Moving, train.Lamp);
        Assert.EndsWith(", within 20 seconds.", train.Next);
        Assert.Equal($"{runner} looks again every 20 seconds", train.Approved[0].Next[0].Words);
    }

    [Fact]
    public async Task ADriverThatNeverSaidItsInterval_AnswersNullAndTheSentencesStayUnguessed()
    {
        var rig = await NewAsync();
        var runner = RunnerName();
        await rig.LoopRunnerAsync(runner);
        await rig.ProjectAsync("AAA");
        var head = await rig.IssueAsync("AAA", 1, rig.MergesId, rank: 1);
        await rig.MergeCheckAsync(head, MergeVerdicts.Clean);

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Null(train.Driver.MergeIntervalSeconds);
        Assert.Equal($"{runner} brings AAA-1, the head of AAA's train, current with its trunk.", train.Next);
        Assert.Equal($"the next time {runner} looks", train.Approved[0].Next[0].Words);
    }

    [Fact]
    public async Task AnIntervalOnlyALoopSessionSaid_IsReadFromTheNewestLiveOne_AndALegacyRowWins()
    {
        var rig = await NewAsync();
        var sessionOnly = RunnerName();
        var both = RunnerName();
        var neither = RunnerName();
        var ended = RunnerName();

        foreach (var name in new[] { sessionOnly, both, neither, ended })
        {
            var key = (await rig.Keys.CreateApiKeyAsync(name, null, default))!.Key;
            await rig.WriteAsync(async db =>
            {
                db.RunnerSessions.Add(new EfHatchRunnerSession
                {
                    ApiKeyId = key.Id, Kind = EfHatchRunner.LoopKind, State = EfHatchRunner.Running, StartedAt = Now.AddHours(-1),
                    LastSeenAt = Now.AddMinutes(-1), EndedAt = name == ended ? Now : null,
                    MergeIntervalSeconds = name == neither ? null : 20,
                });
                await Task.CompletedTask;
            });
        }

        await rig.LoopRunnerAsync(both, mergeInterval: 5);

        await using var db = rig.Open();
        var read = await rig.Runners().MergeIntervalsOfAsync(db, rig.Keys, [sessionOnly, both, neither, ended], default);

        Assert.Equal(20, read[sessionOnly]);
        Assert.Equal(5, read[both]);
        Assert.False(read.ContainsKey(neither));
        Assert.False(read.ContainsKey(ended));
        Assert.Empty(await rig.Runners().MergeIntervalsOfAsync(db, rig.Keys, [], default));
    }

    [Fact]
    public async Task TheRows_CarryPlaceStateTagsAndWho_AndASentenceTheQueueSaysToo()
    {
        var rig = await NewAsync();
        var runner = RunnerName();
        await rig.LoopRunnerAsync(runner);
        await rig.ProjectAsync("AAA");
        var first = await rig.IssueAsync("AAA", 1, rig.MergesId, rank: 1);
        var second = await rig.IssueAsync("AAA", 2, rig.MergesId, rank: 2);
        var held = await rig.IssueAsync("AAA", 3, rig.MergesId, rank: 3, edit: i => i.PullRequestClosedAt = Now.AddHours(-1));
        await rig.MergeCheckAsync(first, MergeVerdicts.Clean);
        await rig.MergeCheckAsync(second, MergeVerdicts.Clean);

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(3, train.ApprovedCount);
        Assert.Equal([1, 2, 3], train.Approved.Select(r => r.Place));
        Assert.Equal(["AAA-1", "AAA-2", "AAA-3"], train.Approved.Select(r => r.Key));
        Assert.Equal([TrainTags.Head], train.Approved[0].Tags);
        Assert.Empty(train.Approved[1].Tags);
        Assert.Equal(TrainStates.InLine, train.Approved[1].State);
        Assert.Equal("turn", train.Approved[1].Next[0].Kind);
        Assert.Equal(TrainStates.HeldPerson, train.Approved[2].State);
        Assert.Equal(["person"], train.Approved[2].Next.Select(m => m.Kind));
        Assert.All(train.Approved, r => Assert.Equal("normal", r.Priority));
        Assert.All(train.Approved, r => Assert.NotNull(r.PullRequestUrl));

        // The queue lists the rows it lists; for every one it also lists, the two sentences are the same text.
        var queue = Value(await rig.Work().GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        var shared = train.Approved.Where(r => queue.ContainsKey(r.Key) && queue[r.Key].Blocked is not null).ToList();
        Assert.NotEmpty(shared);
        foreach (var row in shared) Assert.Equal(queue[row.Key].Blocked, row.Sentence);
        Assert.Equal(runner, train.Driver.Name);
    }

    [Fact]
    public async Task ATaskRidingItsStory_IsListedWithNoPlace_AndTheStoriesSentence()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");
        await rig.WriteAsync(async db =>
        {
            var project = await db.Projects.SingleAsync(p => p.Key == "AAA");
            project.OnePullRequest = true;
        });
        var story = await rig.IssueAsync("AAA", 1, rig.MergesId, rank: 1);
        await rig.MergeCheckAsync(story, MergeVerdicts.Clean);
        var task = await rig.IssueAsync("AAA", 2, rig.MergesId, rank: 2, type: "task", pullRequest: null, edit: i => i.ParentId = story.Id);

        var train = Assert.Single((await rig.ReadAsync()).Trains);
        var ride = train.Approved.SingleOrDefault(r => r.Key == "AAA-2");

        Assert.NotNull(ride);
        Assert.Null(ride.Place);
        Assert.Equal(TrainStates.Rides, ride.State);
        Assert.Equal(Dispatch.RidesSentence("AAA-1"), ride.Sentence);
        Assert.Equal("ticket:AAA-1", Words(ride.Next));
        Assert.Equal(2, train.ApprovedCount);
        Assert.Equal([1], train.Approved.Where(r => r.Place is not null).Select(r => r.Place!.Value));
    }

    [Fact]
    public async Task AProjectThatLandsOnItsTrunk_HasItsTrunkAndDriver_ButNoRowsAndAnEmptyLamp()
    {
        var rig = await NewAsync();
        await rig.LoopRunnerAsync(RunnerName());
        await rig.ProjectAsync("AAA", p => p.Landing = Landings.Trunk, (RemoteUrl, "main"));
        var row = await rig.IssueAsync("AAA", 1, rig.MergesId, pullRequest: null);

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.True(train.LandsOnTrunk);
        Assert.Equal(TrainLamps.Empty, train.Lamp);
        Assert.Empty(train.Approved);
        Assert.Equal(0, train.ApprovedCount);
        Assert.Single(train.Trunks);
        Assert.NotEmpty(train.Next);

        // Whoever the election names for it, and nobody where it names none: a project that lands has no train to drive.
        await using var db = rig.Open();
        var elected = await rig.Runners().ProjectDriversAsync(db, rig.Keys, Now, default);
        Assert.Equal(elected.TryGetValue(rig.Projects["AAA"], out var driver) ? driver.Name : null, train.Driver.Name);
    }

    [Fact]
    public async Task TheTrunks_AreOneForEachBoundRepository_InTheProjectsOrder_AndOnlyTheFirstHasTheArrival()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA", null, (RemoteUrl, "main"), (SecondRemoteUrl, "develop"));
        var (firstCanonical, _) = RemoteIdentity.Canonical(RemoteUrl);

        var fix = await rig.IssueAsync("AAA", 1, rig.InProgressId, pullRequest: null);
        var arrived = await rig.IssueAsync("AAA", 2, rig.DoneId, pullRequest: null, edit: i => i.ClosedAt = Now.AddHours(-2));
        var carried = await rig.IssueAsync("AAA", 3, rig.DoneId, pullRequest: null, edit: i => i.ClosedAt = Now.AddHours(-1));
        await rig.WriteAsync(async db =>
        {
            db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                Remote = RemoteUrl, Canonical = firstCanonical!, Trunk = "main", Sha = new string('1', 40), ShaSince = Now,
                Verdict = BuildVerdicts.Failed, Failing = EfHatchBuildCheck.WriteFailing([new FailingCheckDto("lint", null), new FailingCheckDto("unit", null)]),
                OutageChecks = EfHatchTrunkBuild.WriteOutageChecks(["lint", "unit"]), FailingSince = Now, FixIssueId = fix.Id,
                CheckedAt = Now, Runner = "host:/checkout", CheckedBy = "runner",
            });
            db.IssueEvents.AddRange(
                new EfHatchIssueEvent
                {
                    IssueId = arrived.Id, Actor = "runner", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddHours(-2),
                    Payload = JsonSerializer.Serialize(new { from = "merges", to = "done", merged = true }),
                },
                new EfHatchIssueEvent
                {
                    IssueId = carried.Id, Actor = "runner", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddHours(-1),
                    Payload = JsonSerializer.Serialize(new { from = "merges", to = "done", merged = true, with = "AAA-9" }),
                });
            var project = await db.Projects.SingleAsync(p => p.Key == "AAA");
            project.TrainActBy = "the-merger";
            project.TrainActKind = TrainActKinds.Merged;
            project.TrainActIssueId = arrived.Id;
            project.TrainActAt = Now.AddHours(-2);
        });

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(["main", "develop"], train.Trunks.Select(t => t.Trunk));
        var main = train.Trunks[0];
        Assert.Equal(TrainBuilds.Fails, main.Build);
        Assert.Equal(new string('1', 40), main.Sha);
        Assert.Equal(["lint", "unit"], main.Failing);
        Assert.Equal("AAA-1", main.FixKey);
        Assert.Equal(new TrainArrivalDto("AAA-2", "the-merger", Now.AddHours(-2)), main.Arrival);

        var develop = train.Trunks[1];
        Assert.Equal(TrainBuilds.Unknown, develop.Build);
        Assert.Null(develop.Sha);
        Assert.Empty(develop.Failing);
        Assert.Null(develop.FixKey);
        Assert.Null(develop.Arrival);

        Assert.Equal("the-merger", train.Driver.LastAct?.Runner);
        Assert.Equal("AAA-2", train.Driver.LastAct?.IssueKey);
    }

    [Fact]
    public async Task TheArrival_NamesNoOne_WhenTheStoredActIsNotThatMerge()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA", null, (RemoteUrl, "main"));
        var arrived = await rig.IssueAsync("AAA", 1, rig.DoneId, pullRequest: null, edit: i => i.ClosedAt = Now.AddHours(-2));
        var other = await rig.IssueAsync("AAA", 2, rig.InProgressId, pullRequest: null);
        await rig.WriteAsync(async db =>
        {
            db.IssueEvents.Add(new EfHatchIssueEvent
            {
                IssueId = arrived.Id, Actor = "runner", Kind = EfHatchIssueEvent.StatusChanged, At = Now.AddHours(-2),
                Payload = JsonSerializer.Serialize(new { merged = true }),
            });
            var project = await db.Projects.SingleAsync(p => p.Key == "AAA");
            project.TrainActBy = "the-merger";
            project.TrainActKind = TrainActKinds.Merged;
            project.TrainActIssueId = other.Id;
            project.TrainActAt = Now.AddHours(-1);
        });

        var arrival = Assert.Single((await rig.ReadAsync()).Trains).Trunks[0].Arrival;

        Assert.Equal(new TrainArrivalDto("AAA-1", null, Now.AddHours(-2)), arrival);
    }

    // ---- Built once, and again when a write lands ----

    [Fact]
    public async Task TwoCallsInsideTheLife_BuildOnce_AndAWriteToAnInputBuildsAgain()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");

        var first = await rig.ReadAsync(shared: true);
        rig.Time.Advance(TimeSpan.FromSeconds(2));
        var second = await rig.ReadAsync(shared: true);

        // The controller wraps every answer afresh with the caller's own Press, so it is never the exact same
        // object twice; Bounds is untouched by that wrapping, and stands in for whether the shared build beneath
        // it ran once or twice.
        Assert.Same(first.Bounds, second.Bounds);

        await rig.ProjectAsync("BBB");
        var third = await rig.ReadAsync(shared: true);

        Assert.NotSame(first.Bounds, third.Bounds);
        Assert.Equal(["AAA", "BBB"], third.Trains.Select(t => t.Project));
    }

    [Fact]
    public async Task TheShare_EndsWhenTheDriverWouldBeHeardFromNoLonger_AndNotAfterTheLife()
    {
        var rig = await NewAsync(shareSeconds: 600);
        var runners = rig.Runners();
        await rig.LoopRunnerAsync(RunnerName(), Now.AddSeconds(-(runners.GoneAfterSeconds - 10)));
        await rig.ProjectAsync("AAA");

        var first = await rig.ReadAsync(shared: true);
        Assert.NotNull(Assert.Single(first.Trains).Driver.Name);

        rig.Time.Advance(TimeSpan.FromSeconds(11));
        var second = await rig.ReadAsync(shared: true);

        Assert.NotSame(first.Bounds, second.Bounds);
        Assert.Null(Assert.Single(second.Trains).Driver.Name);
    }

    [Fact]
    public async Task TwoScopes_ShareNothing()
    {
        var rig = await NewAsync();
        var a = await rig.ProjectAsync("AAA");
        await rig.ProjectAsync("BBB");

        var everyone = await rig.ReadAsync(shared: true);
        var some = await rig.ReadAsync(ScopeSeed.Only(a), shared: true);

        Assert.Equal(2, everyone.Trains.Count);
        Assert.Single(some.Trains);
    }

    // ---- The election ----

    [Fact]
    public async Task TheTestsList_IsDriverWalksOwnOrder()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");

        var tests = (await rig.ReadAsync()).Tests;

        Assert.Equal(DriverWalk.Describe.Select(d => d.Id), tests.Select(t => t.Id));
        Assert.Equal(DriverWalk.Describe.Select(d => d.Name), tests.Select(t => t.Name));
    }

    [Fact]
    public async Task ARunnerThatNeverBeat_IsListed_FailingHeard()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");
        Assert.NotNull(await rig.Keys.CreateApiKeyAsync("never-beat", null, default));

        var train = Assert.Single((await rig.ReadAsync()).Trains);
        var runner = Assert.Single(train.Election.Runners, r => r.Name == "never-beat");

        Assert.Equal(
            DriverWalk.TestIds.Select(id => id == DriverWalk.Heard ? TrainChecks.Failed : TrainChecks.NotReached),
            runner.Checks);
        Assert.False(runner.Drives);
        Assert.Null(runner.LastHeardAt);
        Assert.Equal("Cannot drive. It has never been heard from.", runner.Result);
    }

    [Fact]
    public async Task TheRunnersList_IsNarrowedToWhatTheCallerMaySee()
    {
        var rig = await NewAsync();
        var ownerId = Guid.NewGuid();
        var mine = RunnerName();
        var theirs = RunnerName();
        await rig.LoopRunnerAsync(mine, forPersonId: ownerId);
        await rig.LoopRunnerAsync(theirs);
        await rig.ProjectAsync("AAA");

        // Sharing on: a caller with a person cookie sees every runner.
        rig.Caller.Person = new EfPerson { Id = Guid.NewGuid(), Name = "person", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now };
        var everyone = Assert.Single((await rig.ReadAsync(shared: true)).Trains).Election.Runners.Select(r => r.Name).ToList();
        Assert.Contains(mine, everyone);
        Assert.Contains(theirs, everyone);

        // The same scope, a key whose owner is this one runner's owner: narrowed to that runner alone.
        rig.Caller.Person = null;
        rig.Caller.ApiKey = new EfApiKey
        {
            Name = "a-key", Prefix = "hatch_ak_", Hash = [], CreatedAt = Now,
            Owner = new EfPerson { Id = ownerId, Name = "owner", Role = PersonRole.User, CreatedAt = Now, UpdatedAt = Now },
        };
        rig.Actors.Principal = new Actor(ActorKind.Person, ownerId, "owner");
        var owned = Assert.Single((await rig.ReadAsync(shared: true)).Trains).Election.Runners.Select(r => r.Name).ToList();

        Assert.Contains(mine, owned);
        Assert.DoesNotContain(theirs, owned);
    }

    // ---- Tickets in review: the pure parts ----

    private static TrainsRead.ReviewFacts Facts(
        ReviewWork.Judgement judge, string? rides = null, bool waitingPr = false, string? hop = null,
        string? blockedKind = null, params string[] waitsOn) =>
        new(rides, waitingPr, hop, judge, blockedKind, waitsOn);

    private static ReviewWork.Judgement Folded(string? reason = null, bool approver = false, bool deadEnd = false) =>
        new(WorkKinds.Conflicts, "a sentence", Reason: reason, WaitsOnApprover: approver, DeadEnd: deadEnd);

    private static (string State, string Movers) Review(
        TrainsRead.ReviewFacts facts, string? driver = "runner-1", string? fixKey = null, int? interval = null)
    {
        var state = TrainsRead.ReviewStateOf(facts);
        return (state, Words(TrainsRead.ReviewMoversOf(facts, state, driver, fixKey, interval)));
    }

    [Fact]
    public void AReviewRowRidingAStory_Rides_AndTheStoryMovesIt()
    {
        Assert.Equal((TrainStates.Rides, "ticket:AAA-1"), Review(Facts(Folded(ReviewReasons.Clean, approver: true), rides: "AAA-1", waitingPr: true, hop: HopKinds.Approve)));
    }

    [Fact]
    public void AWrittenPullRequestNobodyOpened_IsWaiting_AndTheDriverOpensIt()
    {
        Assert.Equal((TrainStates.PullRequestWaiting, "driver:the next time runner-1 looks"), Review(Facts(Folded(ReviewReasons.Unchecked), waitingPr: true)));
        Assert.Equal((TrainStates.PullRequestWaiting, "nobody:nobody"), Review(Facts(Folded(), waitingPr: true), driver: null));
    }

    [Fact]
    public void ARowTheApproveHopCarries_IsBoarding_AndTheNextPassMovesIt()
    {
        Assert.Equal((TrainStates.Boarding, "runner:the next runner's pass"), Review(Facts(Folded(ReviewReasons.Clean), hop: HopKinds.Approve)));
    }

    [Fact]
    public void ABranchFailingAsTheTrunkDoes_IsHeldForTheTrunk_AndItsFixAndTheForgeMoveIt()
    {
        var judge = new ReviewWork.Judgement(WorkKinds.Conflicts, "waits", WaitsOn: [9]);

        Assert.Equal((TrainStates.HeldTrunk, "ticket:AAA-9,forge:the forge"), Review(Facts(judge), fixKey: "AAA-9"));
        Assert.Equal((TrainStates.HeldTrunk, "ticket:AAA-4,forge:the forge"), Review(Facts(judge, waitsOn: "AAA-4")));
        Assert.Equal((TrainStates.HeldTrunk, "forge:the forge"), Review(Facts(judge)));
    }

    [Fact]
    public void ConflictOrBuildWork_IsBeingFixed_ByARunner_AndBringingCurrentIsTheDrivers()
    {
        var work = new ReviewWork.Judgement(WorkKinds.Build, null, "its build failed");
        var current = new ReviewWork.Judgement(WorkKinds.Conflicts, "bring it current", BringCurrent: true);

        Assert.Equal((TrainStates.BeingFixed, "runner:a runner"), Review(Facts(work)));
        Assert.Equal((TrainStates.BeingFixed, "driver:the next time runner-1 looks"), Review(Facts(current)));
        Assert.Equal(
            (TrainStates.BeingFixed, "driver:runner-1 looks again every 20 seconds"), Review(Facts(current), interval: 20));
        Assert.Equal(
            (TrainStates.PullRequestWaiting, "driver:runner-1 looks again every 20 seconds"),
            Review(Facts(Folded(ReviewReasons.Unchecked), waitingPr: true), interval: 20));
        Assert.Equal((TrainStates.BeingFixed, "nobody:nobody"), Review(Facts(current), driver: null));
    }

    [Theory]
    [InlineData(ReviewReasons.Unchecked, "runner:a runner")]
    [InlineData(ReviewReasons.BuildUnread, "runner:a runner")]
    [InlineData(ReviewReasons.BuildRunning, "forge:the forge")]
    public void AWaitingBuild_IsWaitingOnChecks_AndTheReasonSaysWho(string reason, string movers)
    {
        Assert.Equal((TrainStates.WaitingOnChecks, movers), Review(Facts(Folded(reason))));
    }

    [Fact]
    public void ACleanRowNobodyApproved_NeedsApproval_AndAPersonMovesIt_UnlessItIsADeadEnd()
    {
        Assert.Equal((TrainStates.NeedsApproval, "person:an owner or approver"), Review(Facts(Folded(ReviewReasons.Clean, approver: true))));
        Assert.Equal(TrainStates.Blocked, Review(Facts(Folded(ReviewReasons.Clean, approver: true, deadEnd: true))).State);
        Assert.Equal(TrainStates.Blocked, Review(Facts(Folded(ReviewReasons.Clean))).State);
    }

    [Fact]
    public void ABlockedRow_IsMovedByAPerson_ByTheTicketsItWaitsOn_OrByNobody()
    {
        Assert.Equal((TrainStates.Blocked, "person:a person"), Review(Facts(Folded(), blockedKind: BlockedKinds.Person)));
        Assert.Equal((TrainStates.Blocked, "ticket:AAA-2,ticket:AAA-3"), Review(Facts(Folded(), blockedKind: BlockedKinds.Dependency, waitsOn: ["AAA-2", "AAA-3"])));
        Assert.Equal((TrainStates.Blocked, "nobody:nobody"), Review(Facts(Folded(), blockedKind: BlockedKinds.Other)));
    }

    [Fact]
    public void TheStateIsNeverReadFromASentence()
    {
        var one = Review(Facts(new ReviewWork.Judgement(WorkKinds.Conflicts, "it is waiting on checks", Reason: ReviewReasons.Clean, WaitsOnApprover: true)));
        var two = Review(Facts(new ReviewWork.Judgement(WorkKinds.Conflicts, "nothing at all", Reason: ReviewReasons.Clean, WaitsOnApprover: true)));

        Assert.Equal(one, two);
    }

    [Theory]
    [InlineData(WorkKinds.Pending, TrainStates.WaitingOnChecks, "forge:the forge")]
    [InlineData(WorkKinds.Hold, TrainStates.HeldTrunk, "ticket:AAA-9,forge:the forge")]
    [InlineData(WorkKinds.Land, TrainStates.Boarding, "driver:the next time runner-1 looks")]
    public void ALandingRow_ReadsTheLandingJudge(string kind, string state, string movers)
    {
        Assert.Equal(state, TrainsRead.LandingStateOf(kind));
        Assert.Equal(movers, Words(TrainsRead.LandingMoversOf(state, "runner-1", "AAA-9", null)));
    }

    [Fact]
    public void ALandingRowWithNoDriver_IsMovedByNobody()
    {
        Assert.Equal("nobody:nobody", Words(TrainsRead.LandingMoversOf(TrainStates.Boarding, null, null, null)));
    }

    [Fact]
    public void ALandingRowWithAKnownInterval_SaysHowOftenTheDriverLooks()
    {
        Assert.Equal(
            "driver:runner-1 looks again every 20 seconds",
            Words(TrainsRead.LandingMoversOf(TrainStates.Boarding, "runner-1", null, 20)));
    }

    [Fact]
    public void ALandingLamp_IsEmptyWithNothing_StandingWhereAClosableTicketHasNoDriver_AndWaitingOtherwise()
    {
        TrainRowDto Row(string state) => new(null, "LAB-5", "t", "story", "normal", null, [], null, state, "s", [], "c");

        Assert.Equal(TrainLamps.Empty, TrainsRead.LandingLampOf([], true));
        Assert.Equal(TrainLamps.Waiting, TrainsRead.LandingLampOf([Row(TrainStates.WaitingOnChecks)], false));
        Assert.Equal(TrainLamps.Waiting, TrainsRead.LandingLampOf([Row(TrainStates.Boarding)], true));
        Assert.Equal(TrainLamps.Standing, TrainsRead.LandingLampOf([Row(TrainStates.Boarding)], false));
        Assert.Equal("LAB-5 is on main. It is done when main's build passes.",
            TrainsRead.LandingNextOf("LAB", TrainLamps.Waiting, [Row(TrainStates.WaitingOnChecks)], "main"));
    }

    [Fact]
    public void HowATicketBoards_IsAPersonAndThePreApproval_AndACheckOnlyWhereTheProjectHasItOn_AndNothingOnATrunk()
    {
        Assert.Equal([TrainBoardings.Person, TrainBoardings.PreApproved],
            TrainsRead.BoardsOf(new EfHatchProject { Key = "AAA", Name = "a", CreatedAt = Now }));
        Assert.Equal([TrainBoardings.Person, TrainBoardings.PreApproved, TrainBoardings.Check],
            TrainsRead.BoardsOf(new EfHatchProject { Key = "AAA", Name = "a", CreatedAt = Now, CheckApprovesMerge = true }));
        Assert.Empty(TrainsRead.BoardsOf(new EfHatchProject { Key = "AAA", Name = "a", CreatedAt = Now, Landing = Landings.Trunk, CheckApprovesMerge = true }));
    }

    // ---- Tickets in review: the route ----

    [Fact]
    public async Task AProjectWithNothingInReview_IsStillListed_WithNoRowsAndACountOfZero()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Empty(train.Review);
        Assert.Equal(0, train.ReviewCount);
        Assert.Equal([TrainBoardings.Person, TrainBoardings.PreApproved], train.Boards);
    }

    [Fact]
    public async Task EveryReviewRow_IsListedBlockedOrNot_WithItsStateMoversAndTheQueuesSentence()
    {
        var rig = await NewAsync();
        await rig.LoopRunnerAsync(RunnerName());
        await rig.ProjectAsync("AAA", edit: null, (RemoteUrl, "main"));

        var unchecked_ = await rig.IssueAsync("AAA", 1, rig.ReviewId, rank: 1);

        var running = await rig.IssueAsync("AAA", 2, rig.ReviewId, rank: 2);
        await rig.MergeCheckAsync(running, MergeVerdicts.Clean);
        await rig.BuildCheckAsync(running, BuildVerdicts.Pending);

        var approval = await rig.IssueAsync("AAA", 3, rig.ReviewId, rank: 3);
        await rig.MergeCheckAsync(approval, MergeVerdicts.Clean);

        var boarding = await rig.IssueAsync("AAA", 4, rig.ReviewId, rank: 4, edit: i => i.PreApproval = PreApprovalLevels.PreApproved);
        await rig.MergeCheckAsync(boarding, MergeVerdicts.Clean);
        await rig.BuildCheckAsync(boarding, BuildVerdicts.Passed);

        var conflicted = await rig.IssueAsync("AAA", 5, rig.ReviewId, rank: 5);
        await rig.MergeCheckAsync(conflicted, MergeVerdicts.Conflicted);

        var writing = await rig.IssueAsync("AAA", 6, rig.ReviewId, rank: 6, pullRequest: null, edit: i => i.WaitingPrTitle = "a title");

        var noChecks = await rig.IssueAsync("AAA", 7, rig.ReviewId, rank: 7);
        await rig.MergeCheckAsync(noChecks, MergeVerdicts.Clean);
        await rig.BuildCheckAsync(noChecks, BuildVerdicts.None);

        var noCode = await rig.IssueAsync("AAA", 8, rig.ReviewId, rank: 8, edit: i => i.NoCode = "nothing to change");

        var train = Assert.Single((await rig.ReadAsync()).Trains);
        var rows = train.Review.ToDictionary(r => r.Key);

        Assert.Equal(8, train.ReviewCount);
        Assert.Equal(train.ReviewCount, train.Review.Count);
        Assert.Equal([TrainBoardings.Person, TrainBoardings.PreApproved], train.Boards);
        Assert.All(train.Review, r => Assert.Null(r.Place));
        Assert.All(train.Review, r => Assert.Null(r.Landed));

        string State(string key) => rows[key].State;

        Assert.Equal(TrainStates.WaitingOnChecks, State("AAA-1"));
        Assert.Equal("runner:a runner", Words(rows["AAA-1"].Next));
        Assert.Equal(TrainStates.WaitingOnChecks, State("AAA-2"));
        Assert.Equal("forge:the forge", Words(rows["AAA-2"].Next));
        Assert.Equal(TrainStates.NeedsApproval, State("AAA-3"));
        Assert.Equal("person:an owner or approver", Words(rows["AAA-3"].Next));
        Assert.Equal(TrainStates.Boarding, State("AAA-4"));
        Assert.Contains(TrainTags.PreApproved, rows["AAA-4"].Tags);
        Assert.Equal(TrainStates.BeingFixed, State("AAA-5"));
        Assert.Equal(TrainStates.PullRequestWaiting, State("AAA-6"));
        Assert.Null(rows["AAA-6"].PullRequestUrl);
        Assert.Equal(TrainStates.Blocked, State("AAA-7"));
        Assert.Equal("nobody:nobody", Words(rows["AAA-7"].Next));
        Assert.Equal(TrainStates.Blocked, State("AAA-8"));
        Assert.Equal("person:a person", Words(rows["AAA-8"].Next));

        // The queue lists the rows it lists; for every one it also gives a sentence for, the two are the same text.
        var queue = Value(await rig.Work().GetQueue(0, null, default)).ToDictionary(e => e.Issue.Key);
        var shared = train.Review.Where(r => queue.ContainsKey(r.Key) && (queue[r.Key].Blocked ?? queue[r.Key].ClearNote) is not null).ToList();
        Assert.True(shared.Count >= 5, $"only {shared.Count} review rows were also in the queue with a sentence");
        foreach (var row in shared) Assert.Equal(queue[row.Key].Blocked ?? queue[row.Key].ClearNote, row.Sentence);
        Assert.All(train.Review, r => Assert.NotEmpty(r.Sentence));

        Assert.NotNull(unchecked_);
        Assert.NotNull(conflicted);
        Assert.NotNull(writing);
        Assert.NotNull(noCode);
    }

    [Fact]
    public async Task ATaskRidingItsStoryInReview_Rides_AndTheStoryMovesIt()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA", p => p.OnePullRequest = true);
        var story = await rig.IssueAsync("AAA", 1, rig.ReviewId, rank: 1);
        await rig.IssueAsync("AAA", 2, rig.ReviewId, rank: 2, type: "task", pullRequest: null, edit: i => i.ParentId = story.Id);

        var ride = Assert.Single((await rig.ReadAsync()).Trains.Single().Review, r => r.Key == "AAA-2");

        Assert.Equal(TrainStates.Rides, ride.State);
        Assert.Equal("ticket:AAA-1", Words(ride.Next));
        Assert.Equal(Dispatch.RidesSentence("AAA-1"), ride.Sentence);
    }

    [Fact]
    public async Task TheReviewRows_AreInPriorityOrder_ThenColumnOrder()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("AAA");
        await rig.IssueAsync("AAA", 1, rig.ReviewId, rank: 1);
        await rig.IssueAsync("AAA", 2, rig.ReviewId, rank: 2, edit: i => i.Priority = PriorityLevels.Expedited);
        await rig.IssueAsync("AAA", 3, rig.ReviewId, rank: 3);
        await rig.IssueAsync("AAA", 4, rig.ReviewId, rank: 4, edit: i => i.Priority = PriorityLevels.Emergency);

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(["AAA-4", "AAA-2", "AAA-1", "AAA-3"], train.Review.Select(r => r.Key));
        Assert.Equal(["emergency", "expedited", "normal", "normal"], train.Review.Select(r => r.Priority));
    }

    [Fact]
    public async Task AReviewRowDoesNotMoveAMergeTrainsLamp_WhichSpeaksOfApprovedTicketsAlone()
    {
        var rig = await NewAsync();
        await rig.LoopRunnerAsync(RunnerName());
        await rig.ProjectAsync("AAA", edit: null, (RemoteUrl, "main"));

        var before = Assert.Single((await rig.ReadAsync()).Trains);
        await rig.IssueAsync("AAA", 1, rig.ReviewId);
        var after = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(TrainLamps.Empty, before.Lamp);
        Assert.Equal(TrainLamps.Empty, after.Lamp);
        Assert.Equal(before.Next, after.Next);
        Assert.Equal(1, after.ReviewCount);
    }

    [Fact]
    public async Task AProjectThatLandsOnItsTrunk_SaysWhereEachReviewRowLanded_AndWaitsWhileOneWaits()
    {
        var rig = await NewAsync();
        await rig.LoopRunnerAsync(RunnerName());
        await rig.ProjectAsync("LAB", p => p.Landing = Landings.Trunk, (RemoteUrl, "main"));

        Assert.Equal(TrainLamps.Empty, Assert.Single((await rig.ReadAsync()).Trains).Lamp);

        var landed = await rig.IssueAsync("LAB", 5, rig.ReviewId, pullRequest: null);
        await rig.LandingAsync(landed, containedBy: "c");
        await rig.TrunkBuildAsync(BuildVerdicts.Pending, "c");

        var train = Assert.Single((await rig.ReadAsync()).Trains);
        var row = Assert.Single(train.Review);

        Assert.Equal(TrainLamps.Waiting, train.Lamp);
        Assert.Equal("LAB-5 is on main. It is done when main's build passes.", train.Next);
        Assert.Equal(new string('c', 40), row.Landed);
        Assert.Equal(TrainStates.WaitingOnChecks, row.State);
        Assert.Equal("forge:the forge", Words(row.Next));
        Assert.Empty(train.Approved);
        Assert.Empty(train.Boards);
    }

    [Fact]
    public async Task AProjectThatLandsOnItsTrunk_IsStanding_WhereATicketWaitsForADriverAndNoneCanDrive()
    {
        var rig = await NewAsync();
        await rig.ProjectAsync("LAB", p => p.Landing = Landings.Trunk, (RemoteUrl, "main"));
        var landed = await rig.IssueAsync("LAB", 5, rig.ReviewId, pullRequest: null);
        await rig.LandingAsync(landed, containedBy: "c");
        await rig.TrunkBuildAsync(BuildVerdicts.Passed, "c");

        var train = Assert.Single((await rig.ReadAsync()).Trains);

        Assert.Equal(TrainLamps.Standing, train.Lamp);
        Assert.Equal(TrainStates.Boarding, Assert.Single(train.Review).State);
        Assert.Equal("nobody:nobody", Words(train.Review[0].Next));
    }

    [Fact]
    public async Task TheReviewRows_AreReadFromOneScan_WhetherTwoAreInReviewOrSix()
    {
        async Task<(int Scans, int Loads, int Trains, int Rows)> MeasureAsync(int rows)
        {
            var rig = await NewAsync();
            await rig.ProjectAsync("AAA", edit: null, (RemoteUrl, "main"));
            for (var n = 1; n <= rows; n++)
            {
                var issue = await rig.IssueAsync("AAA", n, rig.ReviewId, rank: n);
                await rig.MergeCheckAsync(issue, MergeVerdicts.Clean);
            }

            using var scope = ScanTally.Begin("GET /api/trains");
            var answer = await rig.ReadAsync();

            return (scope.Tally.Scans, scope.Tally.Loads, scope.Tally.ByCaller.GetValueOrDefault(ScanCaller.Trains.Name), answer.Trains.Single().ReviewCount);
        }

        var two = await MeasureAsync(2);
        var six = await MeasureAsync(6);

        Assert.Equal(2, two.Rows);
        Assert.Equal(6, six.Rows);
        Assert.Equal(1, two.Trains);
        Assert.Equal((two.Scans, two.Loads, two.Trains), (six.Scans, six.Loads, six.Trains));
    }
}
