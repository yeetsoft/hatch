using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The reads of the ambitions that more than a route needs: progress rows, open epics and the
/// report. <see cref="AmbitionsController"/> answers requests with them, and a report printed with
/// no request behind it reads through the same code, so the two cannot disagree. It reads what its
/// context's scope reaches and asks nothing about a caller.
/// </summary>
internal sealed class AmbitionReads(HatchContext db, IActorDirectory actors, TimeProvider time)
{
    private const string Ambition = "ambition";

    private const string Epic = "epic";

    private const string Story = "story";

    /// <summary>Which ambition a capability is on, and its number there.</summary>
    internal sealed record CapabilityAt(long Id, long IssueId, int Position);

    /// <summary>One open epic as <see cref="OpenEpicsAsync"/> reads it. <c>Why</c> is null unless it waits on a person.</summary>
    internal sealed record OpenEpic(
        long Id, long ParentId, string ProjectKey, int Number, string Title, int StatusId, string StatusName,
        DateTimeOffset CreatedAt, IReadOnlyList<int> Serves, string? Why);

    /// <summary>
    /// One capability's standing: whether it holds and the open epics serving it. The
    /// four counts on <see cref="AmbitionsController.GetAmbitions"/> and the entries on <see cref="AmbitionsController.GetProgress"/>
    /// both read it, so they cannot disagree.
    /// </summary>
    private sealed record Standing(bool Holds, List<OpenEpic> Servers)
    {
        /// <summary>It does not hold, open epics serve it, and every one of them waits on a person.</summary>
        public bool WaitsOnPerson => !Holds && Servers.Count > 0 && Servers.All(e => e.Why is not null);

        /// <summary>Not held, and served by an open epic that does not wait on a person.</summary>
        public bool InFlight => !Holds && Servers.Count > 0 && !WaitsOnPerson;

        /// <summary>
        /// The one word for it, in the first way that is true: <see cref="CapabilityState.Delivered"/>,
        /// <see cref="CapabilityState.Waiting"/>, <see cref="CapabilityState.InProgress"/>, else
        /// <see cref="CapabilityState.NotStarted"/>. The four counts switch on it.
        /// </summary>
        public string State =>
            Holds ? CapabilityState.Delivered
            : WaitsOnPerson ? CapabilityState.Waiting
            : InFlight ? CapabilityState.InProgress
            : CapabilityState.NotStarted;
    }

    /// <summary>The standing of the capability at <paramref name="position"/>, among an ambition's open epics.</summary>
    private static Standing StandingOf(IReadOnlyList<OpenEpic> openEpics, int position, bool holds) =>
        new(holds, openEpics.Where(e => e.Serves.Contains(position)).ToList());

    /// <summary>
    /// An ambition's capabilities counted once each, in the first way that is true: its newest
    /// verdict holds; an open epic serves it and every one of those waits on a person; an open
    /// epic serves it; none of those. Both <see cref="AmbitionsController.GetAmbitions"/> and <see cref="AmbitionsController.GetReport"/>
    /// count through here, so they cannot disagree.
    /// </summary>
    /// <param name="own">The ambition's capabilities.</param>
    /// <param name="open">The epics open directly under it.</param>
    /// <param name="newest">The newest verdict of each capability that has one.</param>
    internal static AmbitionCapabilityCountsDto CountCapabilities(
        IReadOnlyList<CapabilityAt> own, IReadOnlyList<OpenEpic> open, Dictionary<long, EfHatchCapabilityVerdict> newest)
    {
        var held = 0;
        var waiting = 0;
        var flying = 0;
        var notStarted = 0;

        foreach (var c in own)
        {
            var standing = StandingOf(open, c.Position, newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds);

            switch (standing.State)
            {
                case CapabilityState.Delivered: held++; break;
                case CapabilityState.Waiting: waiting++; break;
                case CapabilityState.InProgress: flying++; break;
                default: notStarted++; break;
            }
        }

        return new AmbitionCapabilityCountsDto(own.Count, held, flying, waiting, notStarted);
    }

    /// <summary>The sentence refusing an offset from UTC outside a day, or null where it is good.</summary>
    internal static string? OffsetRefusal(int offsetMinutes) =>
        offsetMinutes is < -1440 or > 1440
            ? $"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}"
            : null;

