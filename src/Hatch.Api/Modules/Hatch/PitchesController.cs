using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Pitches: an idea put to a project for a yes or a no, before it is an issue.
/// A person or a key files one; anybody who can see the project reads it. The
/// verdict is its own route - see docs/hatch.md, "Pitch".
/// </summary>
[ApiController]
[Route("api/pitches")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class PitchesController(
    HatchContext db, ICallerIdentity caller, IProjectAccess access, TimeProvider time, IssueClaims claims) : ControllerBase
{
    private const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>
    /// With no <c>order</c>: waiting pitches first, oldest first, so the
    /// longest-waiting is at the top; then the decided ones, the most recently
    /// decided first. <c>UpdatedAt</c> is the time of the decision, so a
    /// verdict must set it. <c>order=agents</c> puts the pitches the keys favour
    /// first, <c>asked</c> the most asked, <c>oldest</c> the oldest of every
    /// state; each ends oldest first, then by id, so a page is stable.
    /// <c>unjudged</c> drops what the caller has already given a verdict on.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<PitchesPageDto>> GetPitches(
        [FromQuery] List<int>? projectId,
        [FromQuery] string? state,
        [FromQuery] List<string>? sourceKind,
        [FromQuery] string? source,
        [FromQuery] int limit = DefaultLimit,
        [FromQuery] int offset = 0,
        [FromQuery] string? order = null,
        [FromQuery] bool unjudged = false,
        CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"a limit is between 1 and {MaxLimit} - not {limit}");

        if (offset < 0)
            return BadRequest($"an offset is not negative - not {offset}");

        if (state is not null && !PitchStates.All.Contains(state))
            return BadRequest($"a state is one of {string.Join(", ", PitchStates.All)} - not \"{state}\"");

        var kinds = (sourceKind ?? []).Distinct().ToList();
        if (kinds.FirstOrDefault(k => !PitchSourceKinds.All.Contains(k)) is { } badKind)
            return BadRequest($"a source kind is one of {string.Join(", ", PitchSourceKinds.All)} - not \"{badKind}\"");

        if (order is not null && !PitchOrders.All.Contains(order))
            return BadRequest($"an order is one of {string.Join(", ", PitchOrders.All)} - not \"{order}\"");

        var query = Filtered(projectId, state, kinds, source);

        // A verdict is the caller's when the name and the person-or-key both
        // match, so a person and a key of one name are two callers.
        if (unjudged)
        {
            var actor = await caller.ActorNameAsync(ct);
            var byKey = await caller.IsProgramAsync(ct);
            query = query.Where(p => !db.PitchVerdicts.Any(v => v.PitchId == p.Id && v.Actor == actor && v.ByKey == byKey));
        }

        var total = await query.CountAsync(ct);

        var latest = db.PitchVerdicts.AsNoTracking().LatestByKey();
        var counted = query.Select(p => new
        {
            p.Id, p.ProjectId, ProjectKey = p.Project!.Key, p.Title, p.Body,
            p.SourceKind, p.Source, p.FiledBy, p.FiledByKey, p.State, p.Asked,
            IssueProjectKey = p.Issue == null ? null : p.Issue.Project!.Key,
            IssueNumber = p.Issue == null ? 0 : p.Issue.Number,
            p.CreatedAt, p.UpdatedAt,
            Yes = latest.Count(v => v.PitchId == p.Id && v.Call == PitchCalls.Yes),
            YesDesign = latest.Count(v => v.PitchId == p.Id && v.Call == PitchCalls.YesDesign),
            No = latest.Count(v => v.PitchId == p.Id && v.Call == PitchCalls.No),
        });

        // Every order ends on the id, so the same page twice is the same page.
        var ordered = order switch
        {
            PitchOrders.Agents => counted
                .OrderByDescending(r => r.Yes + r.YesDesign - r.No).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id),
            PitchOrders.Asked => counted
                .OrderByDescending(r => r.Asked).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id),
            PitchOrders.Oldest => counted
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id),
            _ => counted
                .OrderBy(r => r.State == PitchStates.Waiting ? 0 : 1)
                .ThenBy(r => r.State == PitchStates.Waiting ? r.CreatedAt : (DateTimeOffset?)null)
                .ThenByDescending(r => r.State == PitchStates.Waiting ? (DateTimeOffset?)null : r.UpdatedAt)
                .ThenBy(r => r.Id),
        };

        var rows = await ordered.Skip(offset).Take(limit).ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();
        var links = await PitchLinks.ReadAsync(db, ids, ct);
        var areas = await AreasOfAsync(db, ids, ct);

        var pitches = rows
            .Select(r => new PitchDto(
                r.Id, r.ProjectId, r.ProjectKey, r.Title, r.Body,
                r.SourceKind, r.Source, r.FiledBy, r.FiledByKey, r.State, r.Asked,
                r.IssueProjectKey is null ? null : IssueKey.Format(r.IssueProjectKey, r.IssueNumber),
                r.CreatedAt, r.UpdatedAt,
                Agents: new PitchAgentsDto(r.Yes, r.YesDesign, r.No),
                DrewOn: links.For(r.Id).DrewOn, DrawnOnBy: links.For(r.Id).DrawnOnBy,
                Area: areas.GetValueOrDefault(r.Id)))
            .ToList();

        return new PitchesPageDto(pitches, total);
    }

    /// <summary>
    /// How many pitches match, per source: an outside pitch by the source it came
    /// from, every other kind by its kind alone. Takes the same <c>projectId</c>
    /// and <c>state</c> as the list, through the same filter, so a count and the
    /// list it stands for cannot disagree. Groups with none are not listed.
    /// </summary>
    [HttpGet("sources")]
    public async Task<ActionResult<PitchSourcesDto>> GetPitchSources(
        [FromQuery] List<int>? projectId,
        [FromQuery] string? state,
        CancellationToken ct = default)
    {
        if (state is not null && !PitchStates.All.Contains(state))
            return BadRequest($"a state is one of {string.Join(", ", PitchStates.All)} - not \"{state}\"");

        var groups = await Filtered(projectId, state, [], null)
            .GroupBy(p => new { p.SourceKind, Source = p.SourceKind == PitchSourceKinds.Outside ? p.Source : null })
            .Select(g => new { g.Key.SourceKind, g.Key.Source, Count = g.Count() })
            .ToListAsync(ct);

        var sources = groups
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.SourceKind, StringComparer.Ordinal)
            .ThenBy(g => g.Source, StringComparer.Ordinal)
            .Select(g => new PitchSourceCountDto(g.SourceKind, g.Source, g.Count))
            .ToList();

        return new PitchSourcesDto(sources);
    }

    /// <summary>
    /// The pitches the caller can see that match every filter given. An empty
    /// list of projects or kinds filters nothing. Shared by the list and the
    /// counts so they cannot drift.
    /// </summary>
    private IQueryable<EfHatchPitch> Filtered(List<int>? projectId, string? state, List<string> kinds, string? source)
    {
        var query = db.Pitches.AsNoTracking().AsQueryable();

        var projectIds = (projectId ?? []).Distinct().ToList();
        if (projectIds.Count > 0) query = query.Where(p => projectIds.Contains(p.ProjectId));
        if (state is not null) query = query.Where(p => p.State == state);
        if (kinds.Count > 0) query = query.Where(p => kinds.Contains(p.SourceKind));
        if (source is not null) query = query.Where(p => p.Source == source);
        return query;
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<PitchDto>> GetPitch(long id, CancellationToken ct) =>
        await ReadAsync(db, access, id, ct) is { } pitch ? pitch : NotFound();

    /// <summary>
    /// One pitch with its verdicts, newest first, or null where there is none
    /// the caller can see. Shared with <see cref="PitchVerdictsController"/>,
    /// which answers with the pitch as it now stands.
    /// </summary>
    internal static async Task<PitchDto?> ReadAsync(HatchContext db, IProjectAccess access, long id, CancellationToken ct)
    {
        var row = await db.Pitches.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.ProjectId, ProjectKey = p.Project!.Key, p.Title, p.Body,
                p.SourceKind, p.Source, p.FiledBy, p.FiledByKey, p.State, p.Asked,
                IssueProjectKey = p.Issue == null ? null : p.Issue.Project!.Key,
                IssueNumber = p.Issue == null ? 0 : p.Issue.Number,
                p.CreatedAt, p.UpdatedAt,
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return null;

        var verdictRows = await db.PitchVerdicts.AsNoTracking()
            .Where(v => v.PitchId == id)
            .OrderByDescending(v => v.At).ThenByDescending(v => v.Id)
            .Select(v => new
            {
                v.Id, v.Actor, v.ByKey, v.Call, v.Reason, v.At, v.Started,
                SameAsProjectKey = v.SameAsIssue == null ? null : v.SameAsIssue.Project!.Key,
                SameAsNumber = v.SameAsIssue == null ? 0 : v.SameAsIssue.Number,
            })
            .ToListAsync(ct);

        var verdicts = verdictRows
            .Select(v => new PitchVerdictDto(
                v.Id, v.Actor, v.ByKey, v.Call, v.Reason, v.At,
                v.SameAsProjectKey is null ? null : IssueKey.Format(v.SameAsProjectKey, v.SameAsNumber),
                v.Started))
            .ToList();

        // Each key's latest call, however many the pitch has had from it.
        var calls = await db.PitchVerdicts.AsNoTracking().LatestByKey()
            .Where(v => v.PitchId == id)
            .GroupBy(v => v.Call)
            .Select(g => new { Call = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        int Counted(string call) => calls.Where(c => c.Call == call).Sum(c => c.Count);

        var canFile = await access.CanApproveAsync(row.ProjectId, ct);
        var links = (await PitchLinks.ReadAsync(db, [id], ct)).For(id);
        var area = (await AreasOfAsync(db, [id], ct)).GetValueOrDefault(id);
        var hasLadder = await AreaWrites.HasLadderAsync(db, row.ProjectId, ct);

        return new PitchDto(
            row.Id, row.ProjectId, row.ProjectKey, row.Title, row.Body,
            row.SourceKind, row.Source, row.FiledBy, row.FiledByKey, row.State, row.Asked,
            row.IssueProjectKey is null ? null : IssueKey.Format(row.IssueProjectKey, row.IssueNumber),
            row.CreatedAt, row.UpdatedAt, verdicts, canFile,
            new PitchAgentsDto(Counted(PitchCalls.Yes), Counted(PitchCalls.YesDesign), Counted(PitchCalls.No)),
            links.DrewOn, links.DrawnOnBy, area, hasLadder);
    }

    /// <summary>The area each of these pitches made, by pitch, for those that made one. One query however many are named.</summary>
    private static async Task<Dictionary<long, PitchAreaDto>> AreasOfAsync(HatchContext db, List<long> pitchIds, CancellationToken ct)
    {
        if (pitchIds.Count == 0) return [];

        return await db.Areas.AsNoTracking()
            .Where(a => a.PitchId != null && pitchIds.Contains(a.PitchId.Value))
            .ToDictionaryAsync(a => a.PitchId!.Value, a => new PitchAreaDto(a.Id, a.Name), ct);
    }

    [HttpPost]
    public async Task<ActionResult<PitchDto>> AddPitch(PitchCreateRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return BadRequest("a pitch needs a title");
        if (title.Length > EfHatchIssue.MaxTitleLength)
            return BadRequest($"a pitch's title is at most {EfHatchIssue.MaxTitleLength} characters");

        var body = request.Body?.Trim();
        if (string.IsNullOrEmpty(body)) return BadRequest("a pitch needs a body");
        if (body.Length > EfHatchIssue.MaxSpecificationLength)
            return BadRequest($"a pitch's body is at most {EfHatchIssue.MaxSpecificationLength} characters");

        if (request.ProjectId is not { } projectId) return BadRequest("a pitch needs a project");

        // The query filter hides a project the caller cannot see, so a hidden
        // project and a missing one answer alike and nothing leaks.
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId && p.Kind == ProjectKinds.Board)
            .Select(p => new { p.Id, p.Key })
            .FirstOrDefaultAsync(ct);
        if (project is null) return NotFound($"there is no project {projectId}");

        string sourceKind, source, filedBy;
        bool filedByKey;

        filedBy = await caller.ActorNameAsync(ct);
        filedByKey = await caller.IsProgramAsync(ct);

        if (request.BrainstormKey is { } brainstormKey)
        {
            if (!IssueKey.TryParse(brainstormKey, out var issueProjectKey, out var number))
                return BadRequest($"\"{brainstormKey}\" is not an issue key");

            var issue = await db.Issues.AsNoTracking()
                .WithKey(issueProjectKey, number)
                .Select(i => new { i.ProjectId, i.Type })
                .FirstOrDefaultAsync(ct);

            var formatted = IssueKey.Format(issueProjectKey, number);
            if (issue is null) return BadRequest($"there is no issue {formatted}");
            if (issue.ProjectId != project.Id)
                return BadRequest($"{formatted} is in another project, not {project.Key}");
            if (issue.Type != "brainstorm")
                return BadRequest($"{formatted} is {(issue.Type is ['a' or 'e' or 'i' or 'o' or 'u', ..] ? "an" : "a")} {issue.Type}, not a brainstorm");

            sourceKind = PitchSourceKinds.Brainstorm;
            source = formatted;
        }
        else
        {
            sourceKind = filedByKey ? PitchSourceKinds.Key : PitchSourceKinds.Person;
            source = filedBy;
        }

        // The seeds are all checked before anything is written, so a refusal
        // leaves no row and the one save below writes the pitch and its links.
        var seedIds = (request.SeedIds ?? []).Distinct().ToList();
        if (seedIds.Count > PitchSeedLimits.Max)
            return BadRequest($"a pitch draws on at most {PitchSeedLimits.Max} seeds - not {seedIds.Count}");

        // The query filter hides a pitch in a project the caller cannot see, so
        // that one answers as a missing one.
        var found = seedIds.Count == 0
            ? []
            : await db.Pitches.AsNoTracking()
                .Where(p => seedIds.Contains(p.Id))
                .Select(p => new { p.Id, p.ProjectId, p.SourceKind })
                .ToDictionaryAsync(p => p.Id, ct);
        foreach (var seedId in seedIds)
        {
            if (!found.TryGetValue(seedId, out var seed)) return BadRequest($"there is no pitch {seedId}");
            if (seed.ProjectId != project.Id) return BadRequest($"pitch {seedId} is in another project, not {project.Key}");
            if (seed.SourceKind != PitchSourceKinds.Outside) return BadRequest($"pitch {seedId} is not from outside");
        }

        var now = time.GetUtcNow();

        // What the key was working when it filed, so it cannot also give the
        // call: the newest live claim, should it hold several.
        long? filedDuringIssueId = sourceKind != PitchSourceKinds.Key ? null : await db.Issues.AsNoTracking()
            .Where(claims.Live(now))
            .Where(i => i.ClaimedBy == filedBy)
            .OrderByDescending(i => i.ClaimedAt).ThenByDescending(i => i.Id)
            .Select(i => (long?)i.Id)
            .FirstOrDefaultAsync(ct);

        var pitch = new EfHatchPitch
        {
            ProjectId = project.Id,
            FiledDuringIssueId = filedDuringIssueId,
            Title = title,
            Body = body,
            SourceKind = sourceKind,
            Source = source,
            FiledBy = filedBy,
            FiledByKey = filedByKey,
            State = PitchStates.Waiting,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Pitches.Add(pitch);
        foreach (var seedId in seedIds)
            db.PitchSeeds.Add(new EfHatchPitchSeed { PitchId = 0, Pitch = pitch, SeedId = seedId });
        await db.SaveChangesAsync(ct);

        var links = (await PitchLinks.ReadAsync(db, [pitch.Id], ct)).For(pitch.Id);

        var dto = new PitchDto(
            pitch.Id, project.Id, project.Key, pitch.Title, pitch.Body,
            pitch.SourceKind, pitch.Source, pitch.FiledBy, pitch.FiledByKey, pitch.State, pitch.Asked,
            null, pitch.CreatedAt, pitch.UpdatedAt, Agents: new PitchAgentsDto(0, 0, 0),
            DrewOn: links.DrewOn, DrawnOnBy: links.DrawnOnBy);

        return Created($"/api/pitches/{pitch.Id}", dto);
    }

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// A batch of ideas from a program outside Hatch, all under one source
    /// name. An idea sent again - the same ref, or with no ref the same title
    /// bar case and spacing - raises that pitch's count instead of making a
    /// second pitch. All or nothing: every idea is checked before one is written.
    /// </summary>
    [HttpPost("batch")]
    public async Task<ActionResult<PitchBatchResultDto>> AddPitchBatch(PitchBatchRequest request, CancellationToken ct)
    {
        var source = request.Source?.Trim();
        if (string.IsNullOrEmpty(source)) return BadRequest("a batch needs a source");
        if (!Regex.IsMatch(source, PitchBatchLimits.SourcePattern, RegexOptions.None, RegexTimeout))
            return BadRequest($"a source is 1 to 40 lowercase letters, digits or hyphens - not \"{source}\"");

        if (request.ProjectId is not { } projectId) return BadRequest("a batch needs a project");

        // The same scoped read AddPitch makes, so a hidden project and a
        // missing one answer alike and nothing leaks.
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId && p.Kind == ProjectKinds.Board)
            .Select(p => new { p.Id })
            .FirstOrDefaultAsync(ct);
        if (project is null) return NotFound($"there is no project {projectId}");

        var sent = request.Pitches ?? [];
        if (sent.Count > PitchBatchLimits.MaxBatchSize)
            return BadRequest($"a batch is at most {PitchBatchLimits.MaxBatchSize} pitches - not {sent.Count}");

        var items = new List<BatchItem>(sent.Count);
        for (var i = 0; i < sent.Count; i++)
        {
            var place = $"pitch {i + 1}";
            var item = sent[i];
            if (item is null) return BadRequest($"{place}: a pitch needs a title and a body");

            var title = item.Title?.Trim();
            if (string.IsNullOrEmpty(title)) return BadRequest($"{place}: a pitch needs a title");
            if (title.Length > EfHatchIssue.MaxTitleLength)
                return BadRequest($"{place}: a pitch's title is at most {EfHatchIssue.MaxTitleLength} characters");

            var body = item.Body?.Trim();
            if (string.IsNullOrEmpty(body)) return BadRequest($"{place}: a pitch needs a body");
            if (body.Length > PitchBatchLimits.MaxBodyLength)
                return BadRequest($"{place}: a pitch's body is at most {PitchBatchLimits.MaxBodyLength} characters");

            var reference = item.Ref?.Trim();
            if (reference is { Length: > PitchBatchLimits.MaxRefLength })
                return BadRequest($"{place}: a pitch's ref is at most {PitchBatchLimits.MaxRefLength} characters");

            var asked = item.Asked ?? PitchBatchLimits.MinAsked;
            if (asked is < PitchBatchLimits.MinAsked or > PitchBatchLimits.MaxAsked)
                return BadRequest($"{place}: asked is between {PitchBatchLimits.MinAsked} and {PitchBatchLimits.MaxAsked} - not {asked}");

            var matchKey = Regex.Replace(reference is { Length: > 0 } ? reference : title, @"\s+", " ", RegexOptions.None, RegexTimeout)
                .ToLowerInvariant();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(matchKey))).ToLowerInvariant();
            items.Add(new BatchItem(title, body, asked, matchKey, hash));
        }

        var filedBy = await caller.ActorNameAsync(ct);
        var filedByKey = await caller.IsProgramAsync(ct);
        var hashes = items.Select(i => i.Hash).Distinct().ToList();

        // Two batches at once may both find an idea unseen and both add it;
        // the unique index keeps the second out, and the second then finds
        // the first's pitch on its one more try.
        for (var attempt = 1; ; attempt++)
        {
            await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            db.ChangeTracker.Clear();

            var byHash = new Dictionary<string, EfHatchPitch>();
            if (hashes.Count > 0)
            {
                var existing = await db.Pitches
                    .Where(p => p.ProjectId == project.Id && p.SourceKind == PitchSourceKinds.Outside
                        && p.Source == source && hashes.Contains(p.MatchHash!))
                    .ToListAsync(ct);
                foreach (var p in existing) byHash[p.MatchHash!] = p;
            }

            var now = time.GetUtcNow();
            var landed = new List<(EfHatchPitch Pitch, string Outcome)>(items.Count);
            foreach (var item in items)
            {
                if (byHash.TryGetValue(item.Hash, out var pitch))
                {
                    if (item.Asked > pitch.Asked)
                    {
                        pitch.Asked = item.Asked;
                        landed.Add((pitch, PitchBatchOutcomes.Raised));
                    }
                    else
                    {
                        landed.Add((pitch, PitchBatchOutcomes.Unchanged));
                    }
                    continue;
                }

                pitch = new EfHatchPitch
                {
                    ProjectId = project.Id,
                    Title = item.Title,
                    Body = item.Body,
                    SourceKind = PitchSourceKinds.Outside,
                    Source = source,
                    Asked = item.Asked,
                    MatchKey = item.MatchKey,
                    MatchHash = item.Hash,
                    FiledBy = filedBy,
                    FiledByKey = filedByKey,
                    State = PitchStates.Waiting,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Pitches.Add(pitch);
                byHash[item.Hash] = pitch;
                landed.Add((pitch, PitchBatchOutcomes.Created));
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (attempt < 2 && e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Disposed without a commit, the transaction rolls back.
                continue;
            }

            if (transaction is not null) await transaction.CommitAsync(ct);

            var results = landed.Select(l => new PitchBatchItemResultDto(l.Pitch.Id, l.Outcome)).ToList();
            return new PitchBatchResultDto(
                results,
                results.Count(r => r.Outcome == PitchBatchOutcomes.Created),
                results.Count(r => r.Outcome == PitchBatchOutcomes.Raised),
                results.Count(r => r.Outcome == PitchBatchOutcomes.Unchanged));
        }
    }

    private sealed record BatchItem(string Title, string Body, int Asked, string MatchKey, string Hash);
}
