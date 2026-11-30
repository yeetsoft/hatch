using System.Globalization;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Printing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Where every ambition stands, in one call: its stage and what it needs next,
/// its capabilities counted four ways and the epics open beneath it.
///
/// Nothing is stored. Every number is worked out on read, from the same rows
/// and the same tree the queue reads, so this page and the queue cannot
/// disagree about what is waiting on a person.
/// </summary>
[ApiController]
[Route("api/ambitions")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class AmbitionsController(HatchContext db, IActorDirectory actors, ICallerIdentity caller, TimeProvider time) : ControllerBase
{
    private const string Ambition = "ambition";

    private const string Epic = "epic";

    private const string Story = "story";

    /// <summary>How long a run of holds may have lasted and still be new.</summary>
    private static readonly TimeSpan NewlyHoldingWindow = TimeSpan.FromDays(7);

    /// <summary>Which ambition a capability is on, and its number there.</summary>
    private sealed record CapabilityAt(long Id, long IssueId, int Position);

    /// <summary>One open epic as <see cref="OpenEpicsAsync"/> reads it. <c>Why</c> is null unless it waits on a person.</summary>
    private sealed record OpenEpic(
        long Id, long ParentId, string ProjectKey, int Number, string Title, int StatusId, string StatusName,
        DateTimeOffset CreatedAt, IReadOnlyList<int> Serves, string? Why);

    /// <summary>
    /// One capability's standing: whether it holds and the open epics serving it. The
    /// four counts on <see cref="GetAmbitions"/> and the entries on <see cref="GetProgress"/>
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
    /// Every ambition the reader may see, grouped by stage: <c>budget spent</c>,
    /// <c>running</c>, <c>stopped</c>, <c>complete</c>, <c>ready</c>,
    /// <c>shaping</c>, <c>draft</c>, then <c>done</c> and <c>shelved</c>
    /// together. Inside a group they keep board order: column sort order, then
    /// rank, then id.
    /// </summary>
    /// <param name="projectId">
    /// Whose ambitions to list, or every project's when absent or empty;
    /// repeatable to name several, as <c>/api/plan</c> takes it. An id naming
    /// no project contributes nothing. May be combined with <paramref name="key"/>.
    /// </param>
    /// <param name="key">
    /// Narrows the list to one ambition's display key, such as <c>HA-12</c>. A
    /// key that does not parse is a 400; one that parses but names no ambition,
    /// or an issue that is not one, answers <c>[]</c>. Lets an ambition's own
    /// page read the same stage, bar and limit the Ambitions page shows for it.
    /// </param>
    /// <remarks>
    /// A capability is counted once, in the first of these that is true: its
    /// newest verdict holds; an open epic serves it and every one of those
    /// waits on a person; an open epic serves it; none of those. An epic is
    /// open when it is neither closed nor deferred, and waits on a person when
    /// a hold-level question is on it or an ancestor, when a dangerous flag
    /// stands over any open question there, or when it is held. A question on
    /// a story beneath the epic folds nothing: the walk only goes up.
    ///
    /// <para>A row also says what the ambition is for, what waits on the reader and what it
    /// has cost. <c>summary</c> is <see cref="AmbitionSummary.Of"/> of the description.
    /// <c>decisions</c> counts the open hold-level questions on the ambition and on everything
    /// beneath it that the reader may see: other levels, answered questions and ones on closed
    /// issues are left out, and <paramref name="projectId"/> does not narrow it, as it does not
    /// narrow the open epics. <c>budget</c> is <see cref="AmbitionBudget.Of"/>, read for every
    /// ambition and not only a running one.</para>
    ///
    /// <para>The stage is <see cref="AmbitionStage.Of"/>'s. Everything it needs
    /// is read once for the whole list - the columns, the playbooks, the queue's
    /// own gate and the budgets - so the cost does not grow with the number of
    /// ambitions.</para>
    /// </remarks>
    [HttpGet]
    public async Task<ActionResult<AmbitionRowDto[]>> GetAmbitions(
        [FromQuery] List<int>? projectId, [FromQuery] string? key, CancellationToken ct)
    {
        var projectIds = (projectId ?? []).Distinct().ToList();

        var ambitionsQuery = InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds);

        if (key is not null)
        {
            if (!IssueKey.TryParse(key, out var keyProject, out var keyNumber))
                return BadRequest($"key is not an issue key: {key}");

            ambitionsQuery = ambitionsQuery.WithKey(keyProject, keyNumber);
        }

        var ambitions = await ambitionsQuery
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
                i.StatusId,
                StatusName = i.Status!.Name,
                i.WipLimit,
                i.BudgetUsd,
                i.Description,
            })
            .ToListAsync(ct);
        if (ambitions.Count == 0) return Array.Empty<AmbitionRowDto>();

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var ambitionIds = ambitions.Select(a => a.Id).ToList();

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => ambitionIds.Contains(c.IssueId))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .Select(c => new CapabilityAt(c.Id, c.IssueId, c.Position))
            .ToListAsync(ct);
        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);

        var heldLongAgo = await HeldBeforeAsync(
            capabilities.Select(c => c.Id).Where(id => newest.GetValueOrDefault(id)?.Verdict == EfHatchCapabilityVerdict.Holds).ToList(), ct);

        var epics = await OpenEpicsAsync(priorities, ambitionIds, capabilities, ct);

        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var statusById = statuses.ToDictionary(s => s.Id);
        var playbooks = await db.Playbooks.AsNoTracking().ToListAsync(ct);

        // Only an ambition in the implementation column asks why its pass is not
        // running, so only such a row costs the gate. Every row tells what it has
        // spent, but that is one read for all of them, not one each.
        var implementation = Columns.Implementation(statuses);
        var implementationId = implementation?.Id;
        var inPass = ambitions.Where(a => a.StatusId == implementationId).ToList();

        // The gate counts every child, as the queue does, whatever the reader's
        // scope holds: the reader's tree is read unfiltered, so it serves here.
        var family = inPass.Count == 0 ? null : await FamilyGate.ForAsync(db, actors, statuses, ct, priorities);
        var spent = await AmbitionBudget.SpentAsync(db, ambitionIds, ct);
        var decisions = DecisionsUnder(priorities, ambitionIds);
        var now = time.GetUtcNow();

        var rows = new List<AmbitionRowDto>(ambitions.Count);
        foreach (var a in ambitions)
        {
            var open = epics.Where(e => e.ParentId == a.Id).ToList();
            var own = capabilities.Where(c => c.IssueId == a.Id).ToList();
            var counts = CountCapabilities(own, open, newest);
            var (held, flying, waiting, notStarted) = (counts.Holds, counts.InFlight, counts.WaitsOnPerson, counts.NotStarted);

            var budget = AmbitionBudget.Of(a.BudgetUsd, spent[a.Id]);
            var shaping = Dispatch.MatchShapingPress(playbooks, a.ProjectId);
            var shapingStatus = shaping is null ? null : statusById.GetValueOrDefault(shaping.FromStatusId);

            var (stage, why) = AmbitionStage.Of(
                statusById[a.StatusId], statuses, own.Count, held,
                shapingStatus?.Id,
                budgetSpent: budget.Spent,
                passFold: a.StatusId == implementationId ? family?.PassFold(a.Id, a.WipLimit, statuses, now)?.Sentence : null);

            rows.Add(new AmbitionRowDto(
                IssueKey.Format(a.ProjectKey, a.Number),
                a.ProjectKey,
                a.Title,
                a.StatusId,
                a.StatusName,
                stage,
                why,
                a.WipLimit ?? 1,
                own.Count,
                held,
                flying,
                waiting,
                notStarted,
                own.Count(c => newest.GetValueOrDefault(c.Id)?.Verdict == EfHatchCapabilityVerdict.Holds && !heldLongAgo.Contains(c.Id)),
                open.Select(e => new AmbitionOpenEpicDto(
                    IssueKey.Format(e.ProjectKey, e.Number),
                    e.ProjectKey,
                    e.Title,
                    e.StatusId,
                    e.StatusName,
                    e.Serves,
                    e.Why is not null,
                    e.Why)).ToList(),
                AmbitionSummary.Of(a.Description),
                decisions.GetValueOrDefault(a.Id),
                budget,
                priorities.Disclose(a.Id).ChildBeyondScope,
                shapingStatus?.Id,
                shapingStatus?.Name,
                implementation?.Id,
                implementation?.Name));
        }

        // A stable sort: the board order the rows arrived in holds inside a group.
        return rows.OrderBy(r => AmbitionStage.Group(r.Stage)).ToArray();
    }

    /// <summary>
    /// An ambition's capabilities counted once each, in the first way that is true: its newest
    /// verdict holds; an open epic serves it and every one of those waits on a person; an open
    /// epic serves it; none of those. Both <see cref="GetAmbitions"/> and <see cref="GetReport"/>
    /// count through here, so they cannot disagree.
    /// </summary>
    /// <param name="own">The ambition's capabilities.</param>
    /// <param name="open">The epics open directly under it.</param>
    /// <param name="newest">The newest verdict of each capability that has one.</param>
    private static AmbitionCapabilityCountsDto CountCapabilities(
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
    private static string? OffsetRefusal(int offsetMinutes) =>
        offsetMinutes is < -1440 or > 1440
            ? $"an offset from UTC is minutes between -1440 and 1440 - not {offsetMinutes}"
            : null;

    /// <summary>
    /// How far along every ambition the reader may see is, and when it is likely done at the
    /// pace so far: one row each, in board order (column sort order, then rank, then id). A
    /// client matches rows to <see cref="GetAmbitions"/>'s by <c>Key</c>; this route does not
    /// group by stage, which would cost the playbooks and the queue's gate. It reads the columns once,
    /// for the stage of each capability.
    /// </summary>
    /// <param name="projectId">Whose ambitions to read, as <see cref="GetAmbitions"/> takes it.</param>
    /// <param name="key">One ambition's display key, as <see cref="GetAmbitions"/> takes it.</param>
    /// <param name="from">
    /// The start of the range, an ISO 8601 instant. Defaults to fourteen days before <paramref name="to"/>.
    /// A bound that is not an instant, or a range that ends before it begins, is a 400.
    /// </param>
    /// <param name="to">The instant the figures are read at. Defaults to now.</param>
    /// <param name="offsetMinutes">
    /// Minutes east of UTC, between -1440 and 1440, as <c>/api/reports/changelog</c> takes it.
    /// It decides the day a <c>Because</c> entry, a delivery, a closed epic, a filed epic and each
    /// delivered capability in <c>Period</c> fall on. It changes no figure and no instant: <c>Likely</c>
    /// is instants, and the days of the range are drawn by the client.
    /// </param>
    /// <remarks>
    /// The figures are <see cref="AmbitionProgress.At"/>'s, read from the ambition's own
    /// capability events, at <paramref name="to"/> and again at <paramref name="from"/> from the
    /// same events, with <see cref="AmbitionProgress.Moved"/> and <see cref="AmbitionProgress.Because"/>.
    /// The delivery days and scope steps come from those events too, and <c>Period</c> is
    /// <see cref="AmbitionPeriod.Of"/>'s. The open epics are <see cref="GetAmbitions"/>'s, through the
    /// same read. The ambitions, their events, their capabilities, their open and closed epics, the
    /// stories, the epics' links, the newest verdicts, the columns and the report notes are each read once
    /// for the whole scope, so the cost does not grow with the number of ambitions.
    ///
    /// <para><c>Capabilities</c> is one entry per capability the ambition has now, in position order, with
    /// <see cref="CapabilityStage.Of"/>'s stage. Holding, open, serving and waiting are
    /// <see cref="GetAmbitions"/>'s, through the same code as its four counts. The newest verdict and the
    /// open epics are read now, so <paramref name="from"/> and <paramref name="to"/> move no entry. Each entry
    /// also carries its <c>Statement</c> as it stands now and its <c>State</c> (<see cref="CapabilityState"/>),
    /// which comes from the same rule as the four counts, so a dot and the bar cannot disagree.</para>
    ///
    /// <para>Each row carries <c>Summary</c>, the first sentence of the ambition's description as
    /// <see cref="GetAmbitions"/> answers it, and <c>ReadAt</c>, the instant the server read the board:
    /// taken once, first, so it is the same on every row and is not <c>To</c>, which is the instant the
    /// figures are read at. Both come from rows already read, so they add no statement.</para>
    ///
    /// <para><c>ProjectNote</c> is the report note of the ambition's project, where it was written inside the
    /// row's range, both ends included, and null otherwise. It is plain text, and no reader may render it as
    /// markdown or HTML.</para>
    /// </remarks>
    [HttpGet("progress")]
    public async Task<ActionResult<AmbitionProgressDto[]>> GetProgress(
        [FromQuery] List<int>? projectId, [FromQuery] string? key,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0,
        CancellationToken ct = default)
    {
        var readAt = time.GetUtcNow();

        if (RangeBounds.Resolve(from, to, readAt, TimeSpan.FromDays(14), out var start, out var end) is { } refusal)
            return BadRequest(refusal);

        if (OffsetRefusal(offsetMinutes) is { } offsetRefusal)
            return BadRequest(offsetRefusal);

        var projectIds = (projectId ?? []).Distinct().ToList();
        var ambitionsQuery = InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds);

        if (key is not null)
        {
            if (!IssueKey.TryParse(key, out var keyProject, out var keyNumber))
                return BadRequest($"key is not an issue key: {key}");

            ambitionsQuery = ambitionsQuery.WithKey(keyProject, keyNumber);
        }

        var ambitions = await ambitionsQuery
            .OrderBy(i => i.Status!.SortOrder)
            .ThenBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.ProjectId, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Description, i.StartedAt })
            .ToListAsync(ct);
        if (ambitions.Count == 0) return Array.Empty<AmbitionProgressDto>();

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var subjects = ambitions
            .Select(a => new ProgressSubject(a.Id, a.ProjectId, a.ProjectKey, a.Number, a.Title, AmbitionSummary.Of(a.Description), a.StartedAt, start))
            .ToList();

        return (await ProgressRowsAsync(priorities, subjects, end, readAt, offsetMinutes, ct)).Rows.ToArray();
    }

    /// <summary>One ambition the progress arithmetic is run for, and the start of its own range.</summary>
    private sealed record ProgressSubject(
        long Id, int ProjectId, string ProjectKey, int Number, string Title, string Summary, DateTimeOffset? StartedAt, DateTimeOffset From);

    /// <summary>The rows <see cref="ProgressRowsAsync"/> built, and what it read to build them.</summary>
    /// <param name="Rows">One row per subject, in the order the subjects were given.</param>
    /// <param name="Capabilities">Every live capability of those ambitions.</param>
    /// <param name="OpenEpics">The epics open beneath them, by ambition id.</param>
    /// <param name="Newest">The newest verdict of each capability that has one.</param>
    private sealed record ProgressRead(
        List<AmbitionProgressDto> Rows, List<CapabilityRow> Capabilities,
        ILookup<long, OpenEpic> OpenEpics, Dictionary<long, EfHatchCapabilityVerdict> Newest);

    /// <summary>
    /// The progress row of every subject, read once for all of them: the ambitions' events,
    /// capabilities, open and closed epics, stories, links, newest verdicts and their projects'
    /// report notes. Each row is read from its own <c>From</c> to <paramref name="end"/>. Both
    /// progress reads come here, so a row cannot differ between them. <paramref name="readAt"/> is the
    /// instant the caller took the clock, once, before anything was read; every row carries it.
    /// </summary>
    private async Task<ProgressRead> ProgressRowsAsync(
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
            .Where(c => ambitionIds.Contains(c.IssueId))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .Select(c => new CapabilityRow(c.Id, c.IssueId, c.Position, c.Name, c.Statement))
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
    private sealed record CapabilityRow(long Id, long IssueId, int Position, string? Name, string Statement);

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
    /// <see cref="GetAmbitions"/> are.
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
    private async Task<List<OpenEpic>> OpenEpicsAsync(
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
    /// How many hold-level questions wait under each of these ambitions, by its id. Each issue
    /// the reader may see with an open hold question walks up its parents to the first listed
    /// ambition and adds its count there. The walk does not stop at an ancestor the reader
    /// cannot see, and the read's project filter never narrows it, so it can count a question
    /// the tile and a narrowed ballot leave out. A cycle in the parents ends the walk.
    /// </summary>
    private static Dictionary<long, int> DecisionsUnder(PriorityTree priorities, List<long> ambitionIds)
    {
        var listed = ambitionIds.ToHashSet();
        var counts = new Dictionary<long, int>();

        foreach (var (issueId, count) in priorities.VisibleHoldQuestions())
        {
            var seen = new HashSet<long>();
            long? at = issueId;

            while (at is { } id && seen.Add(id))
            {
                if (listed.Contains(id))
                {
                    counts[id] = counts.GetValueOrDefault(id) + count;
                    break;
                }

                at = priorities.TryGet(id, out var row) ? row.ParentId : null;
            }
        }

        return counts;
    }

    /// <summary>
    /// Every ambition that is running or has finished, in one read: its progress row, the day it
    /// finished, its capabilities counted four ways, its budget and its stage, and totals over them.
    /// Beside them, <c>ComingUp</c> lists the ambitions that come next, which the rows do not hold.
    /// </summary>
    /// <param name="projectId">Whose ambitions to read, as <see cref="GetAmbitions"/> takes it.</param>
    /// <param name="from">
    /// The start of the period, an ISO 8601 instant, defaulting to fourteen days before
    /// <paramref name="to"/>; or <c>start</c>, which gives each ambition its own period, from the
    /// start of the reader's day it started on (or was filed on, if it has not started) and held at
    /// <paramref name="to"/> where that is later, and counts every ambition finished before
    /// <paramref name="to"/>, however long ago. A bound that is not an instant, or a range that ends
    /// before it begins, is a 400.
    /// </param>
    /// <param name="to">The instant the figures are read at. Defaults to now.</param>
    /// <param name="offsetMinutes">Minutes east of UTC, as <see cref="GetProgress"/> takes it. It decides every day in the answer.</param>
    /// <remarks>
    /// An ambition is counted when it stands in the implementation column now, or stands in a
    /// terminal column and closed before <paramref name="to"/> and, unless <paramref name="from"/>
    /// is <c>start</c>, at or after the start of the period. Rows are in board order. Each row's
    /// <c>Progress</c> is <see cref="GetProgress"/>'s for that ambition and that range. The counts,
    /// the stage and the columns are read now, not at <paramref name="to"/>, as
    /// <see cref="GetAmbitions"/> reads them, and the stage is not told the pass's own
    /// sentence, so it does not read the queue's gate. The answer's <c>Summary</c> is composed by
    /// <see cref="AmbitionReport.Summary"/> from the totals and the rows alone, in both wordings, and
    /// each row's <c>Reason</c> by <see cref="AmbitionReport.Reason"/>; the period words are read
    /// from the range, with no parameter of their own. Under <c>from=start</c> no row has a likely
    /// range at its start, whatever was recorded before the ambition began, so <c>Moved</c> is
    /// <c>first</c> or null and the summary names no move
    /// (<see cref="AmbitionReport.WithNoRangeAtStart"/>).
    ///
    /// <para><c>ComingUp</c> is its own list, so the rows and the totals do not change with it: the
    /// ambitions in the reader's projects whose stage is <c>ready</c> or <c>shaping</c>, read now whatever
    /// the range is, each with its key, project key, title, stage, capability count and
    /// <see cref="AmbitionSummary.Of"/> of its description. They are in board order, and no date is given.
    /// Draft, running, finished, stopped and shelved ambitions are not listed. It is filled even where no
    /// ambition is counted.</para>
    ///
    /// <para>The answer carries <c>ReadAt</c>, the instant the server read the board, which is the one on
    /// every row's <c>Progress</c> and is there when there are no rows. A card draws its <c>Stage</c> and
    /// <c>Budget</c> from the row and its <c>Summary</c> and <c>Capabilities</c> from <c>Progress</c>, so
    /// nothing under the chart needs a second call.</para>
    /// </remarks>
    [HttpGet("report")]
    public async Task<ActionResult<AmbitionReportDto>> GetReport(
        [FromQuery] List<int>? projectId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0,
        CancellationToken ct = default)
    {
        var (read, refusal) = await ReadReportAsync(projectId, from, to, offsetMinutes, pageDefault: false, ct);

        return read is null ? BadRequest(refusal) : read.Report;
    }

    /// <summary>
    /// The report's read, which <see cref="GetReport"/> answers and <see cref="GetReportPdf"/> prints:
    /// the answer with what it was read from, or the sentence refusing the arguments.
    /// </summary>
    /// <param name="pageDefault">
    /// Whether a request with neither <paramref name="from"/> nor <paramref name="to"/> takes the page's
    /// default period, the reader's today and the thirteen days before it from the start of that day,
    /// rather than fourteen days back from now.
    /// </param>
    private async Task<(AmbitionReportRead? Read, string? Refusal)> ReadReportAsync(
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
        var statuses = await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var statusById = statuses.ToDictionary(s => s.Id);
        int? implementationId = Columns.Implementation(statuses)?.Id;

        var ambitions = await InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds)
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
                i.StatusId,
                i.StartedAt,
                i.CreatedAt,
                i.ClosedAt,
                i.BudgetUsd,
            })
            .ToListAsync(ct);

        var playbooks = await db.Playbooks.AsNoTracking().ToListAsync(ct);
        var comingUp = await ComingUpAsync(projectIds, statuses, statusById, implementationId, playbooks, ct);

        AmbitionReportRead Read(AmbitionReportDto report) => new(report, statuses, projectIds, start, end, covering);

        if (ambitions.Count == 0) return (Read(new AmbitionReportDto(end, readAt, [], AmbitionReport.Totals([]), comingUp)), null);

        // Under from=start each ambition is read from the start of the day it began, but never
        // from after the instant it is read at.
        var subjects = ambitions
            .Select(a =>
            {
                var begun = sinceStart ? AmbitionProgress.StartOfDay(a.StartedAt ?? a.CreatedAt, offsetMinutes) : start;

                return new ProgressSubject(
                    a.Id, a.ProjectId, a.ProjectKey, a.Number, a.Title, AmbitionSummary.Of(a.Description), a.StartedAt, begun > end ? end : begun);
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
                passFold: null);

            rows.Add(new AmbitionReportRowDto(
                progress,
                status.IsTerminal && a.ClosedAt is { } closed ? AmbitionProgress.DayOf(closed, offsetMinutes) : null,
                counts,
                budget,
                stage,
                AmbitionReport.Reason(progress.Because, period, today)));
        }

        var totals = AmbitionReport.Totals(rows);

        return (Read(new AmbitionReportDto(end, readAt, rows, totals, comingUp, AmbitionReport.Summary(rows, totals, period, today, offsetMinutes))), null);
    }

    /// <summary>
    /// <see cref="GetReport"/>'s answer as a Letter-size PDF, named for its project and the last day of the
    /// period: the report the caller's Report mode shows, notes and all, as a file.
    /// </summary>
    /// <param name="projectId">Whose ambitions to read, as <see cref="GetReport"/> takes it.</param>
    /// <param name="from">As <see cref="GetReport"/> takes it. With neither <paramref name="from"/> nor <paramref name="to"/>, the period is the page's two weeks: the reader's today and the thirteen days before it.</param>
    /// <param name="to">As <see cref="GetReport"/> takes it.</param>
    /// <param name="offsetMinutes">As <see cref="GetReport"/> takes it. It decides every day in the file and in its name.</param>
    /// <param name="written"><c>client</c> or <c>team</c>, in any case: who the report is written for. <c>client</c> where left out.</param>
    /// <param name="pdfs">What assembles the printed report and prints it.</param>
    /// <param name="logger">Where a refusal to print is logged, once.</param>
    /// <remarks>
    /// A refusal of the arguments is a 400 in <see cref="GetReport"/>'s words, and <paramref name="written"/> is checked
    /// first. Where nothing can print - no browser, no bundle, a page that did not finish - the answer is a
    /// 503 whose body is the sentence saying why. The file holds the caller's own read, so a project the
    /// caller cannot see is not in its rows, its projects or its name.
    /// </remarks>
    [HttpGet("report.pdf")]
    [Produces("application/pdf")]
    public async Task<IActionResult> GetReportPdf(
        [FromServices] ReportPdf pdfs, [FromServices] ILogger<AmbitionsController> logger,
        [FromQuery] List<int>? projectId, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int offsetMinutes = 0,
        [FromQuery] string? written = null, CancellationToken ct = default)
    {
        if (!ReportPdf.TryReader(written, out var reader))
            return Refused(StatusCodes.Status400BadRequest, $"written is client or team - not \"{written}\"");

        var (read, refusal) = await ReadReportAsync(projectId, from, to, offsetMinutes, pageDefault: true, ct);
        if (read is null) return Refused(StatusCodes.Status400BadRequest, refusal!);

        var report = await pdfs.AssembleAsync(read, reader, offsetMinutes, ct);
        var printed = await pdfs.RenderAsync(report, ct);

        if (!printed.Printed)
        {
            logger.LogWarning("The report did not print: {Sentence}", printed.Sentence);
            return Refused(StatusCodes.Status503ServiceUnavailable, printed.Sentence!);
        }

        return File(printed.Pdf!, "application/pdf", ReportPdf.FileName(report));
    }

    /// <summary>
    /// A refusal of <see cref="GetReportPdf"/>, as plain text. Not an object result: the route produces
    /// <c>application/pdf</c>, a string cannot be formatted as that, and the framework would answer 406
    /// with no body, so the page would have no sentence to show.
    /// </summary>
    private static ContentResult Refused(int status, string sentence) =>
        new() { StatusCode = status, ContentType = "text/plain; charset=utf-8", Content = sentence };

    /// <summary>
    /// The ambitions that come next: those a person has only to start and those being shaped,
    /// in board order. Read now, whatever the report's range is.
    /// </summary>
    /// <remarks>
    /// A candidate is an ambition in the reader's projects that stands in no terminal, deferred or
    /// implementation column. Its stage is <see cref="AmbitionStage.Of"/>'s, told what
    /// <see cref="GetAmbitions"/> tells it, and only <see cref="AmbitionStage.Ready"/> and
    /// <see cref="AmbitionStage.Shaping"/> are kept: a draft has nothing to say yet, and one right of
    /// the implementation column is stopped. Capabilities are counted for all candidates in one read.
    /// </remarks>
    private async Task<IReadOnlyList<AmbitionReportComingDto>> ComingUpAsync(
        List<int> projectIds, List<EfHatchStatus> statuses, Dictionary<int, EfHatchStatus> statusById,
        int? implementationId, List<EfHatchPlaybook> playbooks, CancellationToken ct)
    {
        var candidates = await InProject(db.Issues.AsNoTracking().Where(i => i.Type == Ambition), projectIds)
            .Where(i => i.StatusId != implementationId && !i.Status!.IsTerminal && !i.Status.IsDeferred)
            .OrderBy(i => i.Status!.SortOrder)
            .ThenBy(i => i.Rank)
            .ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.ProjectId, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Description, i.StatusId })
            .ToListAsync(ct);
        if (candidates.Count == 0) return [];

        var ids = candidates.Select(c => c.Id).ToList();
        var counted = await db.Capabilities.AsNoTracking()
            .Where(c => ids.Contains(c.IssueId))
            .GroupBy(c => c.IssueId)
            .Select(g => new { IssueId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.IssueId, g => g.Count, ct);

        var coming = new List<AmbitionReportComingDto>();
        foreach (var c in candidates)
        {
            var capabilities = counted.GetValueOrDefault(c.Id);
            var shaping = Dispatch.MatchShapingPress(playbooks, c.ProjectId);

            var (stage, _) = AmbitionStage.Of(
                statusById[c.StatusId], statuses, capabilities, holds: 0,
                shaping is null ? null : statusById.GetValueOrDefault(shaping.FromStatusId)?.Id,
                budgetSpent: false, passFold: null);
            if (stage is not (AmbitionStage.Ready or AmbitionStage.Shaping)) continue;

            coming.Add(new AmbitionReportComingDto(
                IssueKey.Format(c.ProjectKey, c.Number), c.ProjectKey, c.Title, stage, capabilities, AmbitionSummary.Of(c.Description)));
        }

        return coming;
    }

    /// <summary>
    /// What changed under the reader's ambitions since an instant: capabilities that now
    /// hold, epics carved from an ambition, decisions made without the reader and
    /// hold-level questions still open. Newest first, at most <see cref="WhatChanged.MaxLines"/>,
    /// with a count of any left out.
    /// </summary>
    /// <param name="since">
    /// An ISO 8601 instant, read as UTC where it names no offset. Left out, a
    /// person's read takes the last visit <c>PUT /api/me/visits/ambitions</c> stored, and a
    /// key's, or a first visit's, takes the last seven days: the answer's <c>basis</c> says which.
    /// </param>
    /// <param name="projectId">Whose ambitions to read, as <see cref="GetAmbitions"/> takes it.</param>
    [HttpGet("changes")]
    public async Task<ActionResult<AmbitionChangesDto>> GetChanges(
        [FromQuery] string? since, [FromQuery] List<int>? projectId, CancellationToken ct)
    {
        var projectIds = (projectId ?? []).Distinct().ToList();
        var now = time.GetUtcNow();

        DateTimeOffset from;
        string basis;

        if (!string.IsNullOrWhiteSpace(since))
        {
            // Not IssueMoment: that cuts to the second, and a visit is stored to the tick.
            if (!DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out from))
                return BadRequest("since is not a time: send an ISO 8601 instant such as 2026-11-20T09:00:00Z");
            basis = AmbitionChangeBasis.Given;
        }
        else if (await StoredVisitAsync(ct) is { } visited)
        {
            from = visited;
            basis = AmbitionChangeBasis.Visit;
        }
        else
        {
            from = now.AddDays(-AmbitionChangeBasis.WeekDays);
            basis = AmbitionChangeBasis.Week;
        }

        return await WhatChanged.ReadAsync(db, from, basis, projectIds, ct);
    }

    /// <summary>The caller's last visit to this page, or null for a key, a caller nobody signed in as, and a first visit.</summary>
    private async Task<DateTimeOffset?> StoredVisitAsync(CancellationToken ct)
    {
        if (await caller.IsProgramAsync(ct)) return null;
        if (await actors.PrincipalAsync(ct) is not { } principal) return null;

        return await db.PersonVisits.AsNoTracking()
            .Where(v => v.PersonId == principal.Id && v.Page == PersonVisitPage.Ambitions)
            .Select(v => (DateTimeOffset?)v.VisitedAt)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Of the capabilities given, all of which hold now, those whose unbroken
    /// run of holds began more than seven days ago. The run reaches back that
    /// far when a holds verdict that old has nothing but holds after it, so a
    /// does_not_hold or cannot_tell in between starts the run again. One query
    /// for the whole read.
    /// </summary>
    private async Task<HashSet<long>> HeldBeforeAsync(List<long> holding, CancellationToken ct)
    {
        if (holding.Count == 0) return [];

        var cutoff = time.GetUtcNow() - NewlyHoldingWindow;
        var old = await db.CapabilityVerdicts.AsNoTracking()
            .Where(v => holding.Contains(v.CapabilityId) && v.Verdict == EfHatchCapabilityVerdict.Holds && v.CreatedAt < cutoff)
            .Where(v => !db.CapabilityVerdicts.Any(w => w.CapabilityId == v.CapabilityId && w.Id > v.Id && w.Verdict != EfHatchCapabilityVerdict.Holds))
            .Select(v => v.CapabilityId)
            .Distinct()
            .ToListAsync(ct);

        return old.ToHashSet();
    }

    /// <summary>
    /// One line saying why an epic waits on a person, or null when it does not.
    /// The first of three that is true wins. None names a key or quotes a
    /// reason, because the cause may sit on an ancestor the reader cannot see.
    /// </summary>
    private static string? WaitingWhy(PriorityTree priorities, long epicId, bool held)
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

    /// <summary>The optional project filter.</summary>
    internal static IQueryable<EfHatchIssue> InProject(IQueryable<EfHatchIssue> issues, List<int> projectIds) =>
        projectIds.Count > 0 ? issues.Where(i => projectIds.Contains(i.ProjectId)) : issues;
}
