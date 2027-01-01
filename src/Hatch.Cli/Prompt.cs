using System.Globalization;
using System.Text;

namespace Hatch.Cli;

/// <summary>
/// The whole instruction handed to a spawned session: the playbook first,
/// because it says what kind of job this is, then the ticket it is a job about.
/// </summary>
/// <remarks>
/// Composed here rather than stored whole in the database so that a playbook
/// stays a method - one row that reads sensibly for every ticket it will ever
/// be applied to.
/// </remarks>
public static class Prompt
{
    public static string Compose(
        WorkDto work,
        IReadOnlyList<Checkouts.RepositoryLine>? repositories = null,
        IReadOnlyList<BranchEntry>? branches = null,
        Rechecked? conflict = null,
        BuildFound? build = null,
        IReadOnlyList<RepoSince>? since = null,
        CommitSigning? signing = null)
    {
        var issue = work.Issue;
        var key = issue.Key;
        var to = work.ToStatus?.Name ?? "?";

        // A conflict dispatch starts and ends in one column, so an arrow to it
        // would read "In Review -> In Review". Its trunk is the fresh verdict's
        // where the runner took one, and the board's where it did not.
        var isConflict = work.Kind == WorkKinds.Conflicts;
        var isBuild = work.Kind == WorkKinds.Build;
        var trunk = conflict?.Trunk ?? Conflicts.Trunk(issue);
        var lines = new List<string>
        {
            work.Playbook?.Prompt ?? "",
            "",
            "---",
            "",
            "## The ticket",
            "",
            $"{key}  [{issue.Type}]  {issue.Title}",
            isConflict ? $"moving:   {work.FromStatus.Name} (resolving conflicts with {trunk})"
            : isBuild ? $"moving:   {work.FromStatus.Name} (fixing its failing build)"
            : $"moving:   {work.FromStatus.Name} -> {to}",
        };

        if (issue.ParentKey is { Length: > 0 }) lines.Add($"parent:   {issue.ParentKey}");
        if (work.Playbook is { } row && PickLine(work, row.Model, row.Effort) is { } picks) lines.Add($"picks:    {picks}");
        if (issue.ReadyAt is { Length: > 0 }) lines.Add($"ready:    {issue.ReadyAt}");
        if (issue.DueAt is { Length: > 0 }) lines.Add($"due:      {issue.DueAt}");

        lines.Add("");
        var briefIsSpecification = Briefs.HasSpecification(issue);
        if (briefIsSpecification)
        {
            lines.Add(SpecificationIs(issue.SpecificationWrittenByKind));
            lines.Add($"The person's own description is on the ticket too; `hatch show {key}` prints both.");
            lines.Add("");
        }
        lines.Add(Briefs.Text(issue).Length > 0
            ? Briefs.Text(issue)
            : "_No brief. That is itself worth noting on the ticket._");
        lines.Add("");

        // Straight after the brief, which may still ask for what left.
        if (work.SplitOff is { Count: > 0 } splits) lines.AddRange(WhatWasSplitOff(splits));

        if (work.Ambition is { Principles.Count: > 0 } ambition) lines.AddRange(Principles(ambition));

        if (work.SinceBreakdown?.DescriptionWas is { } descriptionWas
            && TextChange.Compare(descriptionWas, issue.Description) is { } descriptionChange)
            lines.AddRange(DescriptionChanged(descriptionChange, key));

        if (work.SinceBreakdown?.SpecificationWas is { } specificationWas
            && TextChange.Compare(specificationWas, issue.Specification) is { } specificationChange)
            lines.AddRange(SpecificationEdited(specificationChange, key));

        if (work.Answering is { } answering) lines.AddRange(QuestionToAnswer(answering, work.IssueUrl, key));
        if (work.Changing is { } changing) lines.AddRange(ChangeToWorkOut(changing, work.IssueUrl, key));
        if (work.Shaping is { } shaping) lines.AddRange(WhatYouWereGiven(shaping));
        if (work.Files is { Count: > 0 } files) lines.AddRange(TheFilesTheTicketLinks(files, key));
        if (work.ChatOrigin is { } chatOrigin) lines.AddRange(ChatOrigin(chatOrigin));
        if (work.Climb is { } climb) lines.AddRange(ClimbLevel(climb, issue));

        if (work.NextBriefLimit is { } limit)
        {
            lines.Add("## How long the brief may be");
            lines.Add("");
            lines.Add($"The next increment reads a brief of at most {limit.ToString("N0", CultureInfo.InvariantCulture)} characters; this one is {Briefs.Length(issue).ToString("N0", CultureInfo.InvariantCulture)}.");
            lines.Add("The board sends a longer brief back for another analysis session, so write");
            lines.Add($"the brief under that - and where the plan will not fit, cut it into child {ChildNoun(issue.Type)}");
            lines.Add("that each do.");
            lines.Add("");
        }

        if (repositories is { Count: > 0 })
        {
            lines.Add("## Repositories");
            lines.Add("");
            lines.AddRange(repositories.Select(r => r.Path is { } path
                ? $"{path}  {r.Remote}{(r.Primary ? "  (primary)" : "")}"
                : $"{r.Remote}  (no checkout here)"));
            lines.Add("");
        }

        // After the repositories, which it refers to, and before the branch,
        // which says what state the tree is in and does not repeat this.
        if (isConflict) lines.AddRange(Conflict(Conflicts.Facts(work, conflict), trunk));
        if (isBuild) lines.AddRange(FailingBuilds(Builds.Facts(work, build)));
        // A marked issue on the design row is designed on the ticket: the design
        // is a Specification or an attachment, never a commit.
        var designs = work.Playbook?.Designs == true;
        // A ticket a person marked to be split is split, or declined, on the ticket: nothing for it to commit.
        var splitting = work.Kind == WorkKinds.Split;
        var deniesGitWrites = DeniesGitWrites(work.Playbook?.DeniedTools) || work.Kind == WorkKinds.Answer
            || work.Changing is not null || designs || splitting;
        var writesCode = WritesCode(work, deniesGitWrites);
        if (work.TrunkOutages?.Where(o => o.IsThisIssue).ToList() is { Count: > 0 } fixes) lines.AddRange(TrunkFix(fixes));
        // After the section for the ticket that fixes the trunk, which it does not
        // repeat, and before the last check, so it is read ahead of "Reaching Hatch".
        if (writesCode && work.TrunkOutages?.Where(o => !o.IsThisIssue).ToList() is { Count: > 0 } failing)
            lines.AddRange(TrunkFailing(failing));
        if (work.LastCheckFindings is { Length: > 0 } findings) lines.AddRange(LastCheck(findings));

        var sharedStory = Branches.IsShared(work) ? work.BranchKey : null;
        if (branches is { Count: > 0 }) lines.AddRange(Branch(branches, sharedStory, deniesGitWrites, signing));

        // After the branch, which says where the work goes, and before the
        // children: a brief can go stale while it waits, and this is what
        // happened to the files it names in the meantime.
        if (since is { Count: > 0 }) lines.AddRange(Since(since));
        if (splitting) lines.AddRange(SplitThis(work));
        // Then what the commits cannot show: the board's own account of the pause.
        if (work.WhileParked is { } parked) lines.AddRange(WhileParked(parked, writesCode && !BeforeImplementation(work)));

        if (work.Children.Count > 0)
        {
            lines.Add("## Its children");
            lines.Add("");
            lines.AddRange(work.Children.Select(c =>
            {
                var column = work.Statuses?.FirstOrDefault(s => s.Id == c.StatusId)?.Name ?? c.StatusId.ToString();
                return $"- {c.Key}  [{c.Type}]  {c.Title}  ({column})";
            }));
            lines.Add("");
        }

        // A ticket one or more increments in a row have already spent money on
        // and left where it was. Said before the decisions, which are the
        // newer and more specific of the two: this is the older, more general
        // context a session should read first.
        if (work.LetGo > 0)
        {
            lines.Add("## This ticket was let go");
            lines.Add("");
            lines.Add($"The last {work.LetGo} increment(s) on this ticket ended without moving it, and were");
            lines.Add("let go rather than flagged. The comments on the ticket say why, and what each one");
            lines.Add("left behind - read them, and continue that work rather than starting over.");
            lines.Add("");
        }

        // A ticket a person marked themselves, rather than an increment
        // spending itself with nothing to show - handed over directly, in
        // place of a question and an answer nobody typed in the comment
        // thread.
        if (issue.StalledWhy is { Length: > 0 } stalledWhy)
        {
            lines.Add("## This ticket stalled");
            lines.Add("");
            lines.Add(stalledWhy);
            lines.Add("");
            lines.Add(work.LetGo > 1
                ? $"It has stalled {work.LetGo} times in a row."
                : "The loop folded it rather than redispatching blindly, and is handing it back now.");
            lines.Add("");
        }

        // The newer and more specific of the three server-side "why you're
        // here" facts - said after LetGo and StalledWhy, and before the
        // decisions, which are newer still.
        if (work.SentBack is { } sentBack)
        {
            lines.Add("## This ticket was sent back");
            lines.Add("");
            lines.Add($"Its brief was {sentBack.Length} characters, over the {sentBack.Limit} a move");
            lines.Add("here is spawned on, and it was sent back rather than analysed.");
            lines.Add(sentBack.CanTakeChildren
                ? $"Cut it into child {ChildNoun(issue.Type)}, each under the limit, rather than trimming it in place."
                : $"A {issue.Type} takes no children, so write the Specification as the slice it keeps");
            if (!sentBack.CanTakeChildren) lines.Add("and file the excess as new sibling tasks under the same parent.");
            if (!sentBack.CanTakeChildren) lines.Add("The limit measures the Specification where there is one, so a short one brings it under; leave the description alone.");
            lines.Add("");
        }

        // Decisions that were asked for and given, on this ticket, before now.
        // Carried into the prompt rather than left for the agent to find in the
        // comment thread, because the one thing a session must not do is reopen
        // a question somebody has already answered.
        var answered = work.Questions.Where(q => q.Answers.Count > 0).ToList();
        if (answered.Count > 0)
        {
            lines.Add("## Decisions already made");
            lines.Add("");
            lines.Add("These were asked on this ticket and answered. They are settled: build on");
            lines.Add("them, and do not ask again.");
            lines.Add("");

            for (var i = 0; i < answered.Count; i++)
            {
                if (i > 0)
                {
                    lines.Add("");
                    lines.Add("---");
                    lines.Add("");
                }

                lines.Add($"**Asked ({answered[i].AskedBy}):** {answered[i].Body}");

                foreach (var answer in answered[i].Answers)
                {
                    lines.Add("");
                    lines.Add($"**Answered ({answer.Author}):** {answer.Body}");
                }
            }

            lines.Add("");
        }

        // Open questions the session may build past, from this ticket and the
        // ones above it. The recommendation is the decision until a person
        // answers, or the option the board settled on where the recommendation
        // needed a person, so the session builds on it and neither answers nor asks.
        if (work.BuildPast is { Count: > 0 } past)
        {
            lines.Add("## Open questions you may build past");
            lines.Add("");
            lines.Add("These are open, on this ticket or above it, and a person has not answered them");
            lines.Add("yet. Each carries a recommended option.");
            lines.Add("");

            for (var i = 0; i < past.Count; i++)
            {
                if (i > 0)
                {
                    lines.Add("");
                    lines.Add("---");
                    lines.Add("");
                }

                var recommended = past[i].Options?.FirstOrDefault(o => o.Recommended);
                lines.Add($"**Asked ({past[i].AskedBy}) on {past[i].IssueKey}:** {past[i].Body}");
                lines.Add("");
                lines.Add(recommended?.Detail is { Length: > 0 } detail
                    ? $"**Recommended:** {recommended.Label} - {detail}"
                    : $"**Recommended:** {recommended?.Label}");
                lines.Add("");

                // Where the board went ahead on another option, that is the one to build on.
                var settledOn = past[i].SettledOn;
                if (settledOn is null || settledOn == recommended?.Label)
                {
                    lines.Add($"**Level:** {past[i].Level}. Build on the recommendation. {AfterBuilding(past[i].Level)}");
                    continue;
                }

                var taken = past[i].Options?.FirstOrDefault(o => o.Label == settledOn);
                lines.Add(taken?.Detail is { Length: > 0 } takenDetail
                    ? $"**Going ahead on:** {settledOn} - {takenDetail}"
                    : $"**Going ahead on:** {settledOn}");
                lines.Add("");
                lines.Add($"**Level:** {past[i].Level}. Build on \"{settledOn}\". The recommendation needed a person, and nobody was there. {AfterBuilding(past[i].Level)}");
            }

            lines.Add("");
            lines.Add("Never answer one of these, and never ask it again.");
            lines.Add("");
        }

        // What was said to the agent on this ticket while nobody was working
        // it. A message sent mid-run reaches that run by its hooks; one that
        // nothing read is carried here instead, so it is neither lost nor
        // delivered twice - the runner marks exactly these read as it spawns.
        if (work.Messages is { Count: > 0 } said)
        {
            lines.Add("## Said to you since the last session");
            lines.Add("");

            for (var i = 0; i < said.Count; i++)
            {
                if (i > 0)
                {
                    lines.Add("");
                    lines.Add("---");
                    lines.Add("");
                }

                lines.Add(Message(key, said[i], whileWorking: false));
            }

            lines.Add("");
        }

        // An epic moving into review with every story finished: the capabilities it
        // serves, each for a verdict.
        if (work.Serving is { Count: > 0 } serving)
            lines.AddRange(CapabilitiesToJudge(serving));

        // Failures confirmed on the trunk before any change, so a session does
        // not spend its budget diagnosing one again.
        if (work.KnownFailures is { Count: > 0 } knownFailures)
            lines.AddRange(KnownFailures(knownFailures, issue.ProjectKey));

        var trunkLanding = work.Landing == Landings.Trunk;

        lines.AddRange(Tail(
            key, to, work.IssueUrl, repositories, issue.PreApproval, sharedStory,
            sharesPullRequest: issue.Type is "story" or "bug" && issue.OnePr,
            isCheck: work.Playbook?.IsCheck == true, failStatus: work.FailStatusName,
            trunkLanding: trunkLanding,
            asksReleaseNote: work.AsksReleaseNote, issueType: issue.Type, releaseNoteFor: work.ReleaseNoteFor,
            startsHere: BoundForImplementation(work) && !splitting, deniesGitWrites: deniesGitWrites,
            offersNoCode: work.OffersNoCode ?? true,
            buildsPast: work.BuildPast is { Count: > 0 },
            staysPut: issue.Type == "ambition" && work.FromStatus.Id == work.ToStatus?.Id && work.Answering is null
                && work.Changing is null,
            answering: work.Answering, changing: work.Changing, shaping: work.Shaping is not null,
            designs: designs, splitting: splitting,
            readmeAt: branches?.Where(b => b.TrunkLanding && b.AsksReadme).Select(b => b.Path).ToList(),
            briefIsSpecification: briefIsSpecification, projectKey: issue.ProjectKey,
            titleLevel: issue.TitleLevel, titleStandIn: issue.TitleStandIn == true,
            writesCode: writesCode, keysPickModels: work.KeysPickModels,
            hasChildren: work.Children.Count > 0));
        return string.Join('\n', lines);
    }

