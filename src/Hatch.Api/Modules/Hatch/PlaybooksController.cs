using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The matrix an agent is dispatched by: for a transition and a set of issue
/// types, what to say, which model to say it to, and how hard to think.
///
/// The split down the middle of this controller is the whole design. Reading is
/// open to an API key, because an agent has to be told what it was dispatched
/// with. Writing is not: <see cref="RequireAdminAttribute"/> which accepts
/// no key refuses one outright, so the rows that choose an agent's
/// instructions, its model and its budget can only be changed by a person at a
/// browser.
/// </summary>
/// <remarks>
/// That refusal is not a guess about what an agent would do with the write. It
/// is the one edge in this graph that closes a loop: an agent that can widen
/// its own prompt and raise its own effort has no fixed point to settle at, and
/// the failure is unbounded spend rather than a wrong answer. Cutting the edge
/// costs nothing - nobody wants a tracker that retunes itself unwatched - and
/// it is cut here rather than asked for politely in a prompt.
/// </remarks>
[ApiController]
[Route("api/playbooks")]
public class PlaybooksController(HatchContext db, TimeProvider time, ICallerIdentity caller, ModelFamilies? families = null) : ControllerBase
{
    /// <summary>Every row, in board order - the order the page draws them in.</summary>
    [HttpGet]
    [RequireRole(PersonRole.User, AcceptKey = true)]
    public async Task<ActionResult<IReadOnlyList<PlaybookDto>>> GetPlaybooks(CancellationToken ct)
    {
        var rows = await db.Playbooks.AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .Include(p => p.Project)
            .ToListAsync(ct);

        var statuses = await OrderedStatusesAsync(ct);

        return rows
            .OrderBy(p => p.FromStatus!.SortOrder)
            .ThenBy(p => p.ToStatus!.SortOrder)
            .ThenBy(p => p.Types, StringComparer.Ordinal)
            .Select(p => ToDto(p, statuses))
            .ToList();
    }