    /// <summary>One ambition the progress arithmetic is run for, and the start of its own range.</summary>
    internal sealed record ProgressSubject(
        long Id, int ProjectId, string ProjectKey, int Number, string Title, string Summary, DateTimeOffset? StartedAt, DateTimeOffset From);

    /// <summary>The rows <see cref="ProgressRowsAsync"/> built, and what it read to build them.</summary>
    /// <param name="Rows">One row per subject, in the order the subjects were given.</param>
    /// <param name="Capabilities">Every live capability of those ambitions.</param>
    /// <param name="OpenEpics">The epics open beneath them, by ambition id.</param>
    /// <param name="Newest">The newest verdict of each capability that has one.</param>
    internal sealed record ProgressRead(
        List<AmbitionProgressDto> Rows, List<CapabilityRow> Capabilities,
        ILookup<long, OpenEpic> OpenEpics, Dictionary<long, EfHatchCapabilityVerdict> Newest);

    /// <summary>
    /// The progress row of every subject, read once for all of them: the ambitions' events,
    /// capabilities, open and closed epics, stories, links, newest verdicts and their projects'
    /// report notes. Each row is read from its own <c>From</c> to <paramref name="end"/>. Both
    /// progress reads come here, so a row cannot differ between them. <paramref name="readAt"/> is the
    /// instant the caller took the clock, once, before anything was read; every row carries it.
    /// </summary>
    internal async Task<ProgressRead> ProgressRowsAsync(
        PriorityTree priorities, List<ProgressSubject> subjects, DateTimeOffset end, DateTimeOffset readAt, int offsetMinutes,
        CancellationToken ct)
    {
        var ambitionIds = subjects.Select(a => a.Id).ToList();
        string[] kinds = [EfHatchIssueEvent.CapabilityAdded, EfHatchIssueEvent.CapabilityRemoved, EfHatchIssueEvent.CapabilityJudged];

        var events = (await db.IssueEvents.AsNoTracking()
                .Where(e => ambitionIds.Contains(e.IssueId) && kinds.Contains(e.Kind) && e.At <= end)
                .Select(e => new { e.IssueId, e.Id, e.Kind, e.At, e.Payload })
                .ToListAsync(ct))
            .ToLookup(e => e.IssueId, e => new ProgressEvent(e.Id, e.Kind, e.At, e.Payload));

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.IssueId != null && ambitionIds.Contains(c.IssueId.Value))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .Select(c => new CapabilityRow(c.Id, c.IssueId!.Value, c.Position!.Value, c.Name, c.Statement))
            .ToListAsync(ct);
        var openEpics = (await OpenEpicsAsync(
                priorities, ambitionIds, capabilities.Select(c => new CapabilityAt(c.Id, c.IssueId, c.Position)).ToList(), ct))
            .ToLookup(e => e.ParentId);

        // Each ambition's delivered capabilities and when each was delivered. One with no
        // live row is not in scope, so it is not listed, and makes no day of its own.
        var capabilitiesOf = capabilities.ToLookup(c => c.IssueId);
        var deliveredOf = subjects.ToDictionary(a => a.Id, a =>
        {
            var since = AmbitionProgress.DeliveredRuns(events[a.Id].ToList(), end);

            return capabilitiesOf[a.Id]
                .Where(c => since.ContainsKey(c.Id))
                .Select(c => (Since: since[c.Id], Capability: new AmbitionDeliveredDto(c.Id, c.Position, c.Statement, CapabilityShortName.Written(c.Name))))
                .ToList();
        });

        var landedEpics = await LandedEpicsAsync(
            ambitionIds, deliveredOf.Values.SelectMany(d => d).Min(d => (DateTimeOffset?)d.Since), offsetMinutes, ct);
        var landed = await ReadLandedAsync(ambitionIds, capabilities, subjects.ToDictionary(a => a.Id, a => a.From), end, ct);
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var projectIds = subjects.Select(a => a.ProjectId).Distinct().ToList();
        var notes = await db.ProjectReportNotes.AsNoTracking()
            .Where(n => projectIds.Contains(n.ProjectId))
            .ToDictionaryAsync(n => n.ProjectId, ct);