    /// <summary>
    /// The line above a Specification handed over as the brief: whether a
    /// session wrote it or a person last edited it, and neither where the read
    /// names no writer.
    /// </summary>
    internal static string SpecificationIs(string? writtenByKind) => writtenByKind switch
    {
        "key" => "The ticket's Specification, written by a session:",
        "person" => "The ticket's Specification, last edited by a person:",
        _ => "The ticket's Specification:",
    };

    /// <summary>
    /// What a question's level means for the session building past it, once it
    /// knows what to build on - the one place the two sentences are written.
    /// </summary>
    private static string AfterBuilding(string level) => level == QuestionLevels.MergeName
        ? "It merges, and a person looks over the answer after."
        : "Your pull request waits in review until a person answers.";

    /// <summary>
    /// What the two levels mean for the session answering a question - the one
    /// place the two sentences are written, as <see cref="AfterBuilding"/> is
    /// for the session building past one.
    /// </summary>
    private static string AnsweringLevel(string level) => level == QuestionLevels.MergeName
        ? "At `merge`, the work built past it is merged, and a person looks over your answer after."
        : "At `build`, the work built past it is built but not merged until the question is answered.";

    /// <summary>
    /// A link to another issue, built from the ambition's own: the last segment
    /// of the ambition's link is swapped for the other key. Without an absolute
    /// http(s) link ending in the ambition's key, it is the bare key, and
    /// nothing is made up.
    /// </summary>
    private static string Reference(string? issueUrl, string ambitionKey, string otherKey)
    {
        var linked = Uri.TryCreate(issueUrl, UriKind.Absolute, out var url)
            && url.Scheme is "http" or "https"
            && issueUrl!.EndsWith("/" + ambitionKey, StringComparison.Ordinal);
        return linked ? $"[{otherKey}]({issueUrl![..^ambitionKey.Length]}{otherKey})" : otherKey;
    }

    /// <summary>
    /// The change a change dispatch is for: what was added, changed or removed
    /// among the ambition's capabilities, then each epic to weigh against it
    /// with where it stands and which capabilities it serves.
    /// </summary>
    private static IEnumerable<string> ChangeToWorkOut(WorkChangeDto change, string? issueUrl, string ambitionKey)
    {
        yield return "## The change to work out";
        yield return "";
        yield return "This session is here to work out one change to what the ambition's capabilities say,";
        yield return "and to record, for each epic beneath it, what the change means for that epic.";
        yield return "";

        foreach (var entry in change.Entries)
        {
            var name = entry.Position is { } position ? $"capability {position}" : $"capability #{entry.CapabilityId}";
            switch (entry.Kind)
            {
                case "added":
                    yield return $"- added {name}: {Folded(entry.StatementAfter)}";
                    if (entry.HowToTellAfter is { Length: > 0 } howAfter) yield return $"  how to tell: {Folded(howAfter)}";
                    break;

                case "changed":
                    yield return $"- changed {name}:";
                    yield return $"  was: {Folded(entry.StatementBefore)}";
                    yield return $"  now: {Folded(entry.StatementAfter)}";
                    if (entry.HowToTellBefore != entry.HowToTellAfter)
                    {
                        yield return $"  how to tell was: {Folded(entry.HowToTellBefore)}";
                        yield return $"  how to tell now: {Folded(entry.HowToTellAfter)}";
                    }
                    break;

                case "removed":
                    yield return $"- removed {name}: {Folded(entry.StatementBefore)}";
                    break;
            }
        }

        yield return "";
        yield return "The epics to weigh:";
        yield return "";

        foreach (var epic in change.Epics)
        {
            var serves = epic.Serves.Count == 0
                ? "serves no capability"
                : $"serves {(epic.Serves.Count == 1 ? "capability" : "capabilities")} {string.Join(", ", epic.Serves)}";
            yield return $"- {Reference(issueUrl, ambitionKey, epic.Key)} {epic.Title} ({epic.Column}) {serves}";
        }

        yield return "";
    }

    /// <summary>
    /// The capabilities an epic serves, for the session that verifies it: each
    /// with its statement and how to tell, and a verdict asked for against the
    /// trunk's tip. Every free-text field is folded to one line.
    /// </summary>
    internal static IEnumerable<string> CapabilitiesToJudge(IReadOnlyList<WorkServedCapabilityDto> capabilities)
    {
        yield return "## Capabilities this epic serves";
        yield return "";
        yield return "Every story under this epic is finished. Judge each capability below against the trunk's tip,";
        yield return "not this branch: read what it says to check, or run it, then record the verdict with";
        yield return "`hatch capability judge <id> holds|does_not_hold|cannot_tell --looked-at \"what you read or ran\" --sha <trunk sha>`.";
        yield return "Then say the verdicts in your comment on the epic.";
        yield return "";

        foreach (var capability in capabilities)
        {
            yield return $"- #{capability.Id} {Folded(capability.ShortName)} ({Folded(capability.State)})";
            yield return $"  statement: {Folded(capability.Statement)}";
            yield return $"  how to tell: {Folded(capability.HowToTell)}";
        }

        yield return "";
    }

    /// <summary>
    /// The area and level a climb filed the issue for, with what the level means and its brief. A brief the
    /// Specification still holds word for word is pointed at and not repeated; otherwise it is quoted, so its
    /// own Markdown stays and cannot open a heading in the prompt.
    /// </summary>
    internal static IEnumerable<string> ClimbLevel(WorkClimbLevelDto climb, IssueDto issue)
    {
        yield return "## The area and level this ticket was filed for";
        yield return "";
        yield return $"A climb filed this ticket to bring the area {Folded(climb.AreaName)} (#{climb.AreaId}) to TRL {climb.Level} ({Folded(climb.LevelName)}).";
        yield return $"What the level means: {Folded(climb.Meaning)}";
        yield return "";

        var brief = (climb.Brief ?? "").ReplaceLineEndings("\n").Trim();
        if (brief.Length == 0) yield break;

        if ((issue.Specification ?? "").ReplaceLineEndings("\n").Contains(brief, StringComparison.Ordinal))
        {
            yield return "The level's brief is already in the Specification above, word for word.";
        }
        else
        {
            yield return "The level's brief, as the project's ladder reads now:";
            yield return "";
            foreach (var line in brief.Split('\n'))
                yield return line.Length == 0 ? ">" : $"> {line}";
        }

        yield return "";
    }

    /// <summary>
    /// The project's active known failures: what each is, where it applies,
    /// when and by whom it was last confirmed, and the evidence. Every free-text
    /// field is folded to one line, so a record cannot open a heading or a code
    /// fence in the prompt.
    /// </summary>
    internal static IEnumerable<string> KnownFailures(IReadOnlyList<KnownFailureDto> failures, string projectKey)
    {
        yield return "## Known failures on this project";
        yield return "";
        yield return "Each of these was confirmed as already failing before any change, and is not caused by one.";
        yield return "If the failure you hit has the same name and the same look as a record, cite it in your";
        yield return "ticket comment as `known failure #<id>` and do not spend budget diagnosing it again. If it";
        yield return "differs in name or look, it is a new failure and is yours.";
        yield return $"When your change fixes one, run `hatch known-failure retire <id> --project {Folded(projectKey)}`.";
        yield return "When you confirm a new one that no change caused, record it with `hatch known-failure add`.";
        yield return "";

        foreach (var failure in failures)
        {
            yield return $"- #{failure.Id} {Folded(failure.Name)}";
            if (!string.IsNullOrWhiteSpace(failure.Where)) yield return $"  where: {Folded(failure.Where)}";
            yield return $"  last confirmed {failure.ConfirmedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} by {Folded(failure.ConfirmedBy)}";
            yield return $"  summary: {Folded(failure.Summary)}";
            yield return $"  evidence: {Folded(failure.Evidence)}";
        }

        yield return "";
    }

    /// <summary>
    /// The failing trunks this ticket is named as the fix for: where, at which sha, since
    /// when, which checks, and what the fix is asked to deliver. Every free-text value is
    /// folded to one line, so a check name cannot open a heading or a code fence.
    /// </summary>
    internal static IEnumerable<string> TrunkFix(IReadOnlyList<WorkTrunkOutageDto> outages)
    {
        yield return "## This ticket fixes the trunk";
        yield return "";
        yield return "The build on the trunk is failing, and this ticket is the one that fixes it.";
        yield return "Fix that first, before anything else the ticket asks for.";
        yield return "";

        foreach (var outage in outages)
        {
            yield return $"- {Folded(outage.Trunk)} on {Folded(outage.Canonical)}, at {Folded(outage.Sha)}";
            if (outage.Since is { } since)
                yield return $"  failing since {since.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC";
            foreach (var check in outage.Failing)
                yield return check.Url is { Length: > 0 } url ? $"  - {Folded(check.Name)}: {Folded(url)}" : $"  - {Folded(check.Name)}";
        }

        yield return "";
        foreach (var line in TrunkBugBrief.Ask.Split('\n')) yield return line;
        yield return "";
    }

    /// <summary>
    /// Whether this increment writes code on a branch: not a check, which only
    /// records a verdict, not one denied git writes, and not a shaping session.
    /// The trunk's failure is this session's to leave alone only where it would
    /// otherwise be tempted to fix it.
    /// </summary>
    internal static bool WritesCode(WorkDto work, bool deniesGitWrites) =>
        work.Playbook?.IsCheck != true && !deniesGitWrites && work.Shaping is null;

