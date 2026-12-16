using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What explains a row of <c>GET /api/trains</c>: the questions the board asked of it, the checks those answers rest on,
/// why it stands where it does, what happens to it next, and what has happened to it. Every function but
/// <see cref="EventsAsync"/> is pure, so a test says each one without a database; <see cref="TrainsRead"/> only calls them.
/// </summary>
/// <remarks>
/// <para>A question's status is read from the judge's own marks - <see cref="MergeWork.Judgement.Question"/> and
/// <see cref="MergeWork.Judgement.Asked"/> - never from the words of a sentence. A window a sentence names is read
/// from <see cref="MergeWork.ForgeCatchUpWindow"/> and <see cref="MergeWork.SettleWindow"/>, so the words cannot
/// drift from the rule.</para>
/// </remarks>
internal static class TrainsWhy
{
    /// <summary>How many of a row's newest events it carries.</summary>
    internal const int EventsPerRow = 5;

    /// <summary>The question ids the train adds after the merge judge's own, and the ones a review row adds of its own.</summary>
    internal const string Head = "head";
    internal const string DriverLive = "driver-live";
    internal const string DriverMerges = "driver-merges";
    internal const string Approval = "approval";
    internal const string RidesQuestion = "rides";
    internal const string PullRequestOpened = "pull-request-opened";

    /// <summary>Which judge a list of questions is the walk of, since an id such as <c>build-failed</c> means a different check in each.</summary>
    internal enum Walk { Merge, Review, Landing }

    /// <summary>
    /// The stored checks a row's answers rest on, and the trunks the board has read, so a check read against an older
    /// trunk says so.
    /// </summary>
    internal sealed record Checks(
        Walk Walk,
        IReadOnlyList<EfHatchMergeCheck> Merges,
        IReadOnlyList<EfHatchBuildCheck> Builds,
        IReadOnlyList<EfHatchLanding> Landings,
        IReadOnlyList<EfHatchTrunkBuild> TrunkBuilds,
        IReadOnlyList<TrainTrunkDto> Trunks)
    {
        /// <summary>The checks of a ticket the merge judge or the review judge reads, for the repositories the project still binds.</summary>
        internal static Checks Of(
            Walk walk, IReadOnlyList<EfHatchProjectRepository> bound,
            IReadOnlyList<EfHatchMergeCheck> merges, IReadOnlyList<EfHatchBuildCheck> builds, IReadOnlyList<TrainTrunkDto> trunks) =>
            new(walk, ReviewWork.Counted(bound, merges),
                bound.Count == 0 ? builds : builds.Where(b => bound.Any(r => r.Canonical == b.Canonical)).ToList(),
                [], [], trunks);

        /// <summary>The checks of a ticket in review whose project lands on its trunk.</summary>
        internal static Checks OfLanding(
            IReadOnlyList<EfHatchLanding> landings, IReadOnlyList<EfHatchTrunkBuild> trunkBuilds, IReadOnlyList<TrainTrunkDto> trunks) =>
            new(Walk.Landing, [], [], landings, trunkBuilds, trunks);

        internal static Checks None(Walk walk) => new(walk, [], [], [], [], []);
    }

    /// <summary>One question as the board words it: what it asks, what passing it says, and the check it rests on.</summary>
    internal sealed record Said(string Ask, string Passed, TrainFactsDto? Facts);

    // ---- Facts ----