        var rows = subjects
            .Select(a =>
            {
                var own = events[a.Id].ToList();
                var open = openEpics[a.Id].ToList();
                var deliveries = deliveredOf[a.Id]
                    .GroupBy(d => AmbitionProgress.DayOf(d.Since, offsetMinutes), d => d.Capability)
                    .OrderBy(day => day.Key)
                    .Select(day => new AmbitionDeliveryDto(day.Key, day.Count(), day.ToList(), landedEpics[(a.Id, day.Key)].ToList()))
                    .ToList();

                var now = AmbitionProgress.At(own, a.StartedAt, end);
                var atStart = AmbitionProgress.At(own, a.StartedAt, a.From);

                return new AmbitionProgressDto(
                    IssueKey.Format(a.ProjectKey, a.Number), a.ProjectKey, a.Title, a.StartedAt, a.From, end,
                    now, atStart, AmbitionProgress.Moved(atStart, now), AmbitionProgress.Because(own, a.From, end, offsetMinutes),
                    AmbitionPeriod.Of(
                        landed.Capabilities.GetValueOrDefault(a.Id) ?? [],
                        AmbitionProgress.DeliveredRuns(own, end),
                        landed.Holding, a.From, end, offsetMinutes,
                        landed.Epics.GetValueOrDefault(a.Id) ?? [],
                        landed.Stories.GetValueOrDefault(a.Id) ?? []),
                    deliveries,
                    AmbitionProgress.ScopeSteps(own, end),
                    open.Select(e => new AmbitionProgressEpicDto(
                        IssueKey.Format(e.ProjectKey, e.Number),
                        e.Title,
                        AmbitionProgress.DayOf(e.CreatedAt, offsetMinutes),
                        e.StatusId,
                        e.StatusName,
                        e.Why is not null,
                        e.Why,
                        e.Serves)).ToList(),
                    capabilitiesOf[a.Id].Select(c =>
                    {
                        var standing = StandingOf(open, c.Position, landed.Holding.Contains(c.Id));

                        return new AmbitionProgressCapabilityDto(
                            c.Id, c.Position, CapabilityShortName.Of(c.Name, c.Statement),
                            CapabilityStage.Of(statuses, standing.Holds, standing.Servers.Select(e => e.StatusId).ToList()),
                            standing.WaitsOnPerson,
                            standing.Servers.Select(e => IssueKey.Format(e.ProjectKey, e.Number)).ToList(),
                            c.Statement,
                            standing.State);
                    }).ToList(),
                    a.Summary,
                    readAt,
                    NoteWithin(notes.GetValueOrDefault(a.ProjectId), a.From, end));
            })
            .ToList();

