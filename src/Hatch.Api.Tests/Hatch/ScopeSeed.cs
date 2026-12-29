using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Two boards and a list, with a row in every table the scope filters, shared
/// by the in-memory and the Postgres lane so both read one set of expectations.
/// </summary>
/// <remarks>
/// Project A and project B each own two issues and one of everything that hangs
/// off an issue. A playbook, a dream and an attachment with no project stand
/// beside them, and so do three repositories: one bound by A, one by B, and
/// one bound by both. The second issue of each project hangs under the first
/// of the other, so each has a parent and a child the other cannot see.
///
/// <para>The list (<see cref="ListSeed"/>) is a project of kind <c>list</c>, made
/// last so it has the highest id. It gets the same rows a board does, and its
/// own playbook, dream, attachment, finding and two proposals. A list ignores
/// scope, so no caller counts any of them until
/// <see cref="RequestScope.AllowedLists"/> names it: that is what
/// <see cref="Probe.OfList"/> counts.</para>
/// </remarks>
internal sealed record ScopeSeed(int ProjectA, int ProjectB, long IssueA, long IssueB, long DreamA, long DreamB, long PitchA, long PitchB, long CapabilityA, long CapabilityB, long AreaA, long AreaB, ScopeSeed.ListSeed List)
{
    public const string CanonicalA = "host/a";
    public const string CanonicalB = "host/b";
    public const string CanonicalShared = "host/shared";

    /// <summary>The one repository the list binds. No board binds it.</summary>
    public const string CanonicalList = "host/list";

    /// <summary>What the list holds that a probe or a route needs to name.</summary>
    public sealed record ListSeed(int Project, long Issue, long Dream, int Playbook, int[] Proposals, long Finding, Guid Attachment);

    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch;

    /// <summary>One filtered table and what each kind of caller should count in it.</summary>
    public sealed record Probe(string Name, Func<HatchContext, Task<int>> Count, int All, int OfOneProject, int OfNone)
    {
        /// <summary>
        /// What a bounded caller holding both projects counts: everything, bar a
        /// row that belongs to nobody, which only an unbounded caller reads.
        /// </summary>
        public int OfBoth { get; init; } = All;

        /// <summary>
        /// The list's own rows, which no caller counts until the request is let
        /// through to it - an unbounded caller included, and so not in
        /// <see cref="All"/>.
        /// </summary>
        public int OfList { get; init; } = 1;
    }