    /// <summary>
    /// The question's words and the check it rests on, in one place. <see cref="Said.Facts"/> is null where the question
    /// rests on no stored check.
    /// </summary>
    internal static Said Facts(string question, Checks checks)
    {
        var forge = $"{MergeWork.ForgeCatchUpWindow.TotalMinutes:N0}";
        var settle = $"{MergeWork.SettleWindow.TotalMinutes:N0}";

        switch (checks.Walk, question)
        {
            case (Walk.Landing, LandingQuestions.LandingRecorded):
            case (Walk.Landing, LandingQuestions.SeenOnTrunk):
            {
                var landing = checks.Landings.OrderBy(l => l.Canonical, StringComparer.Ordinal).FirstOrDefault();
                var facts = landing is null
                    ? null
                    : new TrainFactsDto(landing.ContainedBy ?? landing.Sha, landing.Trunk, landing.RecordedBy, landing.CheckedAt ?? landing.RecordedAt, null, null, null);
                return question == LandingQuestions.LandingRecorded
                    ? new Said("Has a runner recorded where its work landed?", Of("Yes, its work is recorded on", facts?.Branch, facts?.Commit), facts)
                    : new Said("Has its work been seen on the trunk?", Of("Yes, it is on", facts?.Branch, facts?.Commit), facts);
            }

            case (Walk.Landing, LandingQuestions.BuildRead):
                return new Said("Has the board read the trunk's build?", "Yes, the board has read it.", TrunkBuildFacts(checks, null));

            case (Walk.Landing, LandingQuestions.BuildFailed):
                return new Said("Did the trunk's build fail?", "No, it did not.", TrunkBuildFacts(checks, BuildVerdicts.Failed));

            case (Walk.Landing, LandingQuestions.BuildFinished):
                return new Said(
                    $"Has the trunk's build finished? Checks that have not shown yet get {settle} minutes.",
                    "Yes, its checks have finished.", TrunkBuildFacts(checks, BuildVerdicts.Pending));

            case (Walk.Landing, LandingQuestions.BuildPassed):
                return new Said("Did the trunk's build pass?", "Yes, it passed.", TrunkBuildFacts(checks, null));

            case (_, MergeQuestions.PrOpen):
                return new Said("Is its pull request open?", "Yes, it is open and is not a draft.", null);

            case (_, ReviewQuestions.NoCode):
                return new Said("Does it declare that it has no code?", "No, it has code to merge.", null);

            case (_, MergeQuestions.Checked):
            {
                var facts = MergeFacts(checks, null);
                return new Said("Has a runner checked its branch against the trunk?", Of("Yes, a runner read", facts?.Branch, facts?.Commit), facts);
            }

            case (_, MergeQuestions.Conflict):
                return new Said("Does its branch conflict with the trunk?", "No, it merges cleanly.", MergeFacts(checks, MergeVerdicts.Conflicted));

            case (_, MergeQuestions.OneBranch):
                return new Said("Is one branch on origin named for it?", "Yes, there is one.", MergeFacts(checks, null));

            case (_, MergeQuestions.BuildFailed):
                return new Said("Did a build on its branch fail?", "No, none failed.", BuildFacts(checks, BuildVerdicts.Failed));

            case (_, MergeQuestions.ForgeCaughtUp):
                return new Said(
                    $"Has the forge caught up with its branch? It is given {forge} minutes.",
                    "Yes, its pull request names the branch's tip.", BuildFacts(checks, null));

            case (_, MergeQuestions.HoldsTrunk):
                return new Said("Does its branch hold the trunk's newest commit?", "Yes, it is current with the trunk.", MergeFacts(checks, null));

            case (_, MergeQuestions.BuildFinished):
                return new Said(
                    $"Has its build finished? Checks that have not shown yet get {settle} minutes.",
                    "Yes, its checks have finished.", BuildFacts(checks, BuildVerdicts.Pending));

            case (_, MergeQuestions.BuildPassed):
            {
                var facts = BuildFacts(checks, null);
                return new Said(
                    "Did its build pass?",
                    facts is null ? "Nothing failed, and no checks ran on it." : $"Yes, its build on {Short(facts.Commit)} passed.", facts);
            }

            case (_, MergeQuestions.ProtectedFile):
                return new Said("Does it change a playbook or a dependency file?", "No, it changes neither.", MergeFacts(checks, null));

            case (_, Head):
                return new Said("Is it the head of the train?", "Yes, it is the head.", null);

            case (_, DriverLive):
                return new Said("Is a runner live to drive the train?", "Yes, one is.", null);

            case (_, DriverMerges):
                return new Said("Will the driver merge it next?", "Yes, it will.", null);

            case (_, Approval):
                return new Said("Does it board the train by itself?", "", null);

            case (_, RidesQuestion):
                return new Said("Does it ride a story's pull request?", "", null);

            case (_, PullRequestOpened):
                return new Said("Is its pull request open?", "", null);

            default:
                return new Said(question.Replace('-', ' '), "Yes.", null);
        }
    }