    [HttpPost]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<PlaybookDto>> CreatePlaybook(PlaybookCreateRequest request, CancellationToken ct)
    {
        if (await PlaybookWrites.Refusal(caller, Request, ct) is { } refusal) return refusal;

        var types = EfHatchPlaybook.NormalizeTypes(request.Types);
        var shape = request.Shape?.Trim() ?? EfHatchPlaybook.DefaultShape;
        if (PlaybookFile.InvalidShape(shape) is { } shapeError) return BadRequest(shapeError);

        int? projectId = null;
        if (request.ProjectId is not null)
        {
            var (value, projectIdError) = PlaybookPatches.ParseProjectId(request.ProjectId);
            if (projectIdError is not null) return BadRequest(projectIdError);
            projectId = value;
        }
        if (projectId is not null)
        {
            var project = await db.Projects
                .Where(p => p.Id == projectId)
                .Select(p => new { p.Key, p.RepoSourced })
                .FirstOrDefaultAsync(ct);
            if (project is null) return BadRequest($"there is no project {projectId}");
            if (project.RepoSourced)
                return BadRequest($"project {project.Key} reads its playbooks from .hatch/playbooks.yaml on its trunk, not from a row here");
        }

        if (await PlaybookPatches.Refusal(db, request.FromStatusId, request.ToStatusId, types, shape, projectId, id: null, ct) is { } error)
            return BadRequest(error);

        var isCheck = request.IsCheck ?? false;
        var answersQuestions = request.AnswersQuestions ?? false;
        var worksOutChanges = request.WorksOutChanges ?? false;
        var shapesAmbition = request.ShapesAmbition ?? false;
        var designs = request.Designs ?? false;
        var splits = request.Splits ?? false;
        if (PlaybookPatches.MoreThanOneKind(isCheck, answersQuestions, worksOutChanges, shapesAmbition, designs, splits))
            return BadRequest(PlaybookPatches.OneKindRefusal);

        var prompt = request.Prompt?.Trim() ?? "";
        if (PlaybookFile.InvalidPrompt(prompt) is { } promptError) return BadRequest(promptError);

        var model = request.Model?.Trim() ?? EfHatchPlaybook.DefaultModel;
        var effort = request.Effort?.Trim() ?? EfHatchPlaybook.DefaultEffort;
        if (PlaybookPatches.InvalidDispatch(model, effort, families) is { } dispatchError) return BadRequest(dispatchError);

        string? localModel = null;
        if (request.LocalModel?.Trim() is { Length: > 0 } trimmedLocalModel)
        {
            if (PlaybookFile.InvalidLocalModel(trimmedLocalModel, families) is { } localModelError)
                return BadRequest(localModelError);
            localModel = trimmedLocalModel;
        }

        int? budget = null;
        if (request.Budget is not null)
        {
            var (value, budgetError) = PlaybookFile.ParseBudget(request.Budget);
            if (budgetError is not null) return BadRequest(budgetError);
            budget = value;
        }

        int? briefLimit = null;
        if (request.BriefLimit is not null)
        {
            var (value, briefLimitError) = PlaybookFile.ParseBriefLimit(request.BriefLimit);
            if (briefLimitError is not null) return BadRequest(briefLimitError);
            briefLimit = value;
        }

        int? quietLimitSeconds = null;
        if (request.QuietLimitSeconds is not null)
        {
            var (value, quietLimitError) = PlaybookFile.ParseQuietLimit(request.QuietLimitSeconds);
            if (quietLimitError is not null) return BadRequest(quietLimitError);
            quietLimitSeconds = value;
        }

        int? maxRunSeconds = null;
        if (request.MaxRunSeconds is not null)
        {
            var (value, maxRunError) = PlaybookFile.ParseMaxRun(request.MaxRunSeconds);
            if (maxRunError is not null) return BadRequest(maxRunError);
            maxRunSeconds = value;
        }

        var deniedTools = EfHatchPlaybook.NormalizeDeniedTools(request.DeniedTools);
        if (PlaybookFile.InvalidDeniedTools(deniedTools) is { } deniedToolsError) return BadRequest(deniedToolsError);

        var now = time.GetUtcNow();
        var playbook = new EfHatchPlaybook
        {
            FromStatusId = request.FromStatusId,
            ToStatusId = request.ToStatusId,
            Types = types,
            Shape = shape,
            Prompt = prompt,
            Model = model,
            Effort = effort,
            Budget = budget,
            BriefLimit = briefLimit,
            QuietLimitSeconds = quietLimitSeconds,
            MaxRunSeconds = maxRunSeconds,
            LocalModel = localModel,
            DeniedTools = EfHatchPlaybook.WriteDeniedTools(deniedTools),
            IsCheck = request.IsCheck ?? false,
            AnswersQuestions = request.AnswersQuestions ?? false,
            WorksOutChanges = request.WorksOutChanges ?? false,
            ShapesAmbition = shapesAmbition,
            Designs = designs,
            Splits = splits,
            ProjectId = projectId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Playbooks.Add(playbook);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetPlaybooks), await LoadDtoAsync(playbook.Id, ct));
    }

    [HttpPatch("{id:int}")]
    [RequireRole(PersonRole.User)]
    public async Task<ActionResult<PlaybookDto>> PatchPlaybook(int id, PlaybookPatchRequest request, CancellationToken ct)
    {
        if (await PlaybookWrites.Refusal(caller, Request, ct) is { } refusal) return refusal;

        var playbook = await db.Playbooks.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (playbook is null) return NotFound();

        var current = PlaybookState.Of(playbook);
        if (await PlaybookPatches.RefusalAsync(db, id, current, request, families, ct) is { } error)
            return BadRequest(error);

        var next = PlaybookPatches.Apply(current, request);
        playbook.FromStatusId = next.FromStatusId;
        playbook.ToStatusId = next.ToStatusId;
        playbook.Types = next.Types;
        playbook.Shape = next.Shape;
        playbook.Prompt = next.Prompt;
        playbook.Model = next.Model;
        playbook.Effort = next.Effort;
        playbook.Budget = next.Budget;
        playbook.BriefLimit = next.BriefLimit;
        playbook.QuietLimitSeconds = next.QuietLimitSeconds;
        playbook.MaxRunSeconds = next.MaxRunSeconds;
        playbook.LocalModel = next.LocalModel;
        playbook.DeniedTools = next.DeniedTools;
        playbook.IsCheck = next.IsCheck;
        playbook.AnswersQuestions = next.AnswersQuestions;
        playbook.WorksOutChanges = next.WorksOutChanges;
        playbook.ShapesAmbition = next.ShapesAmbition;
        playbook.Designs = next.Designs;
        playbook.Splits = next.Splits;
        playbook.ProjectId = next.ProjectId;
        playbook.UpdatedAt = time.GetUtcNow();

        await db.SaveChangesAsync(ct);
        return await LoadDtoAsync(id, ct);
    }

    [HttpDelete("{id:int}")]
    [RequireRole(PersonRole.User)]
    public async Task<IActionResult> DeletePlaybook(int id, CancellationToken ct)
    {
        if (await PlaybookWrites.Refusal(caller, Request, ct) is { } refusal) return refusal;

        var playbook = await db.Playbooks.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (playbook is null) return NotFound();

        db.Playbooks.Remove(playbook);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---- Reading back ----

    private async Task<PlaybookDto> LoadDtoAsync(int id, CancellationToken ct)
    {
        var row = await db.Playbooks.AsNoTracking()
            .Include(p => p.FromStatus)
            .Include(p => p.ToStatus)
            .Include(p => p.Project)
            .FirstAsync(p => p.Id == id, ct);

        var statuses = await OrderedStatusesAsync(ct);
        return ToDto(row, statuses);
    }

    private Task<List<EfHatchStatus>> OrderedStatusesAsync(CancellationToken ct) =>
        db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

    internal static PlaybookDto ToDto(EfHatchPlaybook p, List<EfHatchStatus>? statuses = null)
    {
        var unreachableReason = statuses is not null
            ? Columns.UnreachableReason(
                statuses, p.FromStatusId, p.ToStatusId, p.IsCheck,
                p.Types, p.AnswersQuestions, p.WorksOutChanges, p.ShapesAmbition, p.Designs, p.Splits)
            : null;
        return From(
            p.Id, PlaybookState.Of(p), p.FromStatus?.Name ?? "", p.ToStatus?.Name ?? "", p.UpdatedAt,
            p.Project?.Key, p.Project?.Name, unreachableReason);
    }

    /// <summary>
    /// A <see cref="PlaybookDto"/> from a <see cref="PlaybookState"/> rather than a tracked
    /// row, so a proposal's <c>after</c> can be rendered the same way a live playbook is -
    /// see <see cref="PlaybookProposalProjection"/>.
    /// </summary>
    internal static PlaybookDto From(
        int id, PlaybookState state, string fromStatusName, string toStatusName,
        DateTimeOffset updatedAt, string? projectKey, string? projectName, string? unreachableReason = null) => new(
        id,
        state.FromStatusId,
        fromStatusName,
        state.ToStatusId,
        toStatusName,
        EfHatchPlaybook.SplitTypes(state.Types),
        state.Shape,
        state.EffectivePrompt,
        state.DefaultPrompt,
        state.Model,
        state.Effort,
        state.Budget,
        state.BriefLimit,
        EfHatchPlaybook.ReadDeniedTools(state.DeniedTools) ?? [],
        state.IsCheck,
        updatedAt,
        state.ProjectId,
        projectKey,
        projectName,
        state.ProjectId is not null ? "project" : "board",
        state.QuietLimitSeconds,
        unreachableReason,
        state.MaxRunSeconds,
        state.LocalModel,
        state.AnswersQuestions,
        state.WorksOutChanges,
        state.ShapesAmbition,
        state.Designs,
        state.Splits);
}