    /// <summary>
    /// Every table that carries a filter. <c>OfOneProject</c> is what a caller
    /// scoped to project A counts, <c>OfNone</c> what a caller scoped to nothing
    /// counts - not zero where a row belongs to no project.
    /// </summary>
    public static readonly IReadOnlyList<Probe> Probes =
    [
        new("Projects", db => db.Projects.CountAsync(), 2, 1, 0),
        // Two issues each, the list's included.
        new("Issues", db => db.Issues.CountAsync(), 4, 2, 0) { OfList = 2 },
        new("ProjectRepositories", db => db.ProjectRepositories.CountAsync(), 4, 2, 0),
        new("ProjectMembers", db => db.ProjectMembers.CountAsync(), 2, 1, 0),
        new("ProjectLogos", db => db.ProjectLogos.CountAsync(), 2, 1, 0),
        new("ProjectReportNotes", db => db.ProjectReportNotes.CountAsync(), 2, 1, 0),
        new("ProjectKnownFailures", db => db.ProjectKnownFailures.CountAsync(), 2, 1, 0),
        new("SecondTries", db => db.SecondTries.CountAsync(), 2, 1, 0),
        new("Playbooks", db => db.Playbooks.CountAsync(), 3, 2, 1),
        new("Dreams", db => db.Dreams.CountAsync(), 3, 2, 1),
        // Two pitches each: the one a seed link starts from, and the seed it points at.
        new("Pitches", db => db.Pitches.CountAsync(), 4, 2, 0) { OfList = 0 },
        new("PitchSeeds", db => db.PitchSeeds.CountAsync(), 2, 1, 0) { OfList = 0 },
        new("ScreeningPitches", db => db.ScreeningPitches.CountAsync(), 2, 1, 0) { OfList = 0 },
        new("PitchVerdicts", db => db.PitchVerdicts.CountAsync(), 2, 1, 0) { OfList = 0 },
        new("Attachments", db => db.Attachments.CountAsync(), 3, 2, 1),
        new("Comments", db => db.Comments.CountAsync(), 2, 1, 0),
        new("IssueEvents", db => db.IssueEvents.CountAsync(), 2, 1, 0),
        new("WorkLog", db => db.WorkLog.CountAsync(), 2, 1, 0),
        new("MergeChecks", db => db.MergeChecks.CountAsync(), 2, 1, 0),
        new("BuildChecks", db => db.BuildChecks.CountAsync(), 2, 1, 0),
        new("Landings", db => db.Landings.CountAsync(), 2, 1, 0),
        new("Verdicts", db => db.Verdicts.CountAsync(), 2, 1, 0),
        new("Contributions", db => db.Contributions.CountAsync(), 2, 1, 0),
        new("RunnerOmissions", db => db.RunnerOmissions.CountAsync(), 2, 1, 0),
        new("Dependencies", db => db.Dependencies.CountAsync(), 2, 1, 0),
        new("DreamThreads", db => db.DreamThreads.CountAsync(), 2, 1, 0),
        new("DreamRemands", db => db.DreamRemands.CountAsync(), 2, 1, 0),
        // Two each: one an ambition drives (its project on the ambition alone) and one on the project alone.
        new("Capabilities", db => db.Capabilities.CountAsync(), 4, 2, 0) { OfList = 2 },
        new("ProjectEvents", db => db.ProjectEvents.CountAsync(), 2, 1, 0),
        new("Areas", db => db.Areas.CountAsync(), 2, 1, 0),
        new("CapabilityLinks", db => db.CapabilityLinks.CountAsync(), 2, 1, 0),
        new("AreaShapings", db => db.AreaShapings.CountAsync(), 2, 1, 0) { OfList = 0 },
        new("CapabilityVerdicts", db => db.CapabilityVerdicts.CountAsync(), 2, 1, 0),
        new("ChangeOutcomes", db => db.ChangeOutcomes.CountAsync(), 2, 1, 0),
        new("ChangelogTasks", db => db.ChangelogTasks.CountAsync(), 2, 1, 0),

        // Five proposals: one on each project's issue, two with no issue that
        // edit a project playbook and a global one, and one with neither - nobody's,
        // so a bounded caller never reads it.
        //
        // The list adds two: one on its issue and one on its playbook, each
        // carrying a change.
        new("PlaybookProposals", db => db.PlaybookProposals.CountAsync(), 5, 3, 1) { OfBoth = 4, OfList = 2 },
        new("PlaybookProposalChanges", db => db.PlaybookProposalChanges.CountAsync(), 4, 3, 1) { OfList = 2 },

        // Three canonicals: A's, B's and one both bind. The list has no row in
        // this table or the three below: an unbounded caller reads them for a
        // repository only a list binds (the filter keeps Unbounded outside its
        // Any), so a row here would count in All and not in OfList.
        new("TrunkBuilds", db => db.TrunkBuilds.CountAsync(), 3, 2, 0) { OfList = 0 },

        // One open finding per project. A finding that names no project is
        // nobody's, and the seed holds none.
        new("GooseFindings", db => db.GooseFindings.CountAsync(), 2, 1, 0),
        new("PlaybookFiles", db => db.PlaybookFiles.CountAsync(), 3, 2, 0) { OfList = 0 },
        new("DependencyFiles", db => db.DependencyFiles.CountAsync(), 3, 2, 0) { OfList = 0 },
        new("ChangelogFiles", db => db.ChangelogFiles.CountAsync(), 3, 2, 0) { OfList = 0 },
    ];

    /// <summary>A context that belongs to a request whose scope resolved to <paramref name="visible"/>, and that no list reaches.</summary>
    public static HatchContext Request(DbContextOptions<HatchContext> options, VisibleProjects? visible) =>
        Request(options, visible, []);