    private static string Of(string lead, string? where, string? commit) =>
        commit is null ? $"{lead} the trunk." : where is null ? $"{lead} {Short(commit)}." : $"{lead} {where} at {Short(commit)}.";

    private static TrainFactsDto? MergeFacts(Checks checks, string? prefer)
    {
        var check = Pick(checks.Merges, prefer is null ? null : m => m.Verdict == prefer);
        if (check is null) return null;

        // Null where the board has not read the trunk this check was read against.
        var read = checks.Trunks.FirstOrDefault(t => t.Repository == check.Canonical && t.Trunk == check.Trunk && t.Sha is not null);
        bool? moved = read is null ? null : !string.Equals(read.Sha, check.TrunkSha, StringComparison.Ordinal);

        return new TrainFactsDto(check.BranchSha, check.Branch, check.Runner, check.CheckedAt, check.Trunk, check.TrunkSha, moved);
    }

    private static TrainFactsDto? BuildFacts(Checks checks, string? prefer)
    {
        var check = Pick(checks.Builds, prefer is null ? null : b => b.Verdict == prefer);
        return check is null ? null : new TrainFactsDto(check.Sha, check.Branch, check.Runner, check.CheckedAt, null, null, null);
    }

    private static TrainFactsDto? TrunkBuildFacts(Checks checks, string? prefer)
    {
        var check = Pick(checks.TrunkBuilds, prefer is null ? null : b => b.Verdict == prefer);
        return check is null ? null : new TrainFactsDto(check.Sha, check.Trunk, check.Runner, check.CheckedAt, null, null, null);
    }

    /// <summary>The row the question is about: the first the preference picks, else the first by repository.</summary>
    private static T? Pick<T>(IReadOnlyList<T> checks, Func<T, bool>? prefer) where T : class
    {
        var ordered = checks.OrderBy(c => c switch
        {
            EfHatchMergeCheck m => m.Canonical,
            EfHatchBuildCheck b => b.Canonical,
            EfHatchTrunkBuild t => t.Canonical,
            _ => "",
        }, StringComparer.Ordinal).ToList();

        return (prefer is null ? null : ordered.FirstOrDefault(prefer)) ?? ordered.FirstOrDefault();
    }

    // ---- Questions ----

    /// <summary>
    /// One question with its answer. An answered question reads what passing it says; a decided one reads
    /// <paramref name="decision"/>, the judge's own sentence; one not reached says it was never asked. Where the check
    /// was read against a trunk that has since moved, the answer says so.
    /// </summary>
    internal static TrainQuestionDto Question(string id, string status, string? decision, Checks checks)
    {
        var said = Facts(id, checks);
        var answer = status switch
        {
            TrainQuestionStatuses.Answered => said.Passed,
            TrainQuestionStatuses.Decided => Sentence(decision) is { Length: > 0 } s ? s : said.Passed,
            _ => "Not asked: an earlier question decided the row.",
        };

        if (status != TrainQuestionStatuses.NotReached && said.Facts is { TrunkMoved: true } f)
        {
            var short_ = Short(f.TrunkCommit);
            var source = checks.Merges.FirstOrDefault(m =>
                m.Trunk == f.Trunk && m.TrunkSha == f.TrunkCommit && m.BranchSha == f.Commit && m.CheckedAt == f.At);
            var now = Short(checks.Trunks.FirstOrDefault(t => t.Repository == source?.Canonical && t.Trunk == f.Trunk)?.Sha);
            answer += $" It was read against {f.Trunk} at {short_}; {f.Trunk} is now at {now}.";
        }

        return new TrainQuestionDto(id, said.Ask, status, answer, said.Facts);
    }