    /// <summary>
    /// The checks an outage names: those failing at its sha joined with every one
    /// that has failed since it began, sorted and without repeats - the set the
    /// review rule compares a branch's failing checks against.
    /// </summary>
    private static IReadOnlyList<string> OutageCheckNames(WorkTrunkOutageDto outage) =>
        outage.Failing.Select(f => f.Name).Concat(outage.OutageChecks ?? [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The failing trunks that other tickets are fixing, or that nobody is: where, at
    /// which sha, which checks, and who. Said to an increment that writes code, so that
    /// where another ticket is fixing the trunk it leaves the failure alone, rather
    /// than every session fixing it again. Every free-text value is folded to one line.
    /// </summary>
    internal static IEnumerable<string> TrunkFailing(IReadOnlyList<WorkTrunkOutageDto> outages)
    {
        yield return "## The trunk is failing";
        yield return "";
        yield return "The build on the trunk fails, and the trunk is merged into this branch, so the";
        yield return "failure is here too. It is not necessarily yours.";
        yield return "";

        foreach (var outage in outages)
        {
            yield return $"- {Folded(outage.Trunk)} on {Folded(outage.Canonical)}, at {Folded(outage.Sha)}";
            yield return $"  failing: {string.Join(", ", OutageCheckNames(outage).Select(Folded))}";
            yield return outage.FixIssueKey is { Length: > 0 } fixer
                ? $"  fixed by {Folded(fixer)}"
                : "  nobody is fixing it";
        }

        yield return "";

        if (outages.Any(o => o.FixIssueKey is { Length: > 0 }))
        {
            yield return "Where an issue is named above, it is fixing that failure. For the checks it names, and";
            yield return "those alone:";
            yield return "";
            yield return "- Do not fix that failure on this branch.";
            yield return "- A check that fails for the trunk's reason is a check that cannot run here. Do your";
            yield return "  own work, push, open the pull request and move the ticket as the playbook says.";
            yield return "- Say in the ticket comment which check was left red and which issue is fixing it.";
            yield return "- The board holds the ticket in review until the trunk passes.";
            yield return "- A failure of any other check is yours.";
            yield return "- This overrides the playbook's \"green before pushed\" for those checks alone.";
            yield return "";
        }

        if (outages.Any(o => o.FixIssueKey is not { Length: > 0 }))
        {
            yield return "Where nobody is fixing it, the playbook's rule stands for that trunk's checks.";
            yield return "";
        }
    }

    private static string Folded(string? text) => (text ?? "").ReplaceLineEndings(" ");

    /// <summary>
    /// The work that left this ticket in a split, so that a session judging the
    /// brief does not take it for work nobody did.
    /// </summary>
    private static IEnumerable<string> WhatWasSplitOff(IReadOnlyList<WorkSplitOffDto> splits)
    {
        yield return "## What was split off";
        yield return "";
        if (splits.Any(s => s.Criteria is not null))
        {
            yield return "Work left this ticket in a split. It is not missing, and it is no longer this ticket's. Do not";
            yield return "build a criterion that moved, count it as missing, or file it again. Do not count a criterion";
            yield return "met only by a moved ticket as missing either. In your verdict, name it as moved.";
        }
        else
        {
            yield return "Work left this ticket in a split. It is not missing. Do not count a criterion met only";
            yield return "by a moved ticket as missing, and do not file that work again. In your verdict, name it";
            yield return "as moved to the new epic.";
        }

        yield return "";

        foreach (var split in splits)
        {
            var on = split.On.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            yield return $"{on}, now {split.NewKey}. It waits for: {Folded(split.Question)}";

            // A cut moved criteria of this ticket's own, and no ticket out from under it.
            if (split.Criteria is { } criteria)
            {
                yield return "Criteria that moved:";
                foreach (var criterion in criteria)
                {
                    var lines = criterion.Text.ReplaceLineEndings("\n").Split('\n');
                    yield return $"- **{criterion.Number.ToString(CultureInfo.InvariantCulture)}** {lines[0]}";
                    foreach (var line in lines.Skip(1)) yield return line.Length == 0 ? "" : $"  {line}";
                }

                if (!string.IsNullOrWhiteSpace(split.LeftOnBranch))
                    yield return $"Left on the branch: {Folded(split.LeftOnBranch).Trim().TrimEnd('.')}. It stays unless it is broken or unsafe.";

                yield return "";
                continue;
            }

            var moved = split.Moved.ToList();
            if (split.Hidden > 0) moved.Add($"{(moved.Count > 0 ? "and " : "")}{split.Hidden} ticket(s) you cannot see");
            yield return $"Moved: {string.Join(", ", moved)}.";

            if (split.Shared.Count > 0)
            {
                var whose = split.Shared.Count == 1 ? "its" : "their";
                yield return $"{string.Join(", ", split.Shared)} had begun on this ticket's branch. Any commits pushed there stay and ship with";
                yield return $"this ticket's pull request; {whose} comments name them (`hatch comments {split.Shared[0]}`).";
            }

            yield return "";
        }
    }

    /// <summary>
    /// That the ticket was filed from chat, and so that its description is a
    /// message somebody posted rather than a brief written for this session.
    /// </summary>
    private static IEnumerable<string> ChatOrigin(WorkChatOriginDto origin)
    {
        var service = origin.Provider == "slack" ? "Slack" : origin.Provider;
        // No name is a direct message as often as a channel nobody could name, so it claims neither.
        var where = origin.ChannelName is { Length: > 0 } name
            ? $"the {service} channel \"{Folded(name)}\""
            : $"a {service} conversation with no channel name on record";

        yield return "## Where this ticket came from";
        yield return "";
        yield return $"This ticket was filed from chat, in {where}.";
        yield return "The description is a chat message as it was posted, with its thread where there";
        yield return "was one. It is not a written request, and whoever filed the ticket may not be who";
        yield return "wrote it. What Hatch works out goes in the Specification; the description stays";
        yield return "the person's.";
        yield return "";
    }

    /// <summary>
    /// What the person gave the draft a shaping session is shaping: each dream
    /// in full. With none recorded it is one line. The files the draft links are
    /// <see cref="TheFilesTheTicketLinks"/>, which every dispatch carries alike.
    /// </summary>
    private static IEnumerable<string> WhatYouWereGiven(WorkShapingDto shaping)
    {
        yield return "## What you were given";
        yield return "";

        if (shaping.Dreams.Count == 0)
        {
            yield return "The person recorded no dreams on this draft.";
            yield return "";
            yield break;
        }

        yield return "The dreams recorded on this draft, newest first, each as it was written:";
        yield return "";

        foreach (var dream in shaping.Dreams)
        {
            yield return dream.Source is { Length: > 0 } source
                ? $"Dream {dream.Id} (source: {Folded(source)})"
                : $"Dream {dream.Id}";

            foreach (var line in dream.Body.ReplaceLineEndings("\n").Split('\n'))
                yield return line.Length == 0 ? ">" : $"> {line}";

            yield return "";
        }
    }

    /// <summary>
    /// The files the ticket's description and Specification link: each with the
    /// command that fetches it, and how to read each kind. A rule for reading a
    /// kind of file prints only where a stored file of that kind is listed.
    /// </summary>
    private static IEnumerable<string> TheFilesTheTicketLinks(IReadOnlyList<WorkFileDto> files, string key)
    {
        yield return "## The files the ticket links";
        yield return "";

        foreach (var file in files)
        {
            yield return file.Deleted
                ? $"- {file.Id}  deleted: the file is no longer stored. Say so on the ticket; do not describe it."
                : $"- {file.FileName}  {file.ContentType}, {file.Size?.ToString("N0", CultureInfo.InvariantCulture)} bytes  hatch attachment get {file.Id}";
        }

        yield return "";

        var stored = files.Where(f => !f.Deleted).ToList();
        static bool Is(WorkFileDto f, string prefix) =>
            f.ContentType?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true;

        if (stored.Any(f => Is(f, "image/")))
        {
            yield return "An image: fetch it, then open it with the file-reading tool.";
            yield return "";
        }

        if (stored.Any(f => Is(f, "video/")))
        {
            yield return "A video: you may not be able to open one. Try what this machine has for pulling still";
            yield return "frames out of it, and open the frames. Where nothing here can, write in the";
            yield return "Specification that the video was not read, and ask the person what it shows:";
            yield return "";
            yield return "```";
            yield return $"hatch ask {key} \"What does the video <name> show?\" --reason person-only";
            yield return "```";
            yield return "";
        }

        if (stored.Any(f => !Is(f, "image/") && !Is(f, "video/")))
        {
            yield return "Any other file: fetch it and open it if it is text. Where it is not, say it was not read.";
            yield return "";
        }

        yield return "Never describe a file you did not open.";
        yield return "";
    }

    /// <summary>
    /// The question an answering dispatch is for: the issue it is on, who asked
    /// and when, what it says, and every option with the recommended one marked.
    /// The link swaps the last segment of the ambition's own link for the
    /// question's issue; without an absolute http(s) link ending in the
    /// ambition's key, it is the bare key, and nothing is made up.
    /// </summary>
    private static IEnumerable<string> QuestionToAnswer(WorkQuestionDto question, string? issueUrl, string ambitionKey)
    {
        var reference = Reference(issueUrl, ambitionKey, question.IssueKey);

        yield return "## The question to answer";
        yield return "";
        yield return $"This session is here to answer one question, on {reference}, {question.IssueTitle}.";
        yield return $"{question.AskedBy} asked it on {Format.Stamp(question.AskedAt)}.";
        yield return "";

        foreach (var line in question.Body.ReplaceLineEndings("\n").Split('\n')) yield return line;

        yield return "";

        if (question.Options is { Count: > 0 } options)
        {
            for (var n = 0; n < options.Count; n++)
            {
                yield return $"{n + 1}. {options[n].Label}{(options[n].Recommended ? " (recommended)" : "")}";
                if (options[n].Detail is not { Length: > 0 } detail) continue;
                foreach (var line in detail.ReplaceLineEndings("\n").Split('\n')) yield return $"   {line}";
            }

            yield return "";
        }

        yield return $"**Level:** {question.Level}. {AnsweringLevel(question.Level)}";
        yield return "";
    }

    /// <summary>
    /// What a session is told, once, the first time its tokens cross its
    /// playbook's budget - delivered the same way <see cref="Message"/> is, by
    /// the hook that noticed. Says to wrap up, not to ask: an open question is a
    /// full stop on the next dispatch, and crossing a budget is not a decision
    /// for somebody else to make.
    /// </summary>
    public static string WrapUp(string key) =>
        string.Join('\n',
            $"This session has crossed its playbook's budget on {key}. Wrap up rather than",
            "start anything new:",
            "",
            "Finish the edit already in hand. Commit what is green at the nearest seam. Push",
            "it to the issue's branch. File whatever is left as tasks under the ticket - set",
            "their parentKey to it, the shape docs/hatch-planning.md describes. Comment on the",
            "ticket what landed and what did not. Then stop.");

    /// <summary>
    /// One message to the agent, in the words both ways of delivering it use:
    /// the hook that puts it in front of a running session, and the prompt that
    /// carries it into the next. One method, so the two cannot come to say
    /// different things.
    /// </summary>
    /// <remarks>
    /// The last sentence is there because nothing structural can prove a model
    /// acted on what it was handed. Asking it to say so on the ticket is the
    /// nearest a person watching the ticket gets to knowing.
    /// </remarks>
    public static string Message(string key, CommentDto message, bool whileWorking) =>
        string.Join('\n',
            $"{message.Author} sent this to you on {key} at {Format.Stamp(message.CreatedAt)}" +
                (whileWorking ? ", while you were working:" : ", after the last session on it ended:"),
            "",
            message.Body.ReplaceLineEndings("\n"),
            "",
            "It was sent to change what you are doing now. Apply it, and if it changes your plan," +
                $" say so on the ticket (hatch comment {key} \"...\").");

    /// <summary>
    /// The facts of the conflict the playbook is about: the branch and the trunk
    /// with both shas, and the files. The playbook says what to do with them;
    /// this only says what they are - and the branch section that follows says
    /// what state the tree is in, so it is not said twice.
    /// </summary>
    private static IEnumerable<string> Conflict(IReadOnlyList<ConflictFacts> conflicts, string trunk)
    {
        yield return "## The conflict";
        yield return "";

        if (conflicts.Count == 0)
        {
            yield return $"The board says this issue's branch no longer merges with {trunk}, and holds no";
            yield return "verdict that names the files.";
            yield return "";
            yield break;
        }

        yield return "This issue's branch on origin no longer merges with the trunk:";
        yield return "";

        foreach (var c in conflicts)
        {
            var where = conflicts.Count > 1 ? $"{c.Where}: " : "";
            yield return $"- {where}`{c.Branch}` at {c.BranchSha} does not merge with `{c.Trunk}` at {c.TrunkSha}. Conflicted files:";
            foreach (var file in c.Files) yield return $"  - {file}";
        }

        yield return "";
    }

    /// <summary>
    /// The principles of the ambition standing above the ticket, which every
    /// session working under it holds to. Written straight after the brief, so
    /// they are read before anything the rest of the prompt asks.
    /// </summary>
    private static IEnumerable<string> Principles(WorkAmbitionDto ambition)
    {
        yield return "## Principles";
        yield return "";
        yield return $"Every session working under {ambition.Key}, {ambition.Title}, holds to these principles.";
        yield return "";

        foreach (var principle in ambition.Principles)
            yield return $"- {principle}";

        yield return "";
    }

    /// <summary>
    /// The commits that landed on the trunk, to the files the brief names, after
    /// the brief was last set. Says plainly that the brief predates them, so a
    /// change it asks for that undoes one is a question rather than an order.
    /// </summary>
    private static IEnumerable<string> Since(IReadOnlyList<RepoSince> since)
    {
        yield return "## Changed since this brief";
        yield return "";
        yield return "The brief predates these commits to files it names. It was written without them,";
        yield return "so a change it asks for that undoes one of them is not an instruction to follow:";
        yield return "ask with `hatch ask` and stop, rather than reverting somebody's decision. Read the";
        yield return "commit's own message first - it may say why.";
        yield return "";

        foreach (var repo in since)
        {
            if (repo.Where is { Length: > 0 } where)
            {
                yield return $"{where}:";
                yield return "";
            }

            foreach (var path in repo.Paths)
            {
                yield return $"- `{path.Path}`";

                foreach (var c in path.Commits)
                {
                    yield return $"  - {c.Sha}  {c.Date}  {c.Subject}";
                    foreach (var line in c.Body.ReplaceLineEndings("\n").Split('\n'))
                        if (line.Length > 0) yield return $"    {line}";
                }
            }

            yield return "";
        }
    }

    /// <summary>
    /// The pause the ticket has come back from, and what it waited for. A commit
    /// shows none of an environment taken down or a decision made elsewhere, so
    /// the session is asked to check the Specification before building on it.
    /// </summary>
    /// <param name="writesCode">Whether this session writes code, which words the last sentence.</param>
    private static IEnumerable<string> WhileParked(WorkWhileParkedDto parked, bool writesCode)
    {
        yield return "## While it was parked";
        yield return "";

        var from = parked.From.UtcDateTime.Date;
        var to = parked.To.UtcDateTime.Date;
        static string On(DateTime date, string format = "d MMMM yyyy") => date.ToString(format, CultureInfo.InvariantCulture);
        var days = (to - from).Days;
        yield return days == 0
            ? $"Parked on {On(to)}, less than a day."
            : $"Parked from {(from.Year == to.Year ? On(from, "d MMMM") : On(from))} to {On(to)}, {(days == 1 ? "1 day" : $"{days} days")}.";
        yield return "";

        if (parked.Question is { } question)
        {
            yield return $"It waited for a question on {question.IssueKey}: {Folded(question.Body)}";
            foreach (var answer in question.Answers) yield return $"{Folded(answer.Author)} answered: {Folded(answer.Body)}";
            if (question.Answers.Count == 0)
                yield return question.AskedAgain is { } again
                    ? $"It was set aside and is asked again on {again.Key ?? "another ticket"}."
                    : "It is still open.";
            yield return "";
        }
        else if (parked.WaitedForQuestion)
        {
            yield return "It waited for a question on a ticket you cannot see.";
            yield return "";
        }

        var before = writesCode ? "Before writing any code" : "Before planning from it";
        yield return $"Things may have changed while it was parked. {before}, check the Specification against the trunk: the files, routes, environments and accounts it names. Where one no longer holds, say so on the ticket and revise the Specification, or ask.";
        yield return "";
    }

    /// <summary>
    /// Whether the ticket stands left of the column where code is written, as an
    /// analysis session's does: it may run git, and writes no code.
    /// </summary>
    private static bool BeforeImplementation(WorkDto work) =>
        work.Statuses?.FirstOrDefault(s => s.Name == work.FailStatusName) is { } implementation
        && work.FromStatus.SortOrder < implementation.SortOrder;

    /// <summary>The most bytes the whole failing-build section spends on log excerpts.</summary>
    public const int MaxBuildSectionBytes = 40 * 1024;

    /// <summary>The most bytes the last-check section spends on findings.</summary>
    public const int MaxCheckFindingsSectionBytes = 40 * 1024;

    /// <summary>The most bytes the changed-description section spends on the change itself.</summary>
    public const int MaxChangeSectionBytes = 40 * 1024;

    /// <summary>
    /// The facts of the failing build the playbook is about: for each repository,
    /// the branch and the sha; for each failing check, its name and link, and the
    /// lines of its log that lead up to the failure. The playbook says what to do
    /// with them; this only says what they are.
    /// </summary>
    /// <remarks>
    /// The excerpts are what makes a failure fixable that does not reproduce
    /// locally - tests that only run against a database are skipped on a machine
    /// without one, and the log as CI reported it is then the only account of the
    /// failure there is. The section is capped, and past the cap a check's log is
    /// left out and says the command that prints it.
    /// </remarks>
    private static IEnumerable<string> FailingBuilds(IReadOnlyList<BuildFacts> builds)
    {
        yield return "## The failing build";
        yield return "";

        if (builds.Count == 0)
        {
            yield return "The board says the build on this issue's branch failed, and holds no verdict that";
            yield return "names the checks.";
            yield return "";
            yield break;
        }

        yield return "The build on this issue's branch on origin failed:";
        yield return "";

        var spent = 0;
        foreach (var b in builds)
        {
            var where = builds.Count > 1 ? $"{b.Where}: " : "";
            yield return $"- {where}`{b.Branch}` at {b.Sha}. Failing checks:";

            foreach (var check in b.Failing)
            {
                yield return check.Url is { Length: > 0 } url ? $"  - {check.Name}: {url}" : $"  - {check.Name}";

                var command = check.JobId is { } job ? $"gh run view --job {job} --log-failed" : null;

                if (check.Excerpt is not { Length: > 0 } excerpt)
                {
                    yield return "    _no log_";
                    continue;
                }

                var size = System.Text.Encoding.UTF8.GetByteCount(excerpt);
                if (spent + size > MaxBuildSectionBytes)
                {
                    yield return command is null
                        ? "    _log left out: this section is at its size cap_"
                        : $"    _log left out: this section is at its size cap - `{command}` prints it_";
                    continue;
                }

                spent += size;

                // A fence longer than any run of backticks in the excerpt, so a
                // log that contains a fence cannot end the block early.
                var fence = new string('`', Math.Max(3, LongestBackticks(excerpt) + 1));
                yield return $"    {fence}";
                foreach (var line in excerpt.ReplaceLineEndings("\n").Split('\n')) yield return $"    {line}";
                yield return $"    {fence}";

                if (command is not null)
                    yield return $"    This is the lines before its last error. The whole log: `{command}`";
            }
        }

        yield return "";
    }

    /// <summary>
    /// The findings of the last check on this issue, carried forward into a
    /// dispatch standing in the implementation column after that check failed.
    /// The playbook says what to do with them; this only says what they are.
    /// </summary>
    private static IEnumerable<string> LastCheck(string findings)
    {
        yield return "## The last check";
        yield return "";
        yield return "The last check on this issue failed. These are its findings:";
        yield return "";

        var size = System.Text.Encoding.UTF8.GetByteCount(findings);
        if (size > MaxCheckFindingsSectionBytes)
        {
            yield return "_findings left out: this section is at its size cap_";
            yield return "";
            yield break;
        }

        var fence = new string('`', Math.Max(3, LongestBackticks(findings) + 1));
        yield return fence;
        foreach (var line in findings.ReplaceLineEndings("\n").Split('\n')) yield return line;
        yield return fence;
        yield return "";
    }

    /// <summary>
    /// The words a person removed from the description, and the words they added,
    /// since the Specification was written from it. The board sends the text the
    /// Specification was written from, so a description edited three times is one
    /// change here, from that text to the text as it now reads.
    /// </summary>
    /// <remarks>
    /// Capped: past <see cref="MaxChangeSectionBytes"/> the lines that fit are
    /// printed, and the rest are counted and left to the issue's events.
    /// </remarks>
    private static IEnumerable<string> DescriptionChanged(IReadOnlyList<string> change, string key)
    {
        foreach (var line in ChangeSection(
            change,
            "## The description has changed",
            new[]
            {
                "The person's description has changed since the Specification above was written from it.",
                "Words marked `[-like this-]` were taken out. Words marked `{+like this+}` were put in.",
                "Words with no mark did not change. A line such as `... 4 unchanged lines left out ...` stands for lines that did not change.",
            },
            "The change, from the text the Specification was written from to the text as it now reads:",
            $"`hatch api GET '/api/issues/{key}/events?kind=redescribed&text=full'` holds every version of the description, newest first, a hundred to a page. Pass the last `id` as `before` to read the next page.",
            new[]
            {
                $"Bring the Specification in line with the description as it now reads. `hatch show {key}` prints the description whole.",
                "Where the change contradicts something the Specification records as decided, ask with `hatch ask` and stop.",
            }))
            yield return line;
    }

    /// <summary>
    /// What a person changed in the Specification since a session last wrote it,
    /// as the words removed and added. The board sends the text only where a
    /// person made the edit, so a session's own writing is never shown as theirs.
    /// </summary>
    /// <remarks>
    /// Capped on its own, so a description change at its cap does not shorten it.
    /// </remarks>
    private static IEnumerable<string> SpecificationEdited(IReadOnlyList<string> change, string key)
    {
        foreach (var line in ChangeSection(
            change,
            "## A person edited the Specification",
            new[]
            {
                "A person has edited the Specification above since a session last wrote it.",
                "Words marked `[-like this-]` were taken out. Words marked `{+like this+}` were put in.",
                "Words with no mark did not change. A line such as `... 4 unchanged lines left out ...` stands for lines that did not change.",
            },
            "The edit, from the Specification as a session last wrote it to the Specification as it now reads:",
            $"`hatch api GET '/api/issues/{key}/events?kind=respecified&text=full'` holds every version of the Specification, newest first, a hundred to a page. Pass the last `id` as `before` to read the next page.",
            new[]
            {
                "Keep their change. A rewrite of the Specification carries it through, and does not put back what they took out.",
                "The change may also hold a note a later session added, or a link to an attached file. Keep those too.",
                "Where their change and the changed description disagree, ask with `hatch ask` and stop.",
            }))
            yield return line;
    }

    /// <summary>
    /// The shape both change sections share: a heading, the opening sentences,
    /// the change in a fence, a count of what the cap left out, and the closing
    /// sentences. The cap is counted per call, so one section at its cap never
    /// shortens another.
    /// </summary>
    private static IEnumerable<string> ChangeSection(
        IReadOnlyList<string> change,
        string heading,
        IReadOnlyList<string> opening,
        string fenceLabel,
        string eventsLine,
        IReadOnlyList<string> closing)
    {
        var shown = new List<string>();
        var spent = 0;
        foreach (var line in change)
        {
            var size = System.Text.Encoding.UTF8.GetByteCount(line) + 1;
            if (spent + size > MaxChangeSectionBytes) break;
            spent += size;
            shown.Add(line);
        }

        yield return heading;
        yield return "";
        foreach (var line in opening) yield return line;
        yield return "";

        if (shown.Count > 0)
        {
            yield return fenceLabel;
            yield return "";

            // A fence longer than any run of backticks in the change, so a text
            // that contains a fence cannot end the block early.
            var fence = new string('`', Math.Max(3, LongestBackticks(string.Join("\n", shown)) + 1));
            yield return fence;
            foreach (var line in shown) yield return line;
            yield return fence;
            yield return "";
        }

        if (shown.Count < change.Count)
        {
            var left = change.Count - shown.Count;
            yield return $"_{left} {(left == 1 ? "line" : "lines")} of the change left out: this section is at its size cap._";
            yield return eventsLine;
            yield return "";
        }

        foreach (var line in closing) yield return line;
        yield return "";
    }

    private static int LongestBackticks(string text)
    {
        int longest = 0, run = 0;
        foreach (var c in text)
        {
            run = c == '`' ? run + 1 : 0;
            if (run > longest) longest = run;
        }

        return longest;
    }

    /// <summary>
    /// Whether this row's playbook denies the one tool a push needs, so the
    /// branch and pull-request sections stop telling a read-only row to do
    /// either. Matched on the rule's prefix, since "Bash(git push *)",
    /// "Bash(git push:*)" and "Bash(git push*)" all appear in the wild for
    /// the same deny - not on the exact string.
    /// </summary>
    private static bool DeniesGitWrites(IReadOnlyList<string>? deniedTools) =>
        deniedTools is { Count: > 0 } &&
        deniedTools.Any(r => r.StartsWith("Bash(git push", StringComparison.Ordinal));

    /// <summary>
    /// The git state the session starts in, as the runner left it. Written as
    /// fact rather than instruction wherever it can be, and the one instruction
    /// it does give - that it overrides the playbook - is there because a stock
    /// playbook still tells a session to cut a branch from the trunk.
    /// </summary>
    private static IEnumerable<string> Branch(
        IReadOnlyList<BranchEntry> entries, string? sharedStory, bool deniesGitWrites, CommitSigning? signing = null)
    {
        yield return "## The branch";
        yield return "";
        yield return "This is the state the runner left the tree in. It overrides any instruction about";
        yield return "which branch to start from or whether to cut one in the playbook above.";
        yield return "";

        // Said first, because everything below is about a branch that is not
        // named for this ticket, and a session that read "origin has no branch
        // for this issue" without it would take that for a problem.
        if (sharedStory is not null)
        {
            yield return $"**This ticket's work goes on {sharedStory}'s branch,** the one every task of {sharedStory}";
            yield return $"pushes to - not on a branch named for this ticket. {sharedStory} opens the one pull";
            yield return "request for all of them once its tasks are pushed. Do not open one, and do not";
            yield return "record one on this ticket.";
            yield return "";
        }

        foreach (var entry in entries)
        {
            var where = entries.Count > 1 ? $"{entry.Path}: " : "";

            switch (entry.Kind)
            {
                case BranchKind.Entered:
                    yield return $"- {where}on `{entry.Branch}` at {entry.Sha}, {entry.Ahead} commit(s) ahead of the trunk.";
                    foreach (var line in Merge(entry)) yield return $"  {line}";
                    if (entry.LocalAhead)
                        yield return "  The copy on this machine was ahead of origin, and is the one you are on.";
                    if (entry.KeptAs.Length > 0)
                        yield return $"  This machine's copy had diverged from origin's. Its commits are kept on `{entry.KeptAs}`; the branch is origin's.";
                    if (deniesGitWrites)
                    {
                        yield return "  This row's playbook denies git writes: it does not cut a branch, push, or open a pull request.";
                        break;
                    }
                    if (entry.Held.Count > 0)
                    {
                        var them = entry.Held.Count == 1 ? "it" : "them";
                        yield return $"  origin also has {string.Join(", ", entry.Held.Select(h => $"`{h}`"))}; this branch holds all of {them}. Do not push to {them}.";
                    }
                    if (entry.PullRequestLeftOn.Length > 0)
                    {
                        yield return $"  The recorded pull request is from `{entry.PullRequestLeftOn}`, which will not get your commits: open one from this branch with `hatch pr`.";
                        yield return "  Continue on it: do not cut a new branch, and push to it.";
                    }
                    else
                    {
                        yield return "  Continue on it: do not cut a new branch, and push to it, so the pull request follows.";
                    }
                    if (entry.TrunkLanding)
                        yield return $"  This project lands on the trunk: finish on this branch, then merge it into `{entry.Trunk}`, push `{entry.Trunk}`, delete the branch on origin, and record the landing.";
                    break;

                case BranchKind.None:
                    if (entry.TrunkLanding)
                    {
                        yield return $"- {where}this project lands its work on the trunk. origin has no branch for this issue, and none is wanted: the tree is on `{entry.Trunk}` at origin's tip - commit here, and cut nothing.";
                        break;
                    }
                    if (deniesGitWrites)
                    {
                        yield return $"- {where}origin has no branch for this issue. The tree is on the trunk at origin's tip.";
                        yield return "  This row's playbook denies git writes: it does not cut a branch, push, or open a pull request.";
                        break;
                    }
                    yield return $"- {where}origin has no branch for this issue. The tree is on the trunk at origin's tip; cut `{entry.Cut}` from it.";
                    yield return sharedStory is null
                        ? "  Push to it as the work goes, and open a pull request on it before this increment ends, so there is something for a person to review."
                        : "  Push to it as the work goes, so the next task builds on it. Do not open a pull request.";
                    break;

                case BranchKind.AlreadyMerged:
                    if (entry.TrunkLanding)
                    {
                        yield return $"- {where}this project lands its work on the trunk. origin's {string.Join(", ", entry.Merged.Select(m => $"`{m}`"))} has already merged into the trunk, and no branch is wanted: the tree is on `{entry.Trunk}` at origin's tip - commit here, and cut nothing.";
                        break;
                    }
                    if (deniesGitWrites)
                    {
                        yield return $"- {where}origin's {string.Join(", ", entry.Merged.Select(m => $"`{m}`"))} has already merged into the trunk. The tree is on the trunk at origin's tip.";
                        yield return "  This row's playbook denies git writes: it does not cut a branch, push, or open a pull request.";
                        break;
                    }
                    yield return $"- {where}origin's {string.Join(", ", entry.Merged.Select(m => $"`{m}`"))} has already merged into the trunk. "
                        + $"The tree is on the trunk at origin's tip; cut `{entry.Cut}`, which is not on origin.";
                    break;

                case BranchKind.Several:
                    yield return $"- {where}origin has {entry.Candidates.Count} unmerged branches for this issue: "
                        + string.Join(", ", entry.Candidates.Select(c => $"`{c}`"))
                        + ". The tree is on the trunk. The answer under \"Decisions already made\" below says which to use.";
                    break;

                default:
                    yield return $"- {where}the runner could not enter the issue's branch ({entry.Problem}). The tree is on the trunk.";
                    break;
            }
        }

        // Not for a row that writes no git, which makes no commit to sign.
        if (!deniesGitWrites && signing is { } how && Signing(how) is { Length: > 0 } rule)
        {
            yield return "";
            foreach (var line in rule) yield return line;
        }

        yield return "";
    }

    /// <summary>
    /// What a session is to do about a commit it cannot sign, once the runner has
    /// asked git. A session cannot unlock a key and nobody is reading, so every
    /// row ends in a thing to do and none in a question.
    /// </summary>
    private static string[] Signing(CommitSigning how)
    {
        // The project's rule wins over the machine's: a project that wants only
        // signed commits is never told it may make an unsigned one.
        if (!how.Allows)
            return
            [
                "This project allows only signed commits. Never commit unsigned. If a commit cannot be signed,",
                "leave the work uncommitted, say so in a comment on the ticket, and stop. Do not ask.",
            ];

        switch (how.State)
        {
            case Hatch.Cli.Signing.Fails:
                return how.OldGit
                    ?
                    [
                        "Git on this machine cannot sign commits, and this project allows unsigned ones. This git is older",
                        "than 2.31, so it takes no override from the environment: commit with `git -c commit.gpgsign=false -c tag.gpgsign=false commit ...`.",
                        "Say \"committed unsigned\" in your closing comment. Do not ask.",
                    ]
                    :
                    [
                        "Commits here are unsigned: git on this machine cannot sign them, and this project allows it. Commit as",
                        "usual, say \"committed unsigned\" in your closing comment, and do not ask.",
                    ];

            case Hatch.Cli.Signing.Works:
                return
                [
                    "Git on this machine signs commits, and this project allows unsigned ones. If a commit still cannot be",
                    "signed, make it with `--no-gpg-sign`, say so in your closing comment, and do not ask.",
                ];

            default:
                return [];
        }
    }

    private static IEnumerable<string> Merge(BranchEntry entry)
    {
        switch (entry.Merge)
        {
            case MergeOutcome.NoOp:
                yield return "The trunk is already in it: nothing was merged.";
                break;

            case MergeOutcome.Clean:
                yield return $"The trunk was merged in cleanly and committed, so the branch is now at {entry.Head}. That merge is not pushed.";
                break;

            case MergeOutcome.Conflicted:
                yield return "**The merge of the trunk is in progress and has conflicts.** Conflicted files:";
                foreach (var file in entry.Conflicted) yield return $"  - {file}";
                yield return "Resolve them and commit the merge before you do anything else.";
                break;

            case MergeOutcome.Failed:
                yield return $"The trunk would not merge in ({entry.Problem}). Merge it yourself before you do anything else.";
                break;
        }
    }

    /// <summary>
    /// Whether this increment's destination is the board's implementation
    /// column - the only increment that is told to <c>hatch start</c>, since
    /// <c>start</c> moves a ticket into that column. The stored
    /// <c>isImplementation</c> flag is not read: on a stock board nothing is
    /// ticked and the column is measured, which the dispatch has already done
    /// in <see cref="WorkDto.FailStatusName"/>.
    /// </summary>
    internal static bool BoundForImplementation(WorkDto work) =>
        work.ToStatus is { } destination && work.FailStatusName is { } implementation
        && string.Equals(destination.Name, implementation, StringComparison.Ordinal);

    /// <summary>
    /// How far the session may change the title of the ticket in hand, by the
    /// level the board sent. Nothing for a board that sends none, or a level this
    /// build does not know, so the prompt reads as it did. A stand-in title the
    /// board made up may be replaced, unless the level is locked.
    /// </summary>
    private static IEnumerable<string> TitleWords(string? level, bool standIn)
    {
        string[] allowed = level switch
        {
            TitleLevels.RewriteName =>
            [
                "The title of this ticket is at level `rewrite`: you may give it a new title.",
            ],
            TitleLevels.TidyName =>
            [
                "The title of this ticket is at level `tidy`: you may fix its spelling,",
                "grammar and length, and it must stay recognisably as written.",
            ],
            TitleLevels.LockedName =>
            [
                "The title of this ticket is at level `locked`: change nothing about it. The",
                "API refuses a key's retitle.",
            ],
            _ => [],
        };

        if (allowed.Length == 0)
        {
            return [];
        }

        string[] holds = ["The level holds whatever the playbook above says."];
        string[] stand = standIn && level != TitleLevels.LockedName
            ? ["The board made this title up, so you may replace it."]
            : [];
        return [.. allowed, .. holds, .. stand, ""];
    }

    /// <summary>
    /// The part that is the same for every ticket: how to reach Hatch, what to
    /// do with a decision that is not the implementer's, and where the
    /// increment ends.
    /// </summary>
    internal static IEnumerable<string> Tail(
        string key, string to, string? issueUrl, IReadOnlyList<Checkouts.RepositoryLine>? repositories,
        string preApproval, string? sharedStory = null, bool sharesPullRequest = false,
        bool isCheck = false, string? failStatus = null, bool trunkLanding = false,
        bool asksReleaseNote = false, string? issueType = null, bool startsHere = false,
        bool deniesGitWrites = false, bool offersNoCode = true, string? releaseNoteFor = null,
        bool buildsPast = false, bool staysPut = false, WorkQuestionDto? answering = null,
        WorkChangeDto? changing = null, IReadOnlyList<string>? readmeAt = null, bool shaping = false,
        bool briefIsSpecification = false, string? titleLevel = null, bool titleStandIn = false,
        string? projectKey = null, bool writesCode = false, bool designs = false, bool splitting = false,
        bool? keysPickModels = null, bool hasChildren = false) =>
    [
        "## Reaching Hatch",
        "",
        $"Run these from the repository root{WhichRoot(repositories)}. The key is already in the environment.",
        // Where the brief is the Specification, `hatch show` prints the
        // person's text beside it, so it is no longer only the brief again.
        ..(briefIsSpecification
            ? Array.Empty<string>()
            : new[] { "The ticket above is the brief exactly as it stands - `hatch show` would only print it again." }),
        "",
        "```",
        $"hatch comments {key}          the comments alone, since the brief above is already current",
        ..(isCheck
            ? new[] { $"hatch verdict {key} pass|fail [\"findings\"]   record this check's own verdict" }
            : startsHere
                ? new[]
                {
                    $"hatch start {key}             move it to in progress",
                    $"hatch move {key} <column>     move it anywhere non-terminal",
                }
                : new[] { $"hatch move {key} <column>     move it anywhere non-terminal" }),
        $"hatch comment {key} \"...\"     write on the ticket",
        $"hatch ask {key} \"...\" --reason <why>   ask for a decision, and stop",
        $"hatch recuse {key} \"...\"      this runner cannot do this work - say why, and stop",
        "hatch install <id>[@version]   put a missing tool on this machine",
        ..(designs ? new[]
        {
            $"hatch designed {key}          the design is on the ticket and no question is open - end with this",
            $"hatch attachment add <file> --issue {key}   put a diagram or a longer document on the ticket",
        } : Array.Empty<string>()),
        ..(isCheck ? Array.Empty<string>() : new[]
        {
            $"hatch depends {key} <waited-on>   {key} cannot start until <waited-on> lands",
            $"hatch dangerous {key} \"why\"   flag it if running its work could destabilise the machine",
        }),
        ..(isCheck || projectKey is not { Length: > 0 }
            ? Array.Empty<string>()
            : new[] { $"hatch known-failure --project {projectKey}   list, add or retire this project's known failures" }),
        ..(!writesCode
            ? Array.Empty<string>()
            : new[] { projectKey is { Length: > 0 }
                ? $"hatch trunk --project {projectKey}   the trunk's builds, and who is fixing a failure"
                : "hatch trunk   the trunk's builds, and who is fixing a failure" }),
        $"hatch api GET /api/issues?parentKey={key}",
        "```",
        "",
        ..(!writesCode ? Array.Empty<string>() : new[]
        {
            "Before fixing a failure your change did not cause, run `hatch trunk`. Where it names an",
            "issue, leave the failure to that issue. Where the trunk's build is still running, ask",
            "again in a few minutes before starting a fix.",
            "",
        }),
        ..(isCheck ? Array.Empty<string>() : new[]
        {
            "Flag an issue with `hatch dangerous` when running its work is security testing,",
            "load testing, or crashing or hanging processes on purpose. Say why a runner's",
            "operator should think before running it (200 characters at most).",
            "",
        }),
        ..(isCheck || startsHere || answering is not null || changing is not null || designs || splitting ? Array.Empty<string>() : new[]
        {
            "Claiming is the marker that you have started. The ticket moves once, at the end.",
            "",
        }),
        "Filing issues, writing a Specification and setting dates all go through `api` -",
        "docs/hatch-planning.md has the shapes. Read it only if this increment",
        "files or reshapes work.",
        "",
        // Said on every prompt: a row a person edited may still ask for the
        // description, and these words reach a session whatever its row says.
        "The description is the person's. The API refuses a key's change to it, whatever",
        "the playbook above says, so write the Specification instead. If the playbook",
        "told you to write the description, say so in your comment.",
        "",
        ..TitleWords(titleLevel, titleStandIn),
        ..(isCheck ? Array.Empty<string>() : new[]
        {
            "When one issue cannot start until another lands, say so with",
            "`hatch depends <waiting> <waited-on>`, one call per edge. Filing issues in",
            "order does not order them.",
            "",
        }),
        ..(isCheck ? Array.Empty<string>() : PickingModels(keysPickModels)),
        ..HowItShouldRead,
        ..(deniesGitWrites ? NoPullRequest(key, designs, splitting)
            : trunkLanding ? Landing(key, readmeAt)
            : sharedStory is null ? PullRequest(key, issueUrl, sharesPullRequest ? issueType ?? "story" : null, offersNoCode)
            : SharedPullRequest(key, sharedStory, to, offersNoCode)),
        "## When you cannot decide",
        "",
        ..YoursToDecide(isCheck, issueType, key,
            splits: !isCheck && answering is null && changing is null && !shaping && !designs, hasChildren),
        "```",
        $"hatch ask {key} \"the question, in one sentence\" \\",
        "    --recommend \"The one you would take: what it means, and what it costs\" \\",
        "    --option \"The alternative: what it means, and what it costs\" \\",
        "    --reason <one of the five> --undo easy|hard --chore \\",
        "    --fallback \"The way round it: what it means, and what it costs\"",
        "```",
        "",
        "**Name the choices.** The operator presses an `--option`, so label it as a",
        "decision. Ask in prose only when the answer is open-ended. One call per question,",
        "then stop: the ticket waits.",
        "",
        "**Say what it needs.** Give `--undo` with every recommendation:",
        "`easy` is a person could reverse it in one change, and nothing outside the repository",
        "is touched; `hard` is anything else. Give `--chore` where taking it needs a person to",
        "do something: run a command by hand, make a secret, name the phones, sign in",
        "somewhere. Then name the option that goes on without a person with",
        "`--fallback \"Label: what it means\"`, or say there is none. It is never the recommended one.",
        "",
        "What the repository can answer, answer by reading the repository.",
        "",
        ..MachineFault(!deniesGitWrites && !trunkLanding && sharedStory is null),
        ..PreApproval(preApproval),
        "## Where this increment ends",
        "",
        ..(answering is not null ? AnsweringEnd(answering)
        : changing is not null ? ChangingEnd(key, changing)
        : designs ? DesignEnd(key, to)
        : splitting ? SplitEnd(key, to)
        : shaping ? ShapingEnd(key, to)
        : staysPut ? new[]
        {
            $"{key} stays in \"{to}\" when you stop. Only the operator moves work into a",
            "terminal column. A verdict on every capability (`hatch capability judge`)",
            "is this increment's work, and an increment that records none is recorded",
            "as having done nothing - so judge them, or ask, before you stop.",
        } : new[]
        {
            isCheck
                ? $"{key}'s session ends with a verdict, not a move: a pass sends it to \"{to}\", and a fail sends it to \"{failStatus}\"."
                : $"{key} should be in \"{to}\" when you stop, and no further.",
            "Only the operator moves work into a terminal column. An increment that",
            "leaves this ticket where it found it is recorded as having done nothing -",
            "so move it, or ask, before you stop.",
        }),
        "",
        "Do not edit playbooks. The API refuses it, and the refusal is deliberate:",
        "an agent that could widen its own instructions and its own budget is a loop",
        "with no end. If a playbook is wrong, propose the change instead:",
        "",
        "```",
        $"hatch api POST /api/playbook-proposals '{{ \"reason\": \"...\", \"issueKey\": \"{key}\", \"changes\": [{{ \"playbookId\": N, ... }}] }}'",
        "```",
        "",
        $"Say on {key} that it was proposed, and stop. A person applies it on the",
        "Playbooks page.",
        "",
        ..(asksReleaseNote && releaseNoteFor is null ? ReleaseNote(key, issueType) : Array.Empty<string>()),
        ..(releaseNoteFor is null ? Array.Empty<string>() : ReleaseNoteFor(key, releaseNoteFor)),
        ..(buildsPast ? new[]
        {
            "Name each question you built past, by its key and the option you built on, in your",
            "comment on the ticket and in the work-log summary, so the look back has something",
            "to read.",
            "",
        } : Array.Empty<string>()),
        "Last of all, say what you did, in a fenced block:",
        "",
        "```work-log",
        "A plain sentence saying what this session did, like a commit subject",
        "",
        "The summary, under 100 words. It leads with what landed.",
        "```",
        "",
        $"That block becomes the work log row for this session on {key}, beside",
        "what the session cost. Write it last, and write it once.",
    ];

    /// <summary>
    /// Whether the issue's project lets a session pick models, which the stock
    /// rows that make picks read. Nothing where an older board did not say.
    /// </summary>
    private static string[] PickingModels(bool? keysPickModels) => keysPickModels switch
    {
        true =>
        [
            "This project lets a session pick models: `hatch pick <key> --planning|--coding <model>[:<effort>]`.",
            "A key only sets or lowers one.",
            "",
        ],
        false => ["This project does not let a session pick models: send no pick.", ""],
        null => [],
    };

    /// <summary>
    /// How an answering increment ends. The key is the question's issue, which
    /// is not the ambition the prompt is about: the answer and the comment both
    /// go on the issue the question was asked on.
    /// </summary>
    private static string[] AnsweringEnd(WorkQuestionDto question) =>
    [
        "This increment answers a question and moves nothing. Answer only if the ambition's",
        "brief, its answered questions or the repository settles it:",
        "",
        "```",
        $"hatch answer {question.IssueKey} {question.QuestionId} \"<text>\"",
        "```",
        "",
        "The first line of the text is the decision. The lines after it say where you found it.",
        "",
        "If none of them settles it, say the context does not settle it, and stop:",
        "",
        "```",
        $"hatch comment {question.IssueKey} \"...\"",
        "```",
        "",
        "Move nothing, cut no branch, and open no pull request. Only the operator moves work",
        "into a terminal column.",
    ];

    /// <summary>
    /// How a design increment ends. The ticket stays in its column: the design
    /// goes on the ticket, <c>hatch designed</c> says it is done, and the next
    /// pass takes the issue's ordinary row. No move and no pull request.
    /// </summary>
    private static string[] DesignEnd(string key, string to) =>
    [
        $"{key} stays in \"{to}\" when you stop: this increment designs it, and does not move it.",
        "",
        "Put the design on the ticket - in the Specification, or as an attachment for",
        "anything longer. Once it is there and no question about it is open, end with:",
        "",
        "```",
        $"hatch designed {key}",
        "```",
        "",
        $"If a decision is not yours to make, ask it with `hatch ask {key} --reason <why>` and stop without",
        "running `hatch designed`: the board sends the ticket back to a design session",
        "once the question is answered.",
        "Only the operator moves work into a terminal column.",
    ];

    /// <summary>
    /// What a split increment is told: a person marked this ticket to be split at a question, and the session
    /// splits it there or says it will not. Who asked is read from the question the mark names, and is "a person"
    /// where the board did not send it.
    /// </summary>
    private static IEnumerable<string> SplitThis(WorkDto work)
    {
        var key = work.Issue.Key;
        var asked = work.Issue.SplitAskedQuestionId is { } id ? work.Questions.FirstOrDefault(q => q.Id == id) : null;
        var who = string.IsNullOrWhiteSpace(asked?.AskedBy) ? "a person" : asked.AskedBy;
        var when = work.Issue.SplitAskedAt is { } at ? $" on {Format.Stamp(at)}" : "";
        var words = work.Issue.SplitAskedQuestion ?? asked?.Body;

        yield return "## Split this ticket";
        yield return "";
        yield return $"{who} marked {key} to be split{when}, at this question:";
        yield return "";
        if (words is { Length: > 0 })
            foreach (var line in words.ReplaceLineEndings("\n").Split('\n')) yield return line;
        else
            yield return "(the board sent no words for it)";
        yield return "";
        yield return "This session splits the ticket where that question falls, or says why it will not. There is no";
        yield return "code to write, no pull request to open and no column to move it to: it ends in the column it began in.";
        yield return "";
        yield return "```";
        yield return $"hatch split {key} --plan                  what would move, and nothing is written";
        yield return $"hatch split {key} --waits-for \"which?\"    split, and park the blocked part on that question";
        yield return $"hatch split {key} --question <id>         ...or on a question already open";
        yield return $"hatch split {key} --not-alone \"why\"      decline: the ticket cannot be split, or what stays is not worth landing alone";
        yield return "```";
        yield return "";
        yield return $"Read `hatch split {key} --plan` first; `hatch split -h` has the flags, including the cut of one ticket";
        yield return "with nothing under it in two. A decline writes your reason on the ticket and takes the mark off; the";
        yield return "question stays open for the person.";
        yield return "";
    }

    /// <summary>
    /// How a split increment ends. The ticket stays in its column: it is split or declined, and nothing is
    /// moved and no pull request is opened.
    /// </summary>
    private static string[] SplitEnd(string key, string to) =>
    [
        $"{key} stays in \"{to}\" when you stop: this increment splits it, or declines to, and does not move it.",
        "",
        "End by doing one of the two:",
        "",
        "```",
        $"hatch split {key} ...                 split it, as the section above says",
        $"hatch split {key} --not-alone \"why\"   decline, and say why",
        "```",
        "",
        $"If a decision is not yours to make, ask it with `hatch ask {key} --reason <why>` and stop without",
        "splitting or declining. An increment that does neither is recorded as having done nothing.",
        "Only the operator moves work into a terminal column.",
    ];

    /// <summary>
    /// How a shaping increment ends: the calls it makes, in the order it makes
    /// them. It cuts no branch and opens no pull request - the row denies
    /// <c>git push</c>, and the branch and pull-request sections follow that.
    /// </summary>
    private static string[] ShapingEnd(string key, string to) =>
    [
        $"{key} should be in \"{to}\" when you stop. End with these calls, in this order:",
        "",
        "```",
        $"hatch capability list {key}   the rows already on the draft",
        $"hatch capability add {key} \"<statement>\" --how \"<how to tell>\" --name \"<short name>\"   once for each row missing",
        $"hatch capability edit {key} <id> --statement \"...\" --how \"...\" --name \"...\"   once for each row to change",
        $"hatch ask {key} \"...\" --reason <why> --recommend \"...\" --option \"...\"   once for each question",
        $"hatch api PUT /api/issues/{key}/dreams '{{\"dreamIds\":[...]}}'   the dreams you drew on",
        $"hatch move {key} \"{to}\"",
        "```",
        "",
        "Only the operator moves work into a terminal column. An increment that",
        "leaves this ticket where it found it is recorded as having done nothing -",
        "so move it, or ask, before you stop.",
    ];

    /// <summary>
    /// How a change increment ends: one outcome for every epic it was sent to
    /// weigh, and nothing moved, filed or pushed. The key is the ambition's own,
    /// which is the ticket the change is on.
    /// </summary>
    private static string[] ChangingEnd(string key, WorkChangeDto change) =>
    [
        "This increment works out a change and moves nothing. Record one outcome for every epic",
        "listed above, whatever it is:",
        "",
        "```",
        ..change.Epics.Select(e =>
            $"hatch change outcome {key} {e.Key} carries_on|not_touched|serves_nothing \"<why>\" --change {change.Id}"),
        "```",
        "",
        "`carries_on` says the epic still stands, and the change asks something new of it.",
        "`not_touched` says the change leaves the epic as it is.",
        "`serves_nothing` says that, with the change, the epic no longer serves any capability.",
        "Say why in a sentence that names what in the change decided it.",
        "",
        "For an epic that carries on, also comment on it with what the change now asks of it:",
        "",
        "```",
        "hatch comment <epic> \"...\"",
        "```",
        "",
        "An epic that serves nothing is shelved by a person, not by this session.",
        "",
        "Move nothing, file nothing, cut no branch, and open no pull request. Only the operator",
        "moves work into a terminal column.",
    ];

    /// <summary>
    /// How a title, a summary, a comment and a work-log title should read. The
    /// same for every prompt, whatever the playbook row says, and kept to the
    /// plainest text in the tail: a session mirrors the register it is given.
    /// The rules are the ones in the issues docs page, quoted shorter.
    /// </summary>
    private static readonly string[] HowItShouldRead =
    [
        "## How it should read",
        "",
        "A person reads a ticket before anything else. Write what you file for them.",
        "",
        "- A title is a handful of words that name the thing. Five is plenty.",
        "- A story opens with one sentence: who gets what once it lands.",
        "- An epic opens with a short summary, before any heading.",
        "- A comment leads with the outcome. The sha and branch follow.",
        "- Sentences are short and say who does what. No coined names. Spell out an acronym once.",
        "",
        "The work-log title at the end says what you did, as a commit subject does.",
        "",
    ];

    /// <summary>
    /// What a ticket of this type is cut into: a work ticket takes work tickets, and
    /// every other type that takes children is cut into tasks.
    /// </summary>
    private static string ChildNoun(string? issueType) => issueType == "work" ? "work tickets" : "tasks";

    /// <summary>
    /// When to split and when to ask, for a session on a ticket that takes a cut. A ticket
    /// with anything under it is told only the first form: a cut is refused on it, and
    /// <c>--plan</c> on a childless ticket draws a cut.
    /// </summary>
    private static string[] SplitOrAsk(string? issueType, string key, bool hasChildren)
    {
        var lines = new List<string>
        {
            "Ask when a person could settle it from the Ballot. Split when the answer needs",
            "something outside the board (a contract, an account, another company), or a",
            "person said \"not now\", and the rest is worth landing alone. If nothing would be, ask:",
            $"the question holds the ticket. Large work needs neither: file {ChildNoun(issueType)}. A blocked",
        };
        if (hasChildren)
            lines.Add("ticket under an epic: `hatch split <key> --waits-for \"which?\"`. See `hatch split -h`.");
        else
        {
            lines.Add("ticket under an epic: `hatch split <key> --waits-for \"which?\"`. Part of this one:");
            lines.Add($"`hatch split {key} --plan`, then `hatch split -h`.");
        }
        lines.Add("");
        return [.. lines];
    }

    /// <summary>
    /// What a session decides for itself, said before it is told how to ask. An
    /// open question stops the ticket until a person answers, so a question the
    /// session could have settled costs hours of a stopped ticket and buys
    /// nothing. The never-ask list is the calls sessions kept asking and people
    /// kept settling the same way. A check files nothing and orders nothing, so
    /// it is not told to.
    /// </summary>
    private static string[] YoursToDecide(
        bool isCheck, string? issueType, string key, bool splits, bool hasChildren) =>
    [
        "Most calls are yours. Ask only when the brief, the ticket's answers and the",
        "repository leave it open and one reason holds, given as `--reason`: `user-sees`",
        "(a user sees it), `money`, `privacy-law`, `hard-to-undo` (once merged),",
        "`person-only` (a device check, a secret, shelving a ticket). If none fits, the",
        "decision is yours: take the option you would recommend and say which and why in",
        "your comment.",
        "",
        ..(splits ? SplitOrAsk(issueType, key, hasChildren) : Array.Empty<string>()),
        "Decide the rest - how it is built, an internal name, a time limit, which branch,",
        "a small breakage - and give the decision and why in one line of your comment.",
        "Never ask for more than an earlier answer gave: write what is recorded. Never",
        "wait on a person the work can go on without: go on, and say what was left out.",
        ..(isCheck ? Array.Empty<string>() : new[]
        {
            "Never ask whether to wait for another ticket: use `hatch depends`. Where part",
            "of the work needs a key, site, file or device only another runner or a person has, land the rest",
            $"and file that part as a {(issueType == "work" ? "work ticket" : "task")}, human work if only a person can do it, even where",
            "the Specification says to ask, unless it is the point.",
        }),
        "",
    ];

    /// <summary>
    /// What a session is told about its own machine: a tool or a sign-in this runner lacks is
    /// not a question for the operator. The <c>hatch pr</c> sentence is said only where the
    /// prompt has a pull request to open.
    /// </summary>
    private static string[] MachineFault(bool opensPullRequest) =>
    [
        "A tool or a sign-in this runner lacks is not a decision, so do not ask about it.",
        ..(opensPullRequest
            ? new[]
            {
                "To open a pull request, use `hatch pr` with a title and a body: where this runner",
                "cannot open it, it leaves the text on the ticket, and another runner does.",
            }
            : Array.Empty<string>()),
        "Where the work itself needs a tool this runner lacks, run `hatch install <id>@<version>`",
        "first, using the version in `.hatch/dependencies.json` on the trunk, or `global.json`",
        "for a .NET pin, then carry on. It names the folder it used: put that folder first on",
        "your own `PATH` (and `DOTNET_ROOT` for dotnet).",
        "",
        "Where it refuses, or the id has no recipe, use `hatch recuse` with the reason,",
        "quoting the sentence it printed - a reason is at most 200 characters, trim the quote.",
        "",
        "Where the work needs something else this runner lacks, use `hatch recuse`",
        "with the reason. `hatch ask` stays for a choice between named things.",
        "",
        "To end a process that hung, end the one you started, by its id: `taskkill /F /PID <id>`",
        "on Windows, `kill <id>` elsewhere. Never end every process with a program's name -",
        "`taskkill /IM`, `pkill`, `killall` - since that ends the operator's own windows and",
        "programs too.",
        "",
        "If you start a browser yourself, not through a test driver or hatch render, pass",
        "--use-mock-keychain so macOS does not ask for the login keychain password, and",
        "close it when the check ends, even when the check fails.",
        "",
    ];

    /// <summary>
    /// The section told to a session on an express or pre-approved ticket, or
    /// nothing at all - every ticket on a stock board. Express names the one
    /// thing that follows from it; pre-approved names the one thing that
    /// follows from that, past what express already says.
    /// </summary>
    private static IEnumerable<string> PreApproval(string level) => level switch
    {
        PreApprovalLevels.ExpressName =>
        [
            "## This ticket is express",
            "",
            "Two things follow. Where this issue stands in a column marked *Express",
            "skips*, the loop carries it on to the next column itself, without a person",
            "reading it first - no session runs and nothing is spent. An unanswered",
            "question is what stops that: anything that needs a person's eye is asked,",
            "not assumed, the same as it would be on any other ticket.",
            "",
        ],
        PreApprovalLevels.PreApprovedName =>
        [
            "## This ticket is pre-approved",
            "",
            "One thing follows, past what express already does: once this ticket is in",
            "review with a pull request recorded, and that pull request is green and",
            "current, the loop merges it itself, with nobody reading the diff first.",
            "Read your own diff before you open the pull request, the way the reviewer",
            "would have - that is the only reading it gets.",
            "",
        ],
        _ => [],
    };

    /// <summary>
    /// The ask handed to a session carrying a parentless issue into review, in
    /// the words HA-659's acceptance criterion settled on - a feature
    /// announcement for an epic, one line and no body for anything else.
    /// </summary>
    private static string[] ReleaseNote(string key, string? issueType) => issueType == "epic"
        ?
        [
            $"{key} is an epic, so write its release note too, as a feature announcement:",
            "",
            "```release-note",
            "One sentence announcing what shipped.",
            "",
            "A short paragraph beneath it, which may link into the docs as",
            "`/docs/...` - a path, never an origin.",
            "```",
            "",
            "It shows on the changelog and the issue page, where a person may edit or correct",
            "it. The last such block wins, and writing none is fine - the changelog then falls",
            "back to the title.",
            "",
        ]
        :
        [
            $"{key} is moving into review, so write its release note too: one line, no body.",
            "",
            "```release-note",
            "One sentence a user would read in a changelog.",
            "```",
            "",
            "It shows on the changelog and the issue page, where a person may edit or correct",
            "it. The last such block wins, and writing none is fine - the changelog then falls",
            "back to the title.",
            "",
        ];

    /// <summary>
    /// The ask handed to a changelog task's session for the issue it was filed
    /// for, when that issue has no release note. The fence line names the
    /// issue, so the runner puts the block to it and not to the task. The type
    /// of the delivered issue is not on the work, so both shapes are worded.
    /// </summary>
    private static string[] ReleaseNoteFor(string key, string delivered) =>
    [
        $"{delivered} has no release note, so write one for it before you run the command, as a customer would read it.",
        "If it is an epic, write a sentence announcing what shipped, and a short paragraph beneath it.",
        "Anything else is one line, no body. Name the issue on the fence line:",
        "",
        $"```release-note {delivered}",
        "One sentence a user would read in a changelog.",
        "```",
        "",
        $"The loop puts that block to {delivered}, not to {key}. It shows on the changelog and the",
        "issue page, where a person may edit or correct it. The last such block wins.",
        "",
    ];

    /// <summary>
    /// Which checkout "the repository root" means, said only once there is more
    /// than one in play - with exactly one, the sentence is already unambiguous.
    /// </summary>
    private static string WhichRoot(IReadOnlyList<Checkouts.RepositoryLine>? repositories) =>
        repositories is { Count: > 1 } list
            ? $" - {list.First(r => r.Primary).Remote}'s checkout, not the others named above"
            : "";

    /// <summary>
    /// Where the model and effort being spawned on came from, when the playbook
    /// row did not name them: the issue's own override, a pick that lowered it,
    /// or both. Null when neither, and on a board older than
    /// <see cref="WorkDto.ModelChoice"/>.
    /// </summary>
    /// <remarks>
    /// The server has already folded the override and the pick into the playbook
    /// it hands back, so the playbook's model is the value that won and there is
    /// nothing here to decide. A value is spoken for only where the one being
    /// spawned on equals the playbook's, so a <c>--model</c> or <c>--effort</c>
    /// flag naming something else claims nothing.
    /// </remarks>
    public static string? OverrideLine(WorkDto work, string model, string effort)
    {
        if (work.ModelChoice is not { } choice) return null;

        var which = Spoken(work, choice, ModelSources.Override, model, effort);
        var chose = which.Length == 0 ? null : $"{which} from {work.Issue.Key}, not the playbook";
        var picked = PickLine(work, model, effort);

        return chose is null ? picked : picked is null ? chose : $"{chose}; {picked}";
    }

    /// <summary>
    /// The pick that lowered what is being spawned on, who set it and what the
    /// playbook row named for the lowered fields. Null where no pick did.
    /// </summary>
    public static string? PickLine(WorkDto work, string model, string effort)
    {
        if (work.ModelChoice is not { PickSide: { } side } choice) return null;

        var which = Spoken(work, choice, ModelSources.Pick, model, effort);
        if (which.Length == 0) return null;

        var by = choice.PickBy is { Length: > 0 } setter ? $", set by {setter}" : "";
        var named = new[]
        {
            which.StartsWith("model", StringComparison.Ordinal) ? choice.RowModel : null,
            which.EndsWith("effort", StringComparison.Ordinal) ? choice.RowEffort : null,
        };

        return $"{which} lowered by {work.Issue.Key}'s {side} pick{by} - the playbook names {string.Join(", ", named.OfType<string>())}";
    }

    /// <summary>"model", "effort", "model and effort" or nothing: which of the two came from <paramref name="source"/> and is being spawned on.</summary>
    private static string Spoken(WorkDto work, WorkModelChoiceDto choice, string source, string model, string effort)
    {
        var spoken = new List<string>(2);
        if (choice.ModelFrom == source && work.Playbook?.Model == model) spoken.Add("model");
        if (choice.EffortFrom == source && work.Playbook?.Effort == effort) spoken.Add("effort");

        return string.Join(" and ", spoken);
    }

    /// <summary>
    /// Which playbook spoke for this move, and whose it was - a board-wide
    /// row, the issue's own project's row, or a row read off that project's
    /// own repo-sourced file. Null exactly when nothing matched, which never
    /// reaches a caller that has already refused the move. Whenever
    /// <see cref="WorkDto.PlaybookFile"/> is set, the trunk and a short sha of
    /// the copy the dispatch was judged against is appended, regardless of
    /// which of the three sources matched.
    /// </summary>
    public static string? PlaybookLine(WorkDto work)
    {
        if (work.Playbook is not { } playbook) return null;

        var line = playbook.Source switch
        {
            "project" => $"playbook: {playbook.ProjectKey}'s own",
            "file" => $"playbook: {playbook.ProjectKey}'s own file",
            _ => "playbook: board-wide",
        };

        return work.PlaybookFile is { } file ? $"{line} on {file.Trunk} at {Short(file.Sha)}" : line;
    }

    /// <summary>The first 7 characters of a sha, for a dry-run line - unchanged where it is shorter.</summary>
    private static string Short(string sha) => sha.Length > 7 ? sha[..7] : sha;

    /// <summary>
    /// What a task on its story's branch is told in place of the pull request
    /// section: not to open one, and why. The story's closeout is what opens it.
    /// </summary>
    private static string[] SharedPullRequest(string key, string story, string to, bool offersNoCode = true) =>
    [
        "## No pull request from this ticket",
        "",
        $"Do not open a pull request for {key}, and do not run `hatch pr {key}`. {story}'s branch",
        "carries every task's work, and one pull request - titled with the story's key, not",
        $"this ticket's - is opened for it once its tasks are all pushed. Push your commits to the",
        $"branch above, then move {key} to \"{to}\": it waits there, with nothing of its own to",
        "merge, until the story's pull request does.",
        "",
        .. offersNoCode ? NoCodeDeclaration(key) : NothingToDeclare(key),
    ];

    /// <summary>
    /// What a session is told in place of the pull request section, on a
    /// project that lands work straight on the trunk: never to open one, and
    /// how the work gets there instead. <paramref name="readmeAt"/> names each
    /// checkout whose trunk copy of <c>.hatch/README.md</c> is missing or old,
    /// asking the session to bring it current in the same commit as its work.
    /// </summary>
    private static string[] Landing(string key, IReadOnlyList<string>? readmeAt = null) =>
    [
        "## Landing on the trunk",
        "",
        $"This project lands on the trunk, so there is no pull request to open for {key}.",
        "When the work is green:",
        "",
        "```",
        "git pull --no-rebase origin <trunk>",
        "```",
        "",
        "A merge, explicitly never a rebase. Run the build and tests again if that merge",
        "brought anything in, then:",
        "",
        "```",
        "git push origin <trunk>",
        "```",
        "",
        "If the push is refused because somebody else landed first, pull and push again -",
        readmeAt is { Count: > 0 }
            ? "never force it."
            : "never force it. Once the work is on origin's trunk, for each repository:",
        "",
        ..ReadmeParagraph(readmeAt),
        ..(readmeAt is { Count: > 0 } ? new[] { "Once the work is on origin's trunk, for each repository:", "" } : Array.Empty<string>()),
        "```",
        $"hatch landed {key} <sha>",
        "```",
        "",
        "and write the comment with the sha, the way every landed ticket does. The",
        "increment is not finished until the landing is recorded - \"## Where this",
        $"increment ends\" below still names review as where {key} stops.",
        "",
    ];

    /// <summary>
    /// The paragraph asking a trunk-landing session to bring <c>.hatch/README.md</c>
    /// current, before its last commit - empty where <paramref name="readmeAt"/>
    /// names no checkout, so the surrounding prompt is unchanged.
    /// </summary>
    private static string[] ReadmeParagraph(IReadOnlyList<string>? readmeAt)
    {
        if (readmeAt is not { Count: > 0 }) return [];

        var lines = new List<string>();

        if (readmeAt.Count == 1)
        {
            lines.Add($"In {readmeAt[0]}, the trunk's copy of `.hatch/README.md` is missing or older than the");
            lines.Add("one this build ships. Before your last commit there, run:");
        }
        else
        {
            lines.Add("In each of these checkouts, the trunk's copy of `.hatch/README.md` is missing or");
            lines.Add("older than the one this build ships. Before your last commit in each, run:");
            lines.Add("");
            lines.AddRange(readmeAt.Select(path => $"- {path}"));
        }

        lines.Add("");
        lines.Add("```");
        lines.Add("hatch readme --file");
        lines.Add("```");
        lines.Add("");
        lines.Add("It writes `.hatch/README.md`, a short note for an agent new to Hatch. If it prints");
        lines.Add("`written .hatch/README.md`, commit that file in the same commit as your work. If it");
        lines.Add("prints `unchanged .hatch/README.md`, there is nothing to commit.");
        lines.Add("");
        lines.Add("Never commit it on its own. With no other work to land, leave it out. This is asked");
        lines.Add("for, not required: a session that skips it is asked again next time.");
        lines.Add("");

        return lines.ToArray();
    }

    /// <summary>
    /// What a session on a row that denies git writes is told in place of the
    /// pull request section: there is nothing to push, so nothing to open one
    /// on, and the playbook above already says not to try.
    /// </summary>
    private static string[] NoPullRequest(string key, bool designing = false, bool splitting = false) =>
        splitting
            ?
            [
                "## No pull request from this row",
                "",
                $"This row splits {key}, or says it will not, so there is nothing for it to push and nothing",
                "to open a pull request on. Do not cut a branch, do not push, and do not run",
                $"`hatch pr {key}`.",
                "",
            ]
        : designing
            ?
            [
                "## No pull request from this row",
                "",
                $"This row designs {key}, so there is nothing for it to push and nothing to open a pull",
                "request on. The design goes on the ticket, not in a commit: write it into the",
                $"Specification, or put a longer document there with `hatch attachment add <file> --issue {key}`.",
                $"Do not cut a branch, do not push, and do not run `hatch pr {key}`.",
                "",
            ]
            :
            [
                "## No pull request from this row",
                "",
                $"This row's playbook denies git writes, so there is nothing for {key} to push and nothing",
                "to open a pull request on. Judge and file, the way the playbook above says: do not cut a",
                $"branch, do not push, and do not run `hatch pr {key}`.",
                "",
            ];

    /// <summary>
    /// What to write into a pull request, if this increment opens one. The link
    /// is only ever an absolute http(s) one; without it the first line is the
    /// bare key, and the session is told not to make a link up.
    /// </summary>
    private static string[] PullRequest(string key, string? issueUrl, string? sharedType = null, bool offersNoCode = true)
    {
        var linked = Uri.TryCreate(issueUrl, UriKind.Absolute, out var url)
            && url.Scheme is "http" or "https";

        return
        [
            "## Opening a pull request",
            "",
            .. sharedType is not null
                ?
                [
                    $"This {sharedType}'s tasks share its branch, and none of them opens a pull request of its",
                    $"own. If this increment is the {sharedType}'s closeout - its tasks are pushed to the branch",
                    "above - the one pull request for all of them is yours to open, on that branch,",
                    "unless `hatch pr` on this ticket already names one.",
                    "",
                ]
                : Array.Empty<string>(),
            "Open one before this increment ends, if it pushes any commit meant for a person to",
            "review - the branch section above says which kind of increment this is. Name the",
            "ticket in two places.",
            "",
            $"- **Title:** `{key} ` and then the subject in the usual house style, `Area: what",
            $"  changed, as a sentence`. No brackets and no second colon: `{key} Auth: the first",
            "  Admin`, not `[" + key + "] Auth: …` or `" + key + ": Auth: …`.",
            "- **First line of the description:** exactly this, and nothing else on the line,",
            "  followed by a blank line and then the summary.",
            "",
            "```",
            linked ? $"[{key}]({issueUrl})" : key,
            "```",
            "",
            linked
                ? "Use that line as given. Never write a relative link."
                : "No link to the ticket is available, so the line is the bare key. Do not make a link up, and never write a relative one.",
            "",
            $"Open it with `hatch pr {key} --title \"{key} Area: what changed\" --body-file <path>`, the body",
            "written to a file first, or `-` for standard input. Push the branch first. It opens the pull",
            "request and records it on the ticket.",
            "`hatch pr` also writes the ticket's chain into the pull request's body, for a board that receives it.",
            "When it says the pull request is written and waits, the forge could not open it from here and a",
            "runner that can will: carry on, move the ticket, and ask nothing.",
            .. sharedType is null
                ?
                [
                    $"Record it on this ticket's own key, `hatch pr {key} <url>`. A plan on the ticket that names",
                    "another ticket for the pull request, a parent story for instance, does not change that.",
                    $"A pull request opened another way is recorded the same way, with `hatch pr {key} <url>`.",
                ]
                : new[] { $"A pull request opened another way is recorded with `hatch pr {key} <url>`." },
            "",
            .. offersNoCode ? NoCodeDeclaration(key) : NothingToDeclare(key),
        ];
    }

    /// <summary>
    /// What a session is told when its increment changed nothing in the tree: there is
    /// no pull request to open, so it says so rather than pushing an empty branch. One
    /// constant for the pull request section and the shared-branch one, so a test can
    /// assert both. A task on its story's branch declares too, and then does not wait on
    /// the story's pull request. (<c>Landing</c> is left out: the declaration is the
    /// review column's, and a trunk-landing project has no review.)
    /// </summary>
    private static string[] NoCodeDeclaration(string key) =>
    [
        "If this increment changed nothing in the tree - a measurement, an investigation, a",
        "finding that is the comment - there is no pull request to open. Say so instead:",
        "",
        "```",
        $"hatch pr {key} --none \"<one line: what this increment produced, and where it is>\"",
        "```",
        "",
        "Do not push an empty branch to stand in for one: a branch with nothing on it is a",
        "branch the board has to second-guess.",
        "",
    ];

    /// <summary>
    /// What a session on an increment bound left of review is told in place of
    /// <see cref="NoCodeDeclaration"/>: there is no review column to declare
    /// into, so say what was found in the comment instead of running
    /// <c>hatch pr --none</c>.
    /// </summary>
    private static string[] NothingToDeclare(string key) =>
    [
        "If this increment changed nothing in the tree, there is no pull request to open for",
        $"{key} and nothing to declare: the declaration is for an increment that ends in review,",
        "and this one does not. Say what it found in the comment instead.",
        "",
        "Do not push an empty branch to stand in for one: a branch with nothing on it is a",
        "branch the board has to second-guess.",
        "",
    ];
}