    /// <summary>The same, let through to <paramref name="lists"/>.</summary>
    public static HatchContext Request(DbContextOptions<HatchContext> options, VisibleProjects? visible, IEnumerable<int> lists)
    {
        var request = new RequestScope(new FixedAccessor(new DefaultHttpContext()))
        {
            Current = visible,
            AllowedLists = lists.ToHashSet(),
        };
        return new HatchContext(options, request);
    }

    public static VisibleProjects Only(params int[] ids) => new(false, ids.ToHashSet());

    public static async Task<ScopeSeed> SeedAsync(HatchContext db)
    {
        var todo = new EfHatchStatus { Name = "todo", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "done", SortOrder = 90, IsTerminal = true };
        db.AddRange(todo, done);

        var a = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = At };
        var b = new EfHatchProject { Key = "BBB", Name = "B", CreatedAt = At };
        db.AddRange(a, b);
        await db.SaveChangesAsync();

        // The list is made after both boards so it has the highest id.
        var list = new EfHatchProject { Key = "LLL", Name = "L", Kind = global::Hatch.Contracts.ProjectKinds.List, CreatedAt = At };
        db.Projects.Add(list);
        await db.SaveChangesAsync();

        var playbookA = Playbook(todo, done, a.Id);
        var playbookB = Playbook(todo, done, b.Id);
        var playbookGlobal = Playbook(todo, done, null);
        var playbookList = Playbook(todo, done, list.Id);
        db.AddRange(playbookA, playbookB, playbookGlobal, playbookList);

        var dreamA = new EfHatchDream { Body = "dream a", Author = "test", CreatedAt = At, UpdatedAt = At, ProjectId = a.Id };
        var dreamB = new EfHatchDream { Body = "dream b", Author = "test", CreatedAt = At, UpdatedAt = At, ProjectId = b.Id };
        var dreamGlobal = new EfHatchDream { Body = "dream", Author = "test", CreatedAt = At, UpdatedAt = At };
        var dreamList = new EfHatchDream { Body = "dream l", Author = "test", CreatedAt = At, UpdatedAt = At, ProjectId = list.Id };
        db.AddRange(dreamA, dreamB, dreamGlobal, dreamList);