    /// <summary>
    /// The thirteen questions of a row in the merge train, in the order the board asks them: the merge judge's ten (without
    /// <see cref="MergeQuestions.HoldsTrunk"/> where the project does not update before merging), then whether the row
    /// is the head, whether a driver is live, and whether the driver merges it.
    /// </summary>
    /// <param name="driver">The elected driver's name, or null where there is none.</param>
    internal static IReadOnlyList<TrainQuestionDto> ApprovedQuestionsOf(
        MergeWork.Judgement judged, Dispatch.TrainSlot slot, string? driver, bool updateBeforeMerge, Checks checks)
    {
        var judges = MergeQuestions.Order.Where(q => updateBeforeMerge || q != MergeQuestions.HoldsTrunk).ToList();
        string[] chain = [Head, DriverLive, DriverMerges];

        // A Ready row passed all ten; the first of the three that fails is where it stands.
        var decided = judged.Question.Length > 0
            ? judged.Question
            : !slot.IsHead ? Head
            : driver is null ? DriverLive
            : DriverMerges;
        var reached = judged.Question.Length == 0;

        var questions = new List<TrainQuestionDto>();
        foreach (var id in judges)
        {
            var status = id == decided ? TrainQuestionStatuses.Decided
                : judged.Asked?.Contains(id) == true ? TrainQuestionStatuses.Answered
                : TrainQuestionStatuses.NotReached;
            questions.Add(Question(id, status, status == TrainQuestionStatuses.Decided ? judged.Sentence : null, checks));
        }

        foreach (var id in chain)
        {
            var status = !reached ? TrainQuestionStatuses.NotReached
                : id == decided ? TrainQuestionStatuses.Decided
                : Array.IndexOf(chain, id) < Array.IndexOf(chain, decided) ? TrainQuestionStatuses.Answered
                : TrainQuestionStatuses.NotReached;

            var words = id switch
            {
                Head => $"No, it waits behind {slot.HeadKey}.",
                DriverLive => "No, no live runner can drive this train.",
                _ => $"{driver} merges it the next time it drives the train.",
            };
            var passed = id == DriverLive ? $"Yes, {driver} is." : null;

            var question = Question(id, status, status == TrainQuestionStatuses.Decided ? words : null, checks);
            questions.Add(passed is not null && status == TrainQuestionStatuses.Answered ? question with { Answer = passed } : question);
        }

        return questions;
    }

    /// <summary>
    /// The questions of a ticket in review, from its state and the marks the review judge left.
    /// </summary>
    /// <param name="sentence">The row's own sentence, which says what the scan or a hop did to it.</param>
    /// <param name="carried">Whether the scan blocks the row or a hop carries it, so the row's own sentence answers the last question.</param>
    internal static IReadOnlyList<TrainQuestionDto> ReviewQuestionsOf(
        TrainsRead.ReviewFacts facts, string state, string sentence, bool carried, Checks checks)
    {
        if (state == TrainStates.Rides)
            return [Question(RidesQuestion, TrainQuestionStatuses.Decided, sentence, checks)];

        if (state == TrainStates.PullRequestWaiting)
            return [Question(PullRequestOpened, TrainQuestionStatuses.Decided, sentence, checks)];

        var judge = facts.Judge;
        var clean = judge.Reason == ReviewReasons.Clean;
        var questions = new List<TrainQuestionDto>();

        foreach (var id in ReviewQuestions.Order)
        {
            // Where the row is clean the judge names build-passed as the place it returned from, and the row passed it.
            var status = clean && id == judge.Question ? TrainQuestionStatuses.Answered
                : id == judge.Question ? TrainQuestionStatuses.Decided
                : judge.Asked?.Contains(id) == true ? TrainQuestionStatuses.Answered
                : TrainQuestionStatuses.NotReached;
            questions.Add(Question(id, status, status == TrainQuestionStatuses.Decided ? judge.Fold ?? judge.Work : null, checks));
        }

        if (clean)
        {
            var words = carried ? sentence
                : judge.WaitsOnApprover ? "It needs an owner or approver to approve it."
                : "Nothing holds it, so the board boards it by itself.";
            // Where the scan or a hop carries the row, the row's own sentence is the answer, word for word.
            var approval = Question(Approval, TrainQuestionStatuses.Decided, words, checks);
            questions.Add(carried ? approval with { Answer = sentence } : approval);
        }

        return questions;
    }

