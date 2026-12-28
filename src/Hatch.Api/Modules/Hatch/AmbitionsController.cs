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

    /// <summary>How long a run of holds may have lasted and still be new.</summary>
    private static readonly TimeSpan NewlyHoldingWindow = TimeSpan.FromDays(7);

    /// <summary>The reads this controller shares with a report printed with no request.</summary>
    private AmbitionReads Reads => new(db, actors, time);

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
    /// has cost. <c>summary</c> is <see cref="AmbitionSummary.Of"/> of the Specification, or of the description where there is none.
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
                i.Specification,
                i.CreatedBy,
                i.StartedAt,
            })
            .ToListAsync(ct);
        if (ambitions.Count == 0) return Array.Empty<AmbitionRowDto>();

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var ambitionIds = ambitions.Select(a => a.Id).ToList();

        var capabilities = await db.Capabilities.AsNoTracking()
            .Where(c => c.IssueId != null && ambitionIds.Contains(c.IssueId.Value))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .Select(c => new AmbitionReads.CapabilityAt(c.Id, c.IssueId!.Value, c.Position!.Value))
            .ToListAsync(ct);
        var newest = await IssueCapabilitiesController.NewestVerdictsAsync(db, capabilities.Select(c => c.Id), ct);

        var heldLongAgo = await HeldBeforeAsync(
            capabilities.Select(c => c.Id).Where(id => newest.GetValueOrDefault(id)?.Verdict == EfHatchCapabilityVerdict.Holds).ToList(), ct);

        var epics = await Reads.OpenEpicsAsync(priorities, ambitionIds, capabilities, ct);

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
            var counts = AmbitionReads.CountCapabilities(own, open, newest);
            var (held, flying, waiting, notStarted) = (counts.Holds, counts.InFlight, counts.WaitsOnPerson, counts.NotStarted);

            var budget = AmbitionBudget.Of(a.BudgetUsd, spent[a.Id]);
            var shaping = Dispatch.MatchShapingPress(playbooks, a.ProjectId);
            var shapingStatus = shaping is null ? null : statusById.GetValueOrDefault(shaping.FromStatusId);

            var (stage, why) = AmbitionStage.Of(
                statusById[a.StatusId], statuses, own.Count, held,
                shapingStatus?.Id,
                budgetSpent: budget.Spent,
                passFold: a.StatusId == implementationId ? family?.PassFold(a.Id, a.WipLimit, statuses, now, shapingStatus)?.Sentence : null,
                nothingToShape: Dispatch.NothingToShape(a.CreatedBy, a.StartedAt));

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
                AmbitionSummary.Of(IssueTexts.Chosen(a.Description, a.Specification)),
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

        if (AmbitionReads.OffsetRefusal(offsetMinutes) is { } offsetRefusal)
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
            .Select(i => new { i.Id, i.ProjectId, ProjectKey = i.Project!.Key, i.Number, i.Title, i.Description, i.Specification, i.StartedAt })
            .ToListAsync(ct);
        if (ambitions.Count == 0) return Array.Empty<AmbitionProgressDto>();

        var priorities = await PriorityTree.ForReaderAsync(db, actors, ct);
        var subjects = ambitions
            .Select(a => new AmbitionReads.ProgressSubject(a.Id, a.ProjectId, a.ProjectKey, a.Number, a.Title, AmbitionSummary.Of(IssueTexts.Chosen(a.Description, a.Specification)), a.StartedAt, start))
            .ToList();

        return (await Reads.ProgressRowsAsync(priorities, subjects, end, readAt, offsetMinutes, ct)).Rows.ToArray();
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
        var (read, refusal) = await Reads.ReportAsync(projectId, from, to, offsetMinutes, pageDefault: false, ct);

        return read is null ? BadRequest(refusal) : read.Report;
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
            return Refused(StatusCodes.Status400BadRequest, ReportPdf.ReaderRefusal(written));

        var (read, refusal) = await Reads.ReportAsync(projectId, from, to, offsetMinutes, pageDefault: true, ct);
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

    /// <summary>The optional project filter.</summary>
    internal static IQueryable<EfHatchIssue> InProject(IQueryable<EfHatchIssue> issues, List<int> projectIds) =>
        projectIds.Count > 0 ? issues.Where(i => projectIds.Contains(i.ProjectId)) : issues;
}