        // A pitch is put to a board and a list holds none.
        var pitchA = Pitch(a.Id);
        var pitchB = Pitch(b.Id);
        var seedA = Pitch(a.Id);
        var seedB = Pitch(b.Id);
        seedA.SourceKind = seedB.SourceKind = PitchSourceKinds.Outside;
        db.AddRange(pitchA, pitchB, seedA, seedB);
        db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = 0, Pitch = pitchA, SeedId = 0, Seed = seedA });
        db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = 0, Pitch = pitchB, SeedId = 0, Seed = seedB });
        db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = 0, Pitch = pitchA, Actor = "test", Call = PitchCalls.No, At = At });
        db.PitchVerdicts.Add(new EfHatchPitchVerdict { PitchId = 0, Pitch = pitchB, Actor = "test", Call = PitchCalls.No, At = At });

        var attachmentA = Attachment(a.Id);
        var attachmentB = Attachment(b.Id);
        var attachmentGlobal = Attachment(null);
        // The list's is a picture, so the one row serves both the file route and the image route.
        var attachmentList = Attachment(list.Id);
        attachmentList.ContentType = "image/png";
        db.AddRange(attachmentA, attachmentB, attachmentGlobal, attachmentList);
        await db.SaveChangesAsync();

        var issues = new Dictionary<int, (EfHatchIssue One, EfHatchIssue Two)>();
        var capabilityOf = new Dictionary<int, EfHatchCapability>();
        var areaOf = new Dictionary<int, EfHatchArea>();
        foreach (var project in new[] { a, b, list })
        {
            var one = Issue(project.Id, 1, todo);
            var two = Issue(project.Id, 2, todo);

            // What a list holds is a todo, and nothing else: it is made on a list and no other way.
            if (project.Id == list.Id) one.Type = two.Type = EfHatchIssue.Todo;
            db.AddRange(one, two);
            issues[project.Id] = (one, two);
        }

        await db.SaveChangesAsync();

        // A screening's row joins a board's first issue to that board's pitch. A list has neither.
        db.ScreeningPitches.Add(new EfHatchScreeningPitch { IssueId = 0, Issue = issues[a.Id].One, PitchId = 0, Pitch = pitchA });
        db.ScreeningPitches.Add(new EfHatchScreeningPitch { IssueId = 0, Issue = issues[b.Id].One, PitchId = 0, Pitch = pitchB });

        // A link with a hidden side from each project's point of view: the
        // second issue of each board hangs under the first of the other. The
        // list's hangs under nothing, so no board's parent or child is a list's.
        // Data only,
        // so no probe count moves; but every list a caller of one project reads
        // now holds a visible child of a hidden parent, and a visible parent of
        // a hidden child.
        issues[a.Id].Two.ParentId = issues[b.Id].One.Id;
        issues[b.Id].Two.ParentId = issues[a.Id].One.Id;
        await db.SaveChangesAsync();

        foreach (var (project, playbook, dream, canonical, bindsShared) in new[]
        {
            (a, playbookA, dreamA, CanonicalA, true),
            (b, playbookB, dreamB, CanonicalB, true),
            (list, playbookList, dreamList, CanonicalList, false),
        })
        {
            var one = issues[project.Id].One;
            var two = issues[project.Id].Two;

            db.ProjectRepositories.Add(
                new EfHatchProjectRepository { ProjectId = project.Id, Remote = canonical, Canonical = canonical, CreatedAt = At });
            if (bindsShared)
                db.ProjectRepositories.Add(
                    new EfHatchProjectRepository { ProjectId = project.Id, Remote = CanonicalShared, Canonical = CanonicalShared, CreatedAt = At });
            db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = Guid.NewGuid(), Role = "member", CreatedAt = At });
            db.ProjectLogos.Add(new EfHatchProjectLogo { ProjectId = project.Id, Bytes = [1], ContentType = "image/png", UpdatedAt = At });
            db.ProjectReportNotes.Add(new EfHatchProjectReportNote { ProjectId = project.Id, Note = "a note", WrittenBy = "test", WrittenAt = At });
            db.ProjectKnownFailures.Add(new EfHatchProjectKnownFailure { ProjectId = project.Id, Name = "a check", Summary = "fails", Evidence = "ran it", ConfirmedBy = "test", ConfirmedAt = At });
            db.SecondTries.Add(new EfHatchSecondTry { ProjectId = project.Id, Canonical = canonical, Case = "a case", RunId = "1", RunUrl = "https://ci.example/runs/1", RanAt = At, RecordedAt = At });

            db.Comments.Add(new EfHatchComment { IssueId = one.Id, Author = "test", Body = "hello", CreatedAt = At });
            db.IssueEvents.Add(new EfHatchIssueEvent { IssueId = one.Id, Actor = "test", Kind = EfHatchIssueEvent.Created, At = At });
            db.WorkLog.Add(new EfHatchWorkLogEntry
            {
                IssueId = one.Id, SessionId = $"s-{project.Key}", StartedAt = At, EndedAt = At, DurationMs = 0, CreatedAt = At,
            });
            db.MergeChecks.Add(new EfHatchMergeCheck
            {
                IssueId = one.Id, Remote = canonical, Canonical = canonical, Trunk = "main", TrunkSha = "abc",
                Verdict = "clean", CheckedAt = At, Runner = "r", CheckedBy = "test",
            });
            db.BuildChecks.Add(new EfHatchBuildCheck
            {
                IssueId = one.Id, Remote = canonical, Canonical = canonical, Branch = "x", Sha = "abc", ShaSince = At,
                Verdict = "pass", CheckedAt = At, Runner = "r", CheckedBy = "test", Failing = "[]",
            });
            db.Landings.Add(new EfHatchLanding
            {
                IssueId = one.Id, Remote = canonical, Canonical = canonical, Trunk = "main", Sha = "abc", RecordedAt = At, RecordedBy = "test",
            });
            db.Verdicts.Add(new EfHatchVerdict
            {
                IssueId = one.Id, PlaybookId = playbook.Id, StatusId = todo.Id, Verdict = "pass", Author = "test",
                ClaimToken = Guid.NewGuid(), CreatedAt = At,
            });
            db.Contributions.Add(new EfHatchContribution
            {
                IssueId = one.Id, AuthorLogin = "someone", AuthorAssociation = "NONE", FiledAt = At, FiledBy = "test",
            });
            db.RunnerOmissions.Add(new EfHatchIssueRunnerOmission { IssueId = one.Id, RunnerName = "r", By = "test", At = At });
            db.Dependencies.Add(new EfHatchIssueDependency { IssueId = one.Id, DependsOnId = two.Id, CreatedBy = "test", CreatedAt = At });
            db.DreamThreads.Add(new EfHatchDreamThread { DreamId = dream.Id, IssueId = one.Id, Actor = "test", At = At });
            db.DreamRemands.Add(new EfHatchDreamRemand { DreamId = dream.Id, IssueId = one.Id, Actor = "test", At = At });
            var capability = new EfHatchCapability
            {
                IssueId = one.Id, Position = 1, Statement = "a capability", HowToTell = "how to tell", CreatedBy = "test", CreatedAt = At, UpdatedAt = At,
            };
            // This one has no project of its own, as a row an older build wrote has none: it reads as its ambition's.
            db.Capabilities.Add(capability);
            capabilityOf[project.Id] = capability;

            // And one on the project alone, with no ambition and no position.
            var loose = new EfHatchCapability
            {
                ProjectId = project.Id, Position = null, Statement = "a loose capability", HowToTell = "how to tell", CreatedBy = "test", CreatedAt = At, UpdatedAt = At,
            };
            db.Capabilities.Add(loose);
            db.ProjectEvents.Add(new EfHatchProjectEvent
            {
                ProjectId = project.Id, Actor = "test", Kind = EfHatchProjectEvent.CapabilityAdded, Payload = "{}", At = At,
            });
            var area = new EfHatchArea { ProjectId = project.Id, Position = 1, Name = "an area", CreatedBy = "test", CreatedAt = At, UpdatedAt = At };
            db.Areas.Add(area);
            areaOf[project.Id] = area;
            db.AreaShapings.Add(new EfHatchAreaShaping
            {
                ProjectId = project.Id, AreaId = 0, Area = area, RequestedBy = "test", RequestedAt = At, IssueId = one.Id, FiledAt = At,
            });
            db.CapabilityLinks.Add(new EfHatchCapabilityLink { CapabilityId = 0, Capability = capability, IssueId = one.Id, Actor = "test", At = At });
            db.CapabilityVerdicts.Add(new EfHatchCapabilityVerdict
            {
                Capability = capability, Verdict = "holds", LookedAt = "the code", Sha = "abc", Author = "test", CreatedAt = At,
            });
            db.ChangeOutcomes.Add(new EfHatchChangeOutcome
            {
                IssueId = one.Id, EpicId = two.Id, ChangeEventId = 1, Outcome = EfHatchChangeOutcome.CarriesOn,
                Why = "why", RecordedBy = "test", RecordedAt = At,
            });
            db.ChangelogTasks.Add(new EfHatchChangelogTask { IssueId = one.Id, Canonical = canonical, CreatedAt = At });
        }

        foreach (var canonical in new[] { CanonicalA, CanonicalB, CanonicalShared })
        {
            db.TrunkBuilds.Add(new EfHatchTrunkBuild
            {
                Remote = canonical, Canonical = canonical, Trunk = "main", Sha = "abc", ShaSince = At,
                Verdict = "pass", CheckedAt = At, Runner = "r", CheckedBy = "test", Failing = "[]",
            });
            db.PlaybookFiles.Add(new EfHatchPlaybookFile
            {
                Remote = canonical, Canonical = canonical, Trunk = "main", Sha = "abc", State = "current",
                CheckedAt = At, Runner = "r", CheckedBy = "test", Rows = "[]",
            });
            db.DependencyFiles.Add(new EfHatchDependencyFile
            {
                Remote = canonical, Canonical = canonical, Trunk = "main", Sha = "abc", State = "current",
                CheckedAt = At, Runner = "r", CheckedBy = "test", Entries = "[]",
            });
            db.ChangelogFiles.Add(new EfHatchChangelogFile
            {
                Remote = canonical, Canonical = canonical, Trunk = "main", Sha = "abc", State = "current",
                CheckedAt = At, Runner = "r", CheckedBy = "test",
            });
        }

        var findings = new Dictionary<int, EfHatchGooseFinding>();
        foreach (var project in new[] { a, b, list })
        {
            var finding = new EfHatchGooseFinding
            {
                Check = "ready-unclaimed", Subject = project.Key, Token = project.Key, ProjectId = project.Id,
                BeganAt = At, OpenedAt = At, Sentence = "Ready work is waiting.", Evidence = "[]",
            };
            findings[project.Id] = finding;
            db.GooseFindings.Add(finding);
        }

        await db.SaveChangesAsync();

        // The proposals, each with the changes it carries.
        var onIssueA = Proposal(issues[a.Id].One.Id, playbookA);
        var onIssueB = Proposal(issues[b.Id].One.Id, playbookB);
        var onPlaybookA = Proposal(null, playbookA);
        var onPlaybookGlobal = Proposal(null, playbookGlobal);
        var nobodys = Proposal(null, null);
        var onIssueList = Proposal(issues[list.Id].One.Id, playbookList);
        var onPlaybookList = Proposal(null, playbookList);
        db.AddRange(onIssueA, onIssueB, onPlaybookA, onPlaybookGlobal, nobodys, onIssueList, onPlaybookList);
        await db.SaveChangesAsync();

        var listSeed = new ListSeed(
            list.Id, issues[list.Id].One.Id, dreamList.Id, playbookList.Id, [onIssueList.Id, onPlaybookList.Id], findings[list.Id].Id, attachmentList.Id);

        return new ScopeSeed(a.Id, b.Id, issues[a.Id].One.Id, issues[b.Id].One.Id, dreamA.Id, dreamB.Id, pitchA.Id, pitchB.Id, capabilityOf[a.Id].Id, capabilityOf[b.Id].Id, areaOf[a.Id].Id, areaOf[b.Id].Id, listSeed);
    }

    private static EfHatchPitch Pitch(int projectId) => new()
    {
        ProjectId = projectId, Title = "a pitch", Body = "a body", SourceKind = PitchSourceKinds.Person, Source = "test",
        FiledBy = "test", State = PitchStates.Waiting, CreatedAt = At, UpdatedAt = At,
    };

    private static EfHatchPlaybook Playbook(EfHatchStatus from, EfHatchStatus to, int? projectId) => new()
    {
        FromStatusId = from.Id, ToStatusId = to.Id, Types = "story", Shape = EfHatchPlaybook.AnyShape,
        Model = "m", Effort = "low", CreatedAt = At, UpdatedAt = At, ProjectId = projectId,
    };

    private static EfHatchAttachment Attachment(int? projectId) => new()
    {
        Id = Guid.NewGuid(), Bytes = [1], ContentType = "application/octet-stream", FileName = "f", Size = 1, CreatedAt = At, ProjectId = projectId,
    };

    private static EfHatchIssue Issue(int projectId, int number, EfHatchStatus status) => new()
    {
        ProjectId = projectId, Number = number, Type = "story", Title = $"issue {projectId}-{number}",
        StatusId = status.Id, Rank = number * 1000, CreatedBy = "test", CreatedAt = At, UpdatedAt = At,
    };

    private static EfHatchPlaybookProposal Proposal(long? issueId, EfHatchPlaybook? playbook)
    {
        var proposal = new EfHatchPlaybookProposal
        {
            Reason = "why", Author = "test", State = EfHatchPlaybookProposal.Pending, CreatedAt = At, IssueId = issueId,
        };

        if (playbook is not null)
            proposal.Changes.Add(new EfHatchPlaybookProposalChange
            {
                ProposalId = 0, PlaybookId = playbook.Id, Before = "{}", Patch = "{}", BasedOnUpdatedAt = At,
            });

        return proposal;
    }

    /// <summary>
    /// The real accessor holds its context in an AsyncLocal, which a value set
    /// inside an async helper loses on the way back to the test.
    /// </summary>
    internal sealed class FixedAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }
}