    /// <summary>The questions of a ticket in review whose project lands on its trunk, from the landing judge's marks.</summary>
    internal static IReadOnlyList<TrainQuestionDto> LandingQuestionsOf(MergeWork.Judgement judged, Checks checks) =>
        LandingQuestions.Order.Select(id =>
        {
            var status = id == judged.Question ? TrainQuestionStatuses.Decided
                : judged.Asked?.Contains(id) == true ? TrainQuestionStatuses.Answered
                : TrainQuestionStatuses.NotReached;
            return Question(id, status, status == TrainQuestionStatuses.Decided ? judged.Sentence : null, checks);
        }).ToList();

    // ---- Why ----

    /// <summary>What a row compares itself with: the row directly ahead of it.</summary>
    internal sealed record Ahead(string Key, int Level, bool FixesTrunk);

    /// <summary>What a row is compared with from the other side: the row directly behind it.</summary>
    internal sealed record Behind(string Key, int Level, bool FixesTrunk);

    /// <summary>
    /// Where a row stands and why. The lists are in the order the train takes: priority, then the ticket that fixes the
    /// trunk, then the column's own rank. The sentence names the first of the three that puts the row behind the one
    /// ahead of it.
    /// </summary>
    /// <param name="behind">The row directly behind it, or null for the last.</param>
    /// <param name="rank">Its 1-based rank among the rows of its own priority in the same list.</param>
    /// <param name="column">"Approved" or "review": the list the row is in.</param>
    /// <param name="trunk">The name of the trunk.</param>
    /// <param name="trunkBuild">One of <see cref="TrainBuilds"/>.</param>
    internal static TrainWhyDto WhyOf(
        int position, int level, string? fromKey, bool fixesTrunk, Ahead? ahead,
        Behind? behind, int rank, string column, string trunk, string trunkBuild)
    {
        string sentence;
        if (ahead is null) sentence = "Nothing is ahead of it.";
        else if (ahead.Level != level)
            sentence = $"{ahead.Key} is ahead of it because {ahead.Key} is {PriorityLevels.Name(ahead.Level)}."
                + (ahead.FixesTrunk == fixesTrunk ? " Nothing else is." : "");
        else if (ahead.FixesTrunk != fixesTrunk)
            sentence = $"{ahead.Key} is ahead of it because {ahead.Key} fixes the failing trunk. Nothing else is.";
        else
            sentence = $"{ahead.Key} is ahead of it because it comes first in the column.";

        return new TrainWhyDto(
            position, PriorityLevels.Name(level), fromKey, fixesTrunk, sentence,
            FactsOf(level, fromKey, fixesTrunk, ahead, behind, rank, column, trunk, trunkBuild));
    }

    /// <summary>The three facts the lists are sorted by, in the order they are applied, each with what it came to.</summary>
    private static IReadOnlyList<TrainWhyFactDto> FactsOf(
        int level, string? fromKey, bool fixesTrunk, Ahead? ahead, Behind? behind, int rank, string column,
        string trunk, string trunkBuild)
    {
        var name = PriorityLevels.Name(level);
        var priorityEffect = ahead is null ? "nothing is ahead"
            : ahead.Level > level ? $"after {PriorityLevels.Name(ahead.Level)}"
            : "no effect";

        var sharesPriority = ahead is not null && ahead.Level == level;
        var fixEffect = sharesPriority && ahead!.FixesTrunk && !fixesTrunk ? "after the fix"
            : fixesTrunk ? "ahead of the rest of its priority"
            : "no effect";

        var rankEffect = ahead is not null && ahead.Level == level && ahead.FixesTrunk == fixesTrunk ? $"after {ahead.Key}"
            : behind is not null && behind.Level == level && behind.FixesTrunk == fixesTrunk ? $"ahead of {behind.Key}"
            : "no effect";

        return
        [
            new("Priority", $"{name}, {(fromKey is null ? "its own" : $"from {fromKey}")}", priorityEffect),
            new("Fixes a failing trunk",
                fixesTrunk ? "yes, it is named as the fix" : $"no, and {trunk} is {BuildWord(trunkBuild)}", fixEffect),
            new($"Rank in {column}", $"{Ordinal(rank)} of the {name} tickets", rankEffect),
        ];
    }

    /// <summary>The same words as <c>buildWord</c> in the web client's trains library.</summary>
    internal static string BuildWord(string build) => build switch
    {
        TrainBuilds.Passes => "passing",
        TrainBuilds.Fails => "failing",
        TrainBuilds.Runs => "running",
        _ => "not known",
    };