        return new ProgressRead(rows, capabilities, openEpics, landed.Newest);
    }

    /// <summary>The project's note where it was written inside a row's period, both ends included; otherwise null.</summary>
    private static ProjectNoteDto? NoteWithin(EfHatchProjectReportNote? note, DateTimeOffset from, DateTimeOffset end) =>
        note is not null && note.WrittenAt >= from && note.WrittenAt <= end
            ? new ProjectNoteDto(note.Note, note.WrittenBy, note.WrittenAt)
            : null;

    /// <summary>A live capability row: what the progress read keeps of it.</summary>
    internal sealed record CapabilityRow(long Id, long IssueId, int Position, string? Name, string Statement);

    /// <summary>What <see cref="ProgressRowsAsync"/> reads for the whole scope, grouped by ambition id.</summary>
    private sealed record Landed(
        Dictionary<long, List<PeriodCapability>> Capabilities,
        HashSet<long> Holding,
        Dictionary<long, List<PeriodEpic>> Epics,
        Dictionary<long, List<PeriodStory>> Stories,
        Dictionary<long, EfHatchCapabilityVerdict> Newest);

    /// <summary>
    /// The rows <see cref="AmbitionPeriod.Of"/> folds, each read once for every ambition given:
    /// the epics directly under them that stand in a terminal column and
    /// closed in the period, the stories that closed in it under one of those or an open epic,
    /// the epics' capability links and the newest verdict of every capability. "Open" and
    /// "newest" are read now, not at <paramref name="end"/>, as the open epics on
    /// <see cref="AmbitionsController.GetAmbitions"/> are.
    /// </summary>
    /// <remarks>
    /// Each ambition has its own start, <paramref name="from"/>. The rows are read from the
    /// earliest of them and narrowed in memory to each ambition's own: an epic that closed at or
    /// after it, and a story that closed at or after it whose epic is open or closed at or after it.
    /// </remarks>
    private async Task<Landed> ReadLandedAsync(
        List<long> ambitionIds, List<CapabilityRow> capabilities, Dictionary<long, DateTimeOffset> from, DateTimeOffset end,
        CancellationToken ct)
    {
        var earliest = from.Values.Min();

        var epics = (await db.Issues.AsNoTracking()
                .Where(i => i.Type == Epic && i.ParentId != null && ambitionIds.Contains(i.ParentId.Value))
                .Where(i => i.Status!.IsTerminal && i.ClosedAt >= earliest && i.ClosedAt < end)
                .Select(i => new
                {
                    i.Id,
                    ParentId = i.ParentId!.Value,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Title,
                    ClosedAt = i.ClosedAt!.Value,
                    i.ReleaseNote,
                })
                .ToListAsync(ct))
            .Where(e => e.ClosedAt >= from[e.ParentId])
            .ToList();

        // A story counts under an epic that shipped in the period, or one still open: one under
        // an epic closed before the period was reported with it, and a deferred epic reports none.
        // The epic's close is read only where its column is terminal, so it is null for an open one.
        var stories = (await db.Issues.AsNoTracking()
                .Where(i => i.Type == Story && i.Status!.IsTerminal && i.ClosedAt >= earliest && i.ClosedAt < end)
                .Where(i => i.Parent!.Type == Epic && i.Parent.ParentId != null && ambitionIds.Contains(i.Parent.ParentId.Value))
                .Where(i => (i.Parent!.Status!.IsTerminal && i.Parent.ClosedAt >= earliest && i.Parent.ClosedAt < end)
                            || (!i.Parent.Status!.IsTerminal && !i.Parent.Status.IsDeferred))
                .Select(i => new
                {
                    i.Id,
                    AmbitionId = i.Parent!.ParentId!.Value,
                    ProjectKey = i.Project!.Key,
                    i.Number,
                    i.Title,
                    ClosedAt = i.ClosedAt!.Value,
                    EpicProjectKey = i.Parent.Project!.Key,
                    EpicNumber = i.Parent.Number,
                    EpicClosedAt = i.Parent.Status!.IsTerminal ? i.Parent.ClosedAt : null,
                    i.ReleaseNote,
                })
                .ToListAsync(ct))
            .Where(s => s.ClosedAt >= from[s.AmbitionId] && (s.EpicClosedAt is null || s.EpicClosedAt >= from[s.AmbitionId]))
            .ToList();

        var epicIds = epics.Select(e => e.Id).ToList();
        var links = epicIds.Count == 0
            ? []
            : await db.CapabilityLinks.AsNoTracking()
                .Where(l => epicIds.Contains(l.IssueId))
                .Select(l => new { l.CapabilityId, l.IssueId })
                .ToListAsync(ct);
        var linkedBy = links.ToLookup(l => l.IssueId, l => l.CapabilityId);

        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);

        return new Landed(
            capabilities.GroupBy(c => c.IssueId)
                .ToDictionary(g => g.Key, g => g.Select(c => new PeriodCapability(c.Id, c.Position, c.Statement)).ToList()),
            newest.Where(n => n.Value.Verdict == EfHatchCapabilityVerdict.Holds).Select(n => n.Key).ToHashSet(),
            epics.GroupBy(e => e.ParentId)
                .ToDictionary(g => g.Key, g => g.Select(e => new PeriodEpic(
                    e.Id, IssueKey.Format(e.ProjectKey, e.Number), e.Title, e.ClosedAt, e.ReleaseNote, linkedBy[e.Id].ToList())).ToList()),
            stories.GroupBy(s => s.AmbitionId)
                .ToDictionary(g => g.Key, g => g.Select(s => new PeriodStory(
                    s.Id, IssueKey.Format(s.ProjectKey, s.Number), s.Title, s.ClosedAt,
                    IssueKey.Format(s.EpicProjectKey, s.EpicNumber), s.ReleaseNote)).ToList()),
            newest);
    }

    /// <summary>
    /// The closed epics directly under these ambitions, by ambition and the reader's day of
    /// <c>closedAt</c>, first closed first. Read from the start of the earliest delivery's
    /// day, since no earlier close can share a day with a delivery, and not read at all
    /// where nothing was delivered.
    /// </summary>
    private async Task<ILookup<(long AmbitionId, DateOnly Day), AmbitionDeliveryEpicDto>> LandedEpicsAsync(
        List<long> ambitionIds, DateTimeOffset? earliestDelivery, int offsetMinutes, CancellationToken ct)
    {
        if (earliestDelivery is not { } earliest)
            return Array.Empty<AmbitionDeliveryEpicDto>().ToLookup(_ => (0L, default(DateOnly)));

        var since = AmbitionProgress.StartOfDay(earliest, offsetMinutes);

        var closed = await db.Issues.AsNoTracking()
            .Where(i => i.Type == Epic && i.ParentId != null && ambitionIds.Contains(i.ParentId.Value))
            .Where(i => i.Status!.IsTerminal && i.ClosedAt != null && i.ClosedAt >= since)
            .OrderBy(i => i.ClosedAt)
            .ThenBy(i => i.Id)
            .Select(i => new
            {
                ParentId = i.ParentId!.Value,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Title,
                ClosedAt = i.ClosedAt!.Value,
            })
            .ToListAsync(ct);

        return closed.ToLookup(
            e => (e.ParentId, AmbitionProgress.DayOf(e.ClosedAt, offsetMinutes)),
            e => new AmbitionDeliveryEpicDto(IssueKey.Format(e.ProjectKey, e.Number), e.Title));
    }

    /// <summary>
    /// The epics open directly under these ambitions, in rank order, each with the
    /// capabilities it serves and why it waits on a person. Both reads that tell an
    /// ambition's open epics come here, so they cannot disagree. One query for the epics
    /// and one for their links, whatever the number of ambitions.
    /// </summary>
    /// <param name="priorities">The reader's tree, which says what waits on a person.</param>
    /// <param name="ambitionIds">Whose epics to read.</param>
    /// <param name="capabilities">Every capability of those ambitions.</param>
    /// <param name="ct">Cancels the reads.</param>
    internal async Task<List<OpenEpic>> OpenEpicsAsync(
        PriorityTree priorities, List<long> ambitionIds, List<CapabilityAt> capabilities, CancellationToken ct)
    {
        // The open ones are PassFold's rule: not terminal, not deferred. A child
        // the reader's scope hides is not in this query, so it is not in the body.
        var epics = await db.Issues.AsNoTracking()
            .Where(i => i.Type == Epic && i.ParentId != null && ambitionIds.Contains(i.ParentId.Value))
            .Where(i => !i.Status!.IsTerminal && !i.Status!.IsDeferred)
            .OrderBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                ParentId = i.ParentId!.Value,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Title,
                i.StatusId,
                StatusName = i.Status!.Name,
                i.CreatedAt,
                i.Held,
            })
            .ToListAsync(ct);

        var epicIds = epics.Select(e => e.Id).ToList();
        var links = epicIds.Count == 0
            ? []
            : await db.CapabilityLinks.AsNoTracking()
                .Where(l => epicIds.Contains(l.IssueId))
                .Select(l => new { l.CapabilityId, l.IssueId })
                .ToListAsync(ct);

        var capabilityById = capabilities.ToDictionary(c => c.Id);
        var epicById = epics.ToDictionary(e => e.Id);

        // Only a capability of the epic's own ambition is served: a link written
        // across ambitions is not a position this epic has.
        var servesOf = links
            .Where(l => capabilityById.TryGetValue(l.CapabilityId, out var c) && c.IssueId == epicById[l.IssueId].ParentId)
            .GroupBy(l => l.IssueId)
            .ToDictionary(g => g.Key, g => g.Select(l => capabilityById[l.CapabilityId].Position).Order().ToList());

        return epics
            .Select(e => new OpenEpic(
                e.Id, e.ParentId, e.ProjectKey, e.Number, e.Title, e.StatusId, e.StatusName, e.CreatedAt,
                servesOf.GetValueOrDefault(e.Id) ?? [],
                WaitingWhy(priorities, e.Id, e.Held)))
            .ToList();
    }

    /// <summary>
    /// One line saying why an epic waits on a person, or null when it does not.
    /// The first of three that is true wins. None names a key or quotes a
    /// reason, because the cause may sit on an ancestor the reader cannot see.
    /// </summary>
    internal static string? WaitingWhy(PriorityTree priorities, long epicId, bool held)
    {
        var question = priorities.EffectiveQuestion(epicId);

        if (question is { } q && q.Level == QuestionLevels.HoldName)
            return "A question is holding it until somebody answers.";
        if (question is not null && priorities.EffectiveDangerous(epicId).Reason is not null)
            return "It is flagged dangerous and a question is open on it.";
        if (held)
            return "It is held until somebody releases it.";

        return null;
    }

    /// <summary>
    /// The ambitions that come next: those a person has only to start and those being shaped,
    /// in board order. Read now, whatever the report's range is.
    /// </summary>
    /// <remarks>
    /// A candidate is an ambition in the reader's projects that stands in no terminal, deferred or
    /// implementation column. Its stage is <see cref="AmbitionStage.Of"/>'s, told what
    /// <see cref="AmbitionsController.GetAmbitions"/> tells it, and only <see cref="AmbitionStage.Ready"/> and
    /// <see cref="AmbitionStage.Shaping"/> are kept: a draft has nothing to say yet, and one right of
    /// the implementation column is stopped. Capabilities are counted for all candidates in one read.
    /// </remarks>
    private async Task<IReadOnlyList<AmbitionReportComingDto>> ComingUpAsync(
        List<int> projectIds, List<EfHatchStatus> statuses, Dictionary<int, EfHatchStatus> statusById,
        int? implementationId, List<EfHatchPlaybook> playbooks, CancellationToken ct) =>
        (await StagedAsync(projectIds, statuses, statusById, implementationId, playbooks, ct))
            .Select(a => new AmbitionReportComingDto(
                IssueKey.Format(a.ProjectKey, a.Number), a.ProjectKey, a.Title, a.Stage, a.Capabilities, AmbitionSummary.Of(IssueTexts.Chosen(a.Description, a.Specification))))
            .ToList();

    /// <summary>An ambition that is ready to start or being shaped, as <see cref="StagedAsync"/> reads it.</summary>
    internal sealed record StagedAmbition(
        long Id, int ProjectId, string ProjectKey, int Number, string Title, string Description, string Specification,
        string Stage, int Capabilities);

    /// <summary>
    /// The candidates of <see cref="ComingUpAsync"/> and the stage of each, with nothing made of them yet: the one
    /// read the report's coming-up list and the waiting list both take their ambitions from.
    /// </summary>
    /// <remarks>
    /// A candidate is an ambition in the reader's projects that stands in no terminal, deferred or
    /// implementation column. Its stage is <see cref="AmbitionStage.Of"/>'s, told what
    /// <see cref="AmbitionsController.GetAmbitions"/> tells it, and only <see cref="AmbitionStage.Ready"/> and
    /// <see cref="AmbitionStage.Shaping"/> are kept: a draft has nothing to say yet, and one right of
    /// the implementation column is stopped. Capabilities are counted for all candidates in one read.
    /// </remarks>
    private async Task<List<StagedAmbition>> StagedAsync(
        List<int> projectIds, List<EfHatchStatus> statuses, Dictionary<int, EfHatchStatus> statusById,
        int? implementationId, List<EfHatchPlaybook> playbooks, CancellationToken ct)
    {
        var candidates = await AmbitionsController.InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds)
            .Where(i => i.StatusId != implementationId && !i.Status!.IsTerminal && !i.Status.IsDeferred)
            .OrderBy(i => i.Status!.SortOrder)
            .ThenBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.ProjectId, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Description, i.Specification, i.StatusId, i.CreatedBy, i.StartedAt })
            .ToListAsync(ct);
        if (candidates.Count == 0) return [];

        var ids = candidates.Select(c => c.Id).ToList();
        var counted = await db.Capabilities.AsNoTracking()
            .Where(c => c.IssueId != null && ids.Contains(c.IssueId.Value))
            .GroupBy(c => c.IssueId!.Value)
            .Select(g => new { IssueId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.IssueId, g => g.Count, ct);

        var staged = new List<StagedAmbition>();
        foreach (var c in candidates)
        {
            var capabilities = counted.GetValueOrDefault(c.Id);
            var shaping = Dispatch.MatchShapingPress(playbooks, c.ProjectId);

            var (stage, _) = AmbitionStage.Of(
                statusById[c.StatusId], statuses, capabilities, holds: 0,
                shaping is null ? null : statusById.GetValueOrDefault(shaping.FromStatusId)?.Id,
                budgetSpent: false, passFold: null, nothingToShape: Dispatch.NothingToShape(c.CreatedBy, c.StartedAt));
            if (stage is not (AmbitionStage.Ready or AmbitionStage.Shaping)) continue;

            staged.Add(new StagedAmbition(c.Id, c.ProjectId, c.ProjectKey, c.Number, c.Title, c.Description, c.Specification, stage, capabilities));
        }

        return staged;
    }

    /// <summary>
    /// The ambitions a person has only to start - <see cref="AmbitionStage.Ready"/> and no other stage - in board
    /// order, for the reader's projects. Told the columns and playbooks a load already holds.
    /// </summary>
    internal async Task<List<StagedAmbition>> ReadyAsync(List<EfHatchStatus> statuses, List<EfHatchPlaybook> playbooks, CancellationToken ct)
    {
        var statusById = statuses.ToDictionary(s => s.Id);
        var staged = await StagedAsync([], statuses, statusById, Columns.Implementation(statuses)?.Id, playbooks, ct);
        return staged.Where(a => a.Stage == AmbitionStage.Ready).ToList();
    }

    /// <summary>
    /// The report's read from the arguments as a request writes them, which
    /// <see cref="AmbitionsController.GetReport"/> answers and <see cref="AmbitionsController.GetReportPdf"/>
    /// prints: the answer with what it was read from, or the sentence refusing the arguments.
    /// </summary>
    /// <param name="pageDefault">
    /// Whether a request with neither <paramref name="from"/> nor <paramref name="to"/> takes the page's
    /// default period, the reader's today and the thirteen days before it from the start of that day,
    /// rather than fourteen days back from now.
    /// </param>
    internal async Task<(AmbitionReportRead? Read, string? Refusal)> ReportAsync(
        List<int>? projectId, string? from, string? to, int offsetMinutes, bool pageDefault, CancellationToken ct)
    {
        var readAt = time.GetUtcNow();
        var sinceStart = string.Equals(from, "start", StringComparison.OrdinalIgnoreCase);

        if (RangeBounds.Resolve(sinceStart ? null : from, to, readAt, TimeSpan.FromDays(14), out var start, out var end) is { } refusal)
            return (null, refusal);

        if (OffsetRefusal(offsetMinutes) is { } offsetRefusal)
            return (null, offsetRefusal);

        var bare = string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to);
        if (pageDefault && bare) start = AmbitionProgress.StartOfDay(end, offsetMinutes).AddDays(-13);

        var covering = sinceStart ? AmbitionReportRead.SinceStart : bare ? AmbitionReportRead.TwoWeeks : AmbitionReportRead.Dates;
        var projectIds = (projectId ?? []).Distinct().ToList();

        return (await ReportBetweenAsync(projectIds, start, end, covering, offsetMinutes, readAt, ct), null);
    }

    /// <summary>The report's read for arguments already known to be good: nothing is checked here.</summary>
    /// <param name="projectIds">Whose ambitions to read, or every one the context reaches where empty.</param>
    /// <param name="start">The first instant of the period, in UTC. Under <see cref="AmbitionReportRead.SinceStart"/> each ambition has its own.</param>
    /// <param name="end">The instant the figures are read at, in UTC.</param>
    /// <param name="covering">How the period was asked for, as <see cref="AmbitionReportRead.Covering"/> spells it.</param>
    /// <param name="offsetMinutes">Minutes east of UTC. It decides every day in the answer.</param>
    /// <param name="readAt">The instant the caller took the clock, once, before anything was read.</param>
    /// <param name="ct">Cancels the reads.</param>
    internal async Task<AmbitionReportRead> ReportBetweenAsync(
        List<int> projectIds, DateTimeOffset start, DateTimeOffset end, string covering, int offsetMinutes, DateTimeOffset readAt,
        CancellationToken ct)
    {
        var sinceStart = covering == AmbitionReportRead.SinceStart;
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var statusById = statuses.ToDictionary(s => s.Id);
        int? implementationId = Columns.Implementation(statuses)?.Id;

        var ambitions = await AmbitionsController.InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds)
            .Where(i => i.StatusId == implementationId
                        || (i.Status!.IsTerminal && i.ClosedAt < end && (sinceStart || i.ClosedAt >= start)))
            .OrderBy(i => i.Status!.SortOrder)
            .ThenBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                i.ProjectId,
                ProjectKey = i.Project!.Key,
                i.Number,
                i.Title,
                i.Description,
                i.Specification,
                i.StatusId,
                i.StartedAt,
                i.CreatedAt,
                i.ClosedAt,
                i.BudgetUsd,
                i.CreatedBy,
            })
            .ToListAsync(ct);

        var playbooks = await db.Playbooks.AsNoTracking().ToListAsync(ct);
        var comingUp = await ComingUpAsync(projectIds, statuses, statusById, implementationId, playbooks, ct);

        AmbitionReportRead Read(AmbitionReportDto report) => new(report, statuses, projectIds, start, end, covering);

        if (ambitions.Count == 0) return Read(new AmbitionReportDto(end, readAt, [], AmbitionReport.Totals([]), comingUp));

        // Under from=start each ambition is read from the start of the day it began, but never
        // from after the instant it is read at.
        var subjects = ambitions
            .Select(a =>
            {
                var begun = sinceStart ? AmbitionProgress.StartOfDay(a.StartedAt ?? a.CreatedAt, offsetMinutes) : start;

                return new ProgressSubject(
                    a.Id, a.ProjectId, a.ProjectKey, a.Number, a.Title, AmbitionSummary.Of(IssueTexts.Chosen(a.Description, a.Specification)), a.StartedAt, begun > end ? end : begun);
            })
            .ToList();

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var read = await ProgressRowsAsync(priorities, subjects, end, readAt, offsetMinutes, ct);

        var spent = await AmbitionBudget.SpentAsync(db, ambitions.Select(a => a.Id).ToList(), ct);
        var capabilitiesOf = read.Capabilities
            .Select(c => new CapabilityAt(c.Id, c.IssueId, c.Position))
            .ToLookup(c => c.IssueId);

        var period = AmbitionReport.PeriodWords(sinceStart, start, end, offsetMinutes);
        var today = AmbitionProgress.DayOf(end, offsetMinutes);

        var rows = new List<AmbitionReportRowDto>(ambitions.Count);
        for (var n = 0; n < ambitions.Count; n++)
        {
            var a = ambitions[n];
            var progress = sinceStart ? AmbitionReport.WithNoRangeAtStart(read.Rows[n]) : read.Rows[n];
            var status = statusById[a.StatusId];
            var counts = CountCapabilities(capabilitiesOf[a.Id].ToList(), read.OpenEpics[a.Id].ToList(), read.Newest);
            var budget = AmbitionBudget.Of(a.BudgetUsd, spent[a.Id]);
            var shaping = Dispatch.MatchShapingPress(playbooks, a.ProjectId);

            var (stage, _) = AmbitionStage.Of(
                status, statuses, counts.Total, counts.Holds,
                shaping is null ? null : statusById.GetValueOrDefault(shaping.FromStatusId)?.Id,
                budgetSpent: budget.Spent,
                passFold: null,
                nothingToShape: Dispatch.NothingToShape(a.CreatedBy, a.StartedAt));

            rows.Add(new AmbitionReportRowDto(
                progress,
                status.IsTerminal && a.ClosedAt is { } closed ? AmbitionProgress.DayOf(closed, offsetMinutes) : null,
                counts,
                budget,
                stage,
                AmbitionReport.Reason(progress.Because, period, today)));
        }

        var totals = AmbitionReport.Totals(rows);

        return Read(new AmbitionReportDto(end, readAt, rows, totals, comingUp, AmbitionReport.Summary(rows, totals, period, today, offsetMinutes)));
    }
}