    internal static string Ordinal(int n)
    {
        var tail = n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{n}{tail}";
    }

    // ---- Steps ----

    /// <summary>
    /// What happens to a row in the merge train from now until it merges, in order. Every step has an actor.
    /// </summary>
    /// <param name="driver">The elected driver's name, or null where there is none.</param>
    /// <param name="headKey">The ticket at the head of the train.</param>
    /// <param name="fixKey">The ticket a failing trunk names as its fix.</param>
    internal static IReadOnlyList<TrainStepDto> StepsOf(
        string state, string reason, Dispatch.TrainSlot slot, string? driver, string? headKey, string? fixKey)
    {
        var merges = driver is null
            ? new TrainStepDto(Nobody, "a runner has to be live to drive the train, and none is")
            : new TrainStepDto(DriverOf(driver), $"{driver} merges it");

        switch (state)
        {
            case TrainStates.Ready:
                return [merges];

            case TrainStates.BringingCurrent:
                return
                [
                    new TrainStepDto(driver is null ? Nobody : DriverOf(driver), "the driver brings its branch current with the trunk"),
                    new TrainStepDto(Forge, "the forge builds the new branch"),
                    merges,
                ];

            case TrainStates.WaitingOnChecks:
                return
                [
                    reason is MergeReasons.Unchecked or MergeReasons.BuildUnread
                        ? new TrainStepDto(Runner, "a runner reads its checks")
                        : new TrainStepDto(Forge, "its build finishes; the forge decides when"),
                    merges,
                ];

            case TrainStates.InLine:
                return InLine(driver, headKey);

            case TrainStates.HeldPerson:
                return [new TrainStepDto(Person, "a person merges it on the forge")];

            case TrainStates.HeldTrunk:
                return fixKey is null
                    ? [new TrainStepDto(Forge, "the trunk's build passes again")]
                    : [new TrainStepDto(TicketOf(fixKey), $"{fixKey} fixes the trunk"), new TrainStepDto(Forge, "the trunk's build passes again")];

            case TrainStates.GoingBack:
                return [new TrainStepDto(Runner, "a runner fixes it in review"), new TrainStepDto(NextPass, "the board's next pass carries it back to the train")];
        }

        return [];
    }

    /// <summary>
    /// What happens to a ticket in review until it merges: its own mover, the board carrying it to the train, then the
    /// train's own steps.
    /// </summary>
    internal static IReadOnlyList<TrainStepDto> ReviewStepsOf(
        string state, IReadOnlyList<TrainMoverDto> movers, string? driver, string? headKey, string? fixKey)
    {
        var mover = movers.Count > 0 ? movers[0] : Nobody;

        if (state == TrainStates.Rides) return [new TrainStepDto(mover, $"{mover.Words}'s pull request merges")];

        var steps = new List<TrainStepDto>();
        switch (state)
        {
            case TrainStates.PullRequestWaiting: steps.Add(new TrainStepDto(mover, "opens its pull request")); break;
            case TrainStates.HeldTrunk:
                steps.Add(new TrainStepDto(movers.Count > 1 ? mover : Forge, movers.Count > 1 ? $"{mover.Words} fixes the trunk" : "the trunk's build passes again"));
                if (movers.Count > 1) steps.Add(new TrainStepDto(Forge, "the trunk's build passes again"));
                break;
            case TrainStates.BeingFixed: steps.Add(new TrainStepDto(mover, "fixes its branch")); break;
            case TrainStates.WaitingOnChecks: steps.Add(new TrainStepDto(mover, "finishes its checks")); break;
            case TrainStates.NeedsApproval: steps.Add(new TrainStepDto(mover, "approves it")); break;
            case TrainStates.Blocked: steps.Add(new TrainStepDto(mover, "clears what holds it")); break;
        }

        steps.Add(new TrainStepDto(NextPass, "boards the train"));
        steps.AddRange(headKey is null
            ? [driver is null ? new TrainStepDto(Nobody, "a runner has to be live to drive the train, and none is") : new TrainStepDto(DriverOf(driver), $"{driver} merges it")]
            : InLine(driver, headKey));
        return steps;
    }

    /// <summary>What happens to a ticket that landed on its trunk, or is about to, until it closes.</summary>
    internal static IReadOnlyList<TrainStepDto> LandingStepsOf(
        string state, IReadOnlyList<TrainMoverDto> movers, string? driver)
    {
        var closes = driver is null
            ? new TrainStepDto(Nobody, "a runner has to be live to close it, and none is")
            : new TrainStepDto(DriverOf(driver), $"{driver} closes it");

        return state switch
        {
            TrainStates.HeldTrunk when movers.Count > 1 =>
                [new TrainStepDto(movers[0], $"{movers[0].Words} fixes the trunk"), new TrainStepDto(Forge, "the trunk's build passes again"), closes],
            TrainStates.HeldTrunk => [new TrainStepDto(Forge, "the trunk's build passes again"), closes],
            TrainStates.WaitingOnChecks => [new TrainStepDto(Forge, "the trunk's build finishes"), closes],
            _ => [closes],
        };
    }

    private static IReadOnlyList<TrainStepDto> InLine(string? driver, string? headKey)
    {
        var who = driver is null ? Nobody : DriverOf(driver);
        var name = driver ?? "the driver";
        var head = headKey ?? "the head";

        return
        [
            new TrainStepDto(Forge, $"{head}'s build finishes; the forge decides when"),
            new TrainStepDto(who, $"{name} merges {head}"),
            new TrainStepDto(Runner, "a runner checks it against the new trunk"),
            new TrainStepDto(who, $"{name} merges it"),
        ];
    }

    private static TrainMoverDto DriverOf(string name) => new(TrainMovers.Driver, name);
    private static TrainMoverDto TicketOf(string key) => new(TrainMovers.Ticket, key);
    private static TrainMoverDto Forge => new(TrainMovers.Forge, "the forge");
    private static TrainMoverDto Nobody => new(TrainMovers.Nobody, "nobody");
    private static TrainMoverDto Person => new(TrainMovers.Person, "a person");
    private static TrainMoverDto Runner => new(TrainMovers.Runner, "a runner");
    private static TrainMoverDto NextPass => new(TrainMovers.Runner, "the next runner's pass");

    // ---- Events ----

    /// <summary>
    /// What happened, in words, for one event. A status change reads its two columns, and says where it was express or
    /// approved in advance; any other kind reads its own name.
    /// </summary>
    internal static string EventSentence(string kind, string? payload)
    {
        switch (kind)
        {
            case EfHatchIssueEvent.StatusChanged:
                if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) break;

                var from = Text(json, "from");
                var to = Text(json, "to");
                if (to is null) break;

                var sentence = from is null ? $"→ {to}" : $"{from} → {to}";
                if (Flag(json, "express")) sentence += ", express";
                if (Flag(json, "preapproved")) sentence += ", approved in advance";
                return sentence;

            case EfHatchIssueEvent.BroughtCurrent:
                return "brought its branch current";

            case EfHatchIssueEvent.TrainRestarted:
                return "restarted the train";
        }

        return kind.Replace('_', ' ');
    }

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>
    /// The newest <see cref="EventsPerRow"/> events of every ticket in <paramref name="ids"/>, in one query, newest first.
    /// </summary>
    internal static async Task<Dictionary<long, List<TrainEventDto>>> EventsAsync(
        HatchContext db, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];

        var found = await db.Issues.AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .SelectMany(i => i.Events.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(EventsPerRow))
            .ToListAsync(ct);

        return found
            .GroupBy(e => e.IssueId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                    .Select(e => new TrainEventDto(e.Kind, e.Actor, e.At, EventSentence(e.Kind, e.Payload))).ToList());
    }

    // ---- Words ----

    /// <summary>A judge's fragment as a sentence: its first letter up, a full stop at its end.</summary>
    private static string Sentence(string? words)
    {
        if (string.IsNullOrWhiteSpace(words)) return "";
        var s = words.Trim();
        s = char.ToUpperInvariant(s[0]) + s[1..];
        return s.EndsWith('.') ? s : s + ".";
    }

    private static string Short(string? sha) => sha is null ? "" : sha.Length > 7 ? sha[..7] : sha;
}
