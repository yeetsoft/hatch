using Hatch.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The goose's finding for a merge train nobody can drive - HA-3442. Where
/// <see cref="TrainReadyCheck"/> covers a head with a driver that has not moved
/// it, this one opens at once, on the first sweep that sees a head judged
/// <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/> while
/// <see cref="Runners.ElectionAsync"/> finds no runner that passes every test.
/// It reads the election and writes nothing to it: it never chooses a driver,
/// sets a runner aside or restarts a train.
/// </summary>
/// <remarks>
/// It has no setting of its own. <see cref="GooseSettings.TrainReadyBound"/> at
/// zero turns it off along with <c>train-ready</c>.
/// </remarks>
public sealed class TrainNoDriverCheck(
    HatchContext db, Dispatch dispatch, Runners runners, IAuthService keys, IOptions<HatchOptions> options, TimeProvider time, FindingMessages? messages = null)
    : FindingCheck(db, time, messages)
{
    public const string CheckName = "train-no-driver";

    public override string Name => CheckName;

    /// <summary>The heads this sweep saw, by project id - read once in <see cref="ReadAsync"/>, reused by <see cref="DescribeAsync"/> within the same sweep.</summary>
    private IReadOnlyDictionary<int, Dispatch.TrainHead> headsByProject = new Dictionary<int, Dispatch.TrainHead>();

    /// <summary>The election of the same sweep, by project id.</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<ElectedRunner>> election = new Dictionary<int, IReadOnlyList<ElectedRunner>>();

    private IReadOnlyDictionary<int, string> keysByProject = new Dictionary<int, string>();

    protected override async Task<(string Looked, TimeSpan Bound, IReadOnlyList<FindingCandidate> Candidates)> ReadAsync(
        DateTimeOffset now, CancellationToken ct)
    {
        // Zero is no bound here, as the check's own: it opens on the first sweep.
        // The train-ready setting at zero turns both off, and the base closes
        // every open finding once it sees no candidate.
        if (GooseSettings.TrainReadyBound(options.Value) == TimeSpan.Zero)
            return ("train findings are turned off", TimeSpan.Zero, []);

        var heads = (await dispatch.TrainHeadsAsync(now, ct))
            .Where(h => h.Kind is WorkKinds.Merge or WorkKinds.Update)
            .ToList();

        var open = new List<Dispatch.TrainHead>();
        foreach (var head in heads)
        {
            if (!await GooseFindings.FiledFromAFindingAsync(Db, head.IssueId, ct)) open.Add(head);
        }

        headsByProject = open.ToDictionary(h => h.ProjectId);
        if (open.Count == 0) return ("no project has a merge train head", TimeSpan.Zero, []);

        keysByProject = await Db.Projects.AsNoTracking()
            .Where(p => open.Select(h => h.ProjectId).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Key, ct);

        election = await runners.ElectionAsync(Db, keys, now, ct);

        var undriven = open
            .Where(h => !election.GetValueOrDefault(h.ProjectId, []).Any(r => r.Drives))
            .ToList();

        var looked = string.Join("; ", open.Select(h =>
            $"{keysByProject.GetValueOrDefault(h.ProjectId, "?")}: {h.Key} judged {h.Kind}, " +
            (undriven.Contains(h) ? "no driver" : "has a driver")));

        return (
            looked, TimeSpan.Zero,
            undriven
                .Select(h => new FindingCandidate(keysByProject.GetValueOrDefault(h.ProjectId, "?"), h.Key, h.ProjectId))
                .ToList());
    }

    protected override Task<(string Sentence, IReadOnlyList<GooseFindingEvidence> Evidence)> DescribeAsync(
        FindingCandidate candidate, DateTimeOffset began, CancellationToken ct)
    {
        // Always present: candidate.ProjectId is one of headsByProject's own
        // keys, set by ReadAsync earlier in this same sweep.
        var head = headsByProject[candidate.ProjectId!.Value];
        var projectKey = candidate.Subject;

        var evidence = new List<GooseFindingEvidence>
        {
            new("head", head.Key),
            new("judged", head.Kind),
        };

        // Live is what the first test of the walk, heard, passed. With no driver
        // each of these fails one of the later tests, so each line names it.
        var live = election.GetValueOrDefault(head.ProjectId, [])
            .Where(r => r.Tests.Count > 0 && r.Tests[0] is { Id: DriverWalk.Heard, Result: WalkResult.Passed })
            .ToList();

        if (live.Count == 0)
        {
            evidence.Add(new("runners", $"No runner has been heard from in {TrainsRead.Minutes(runners.GoneAfterSeconds)}."));
        }
        else
        {
            evidence.AddRange(live.Select(r =>
                new GooseFindingEvidence(r.Name, TrainsRead.WordsOf(r, projectKey, null, 0, runners.GoneAfterSeconds, null, null))));
        }

        return Task.FromResult<(string, IReadOnlyList<GooseFindingEvidence>)>(
            ($"Nobody can drive {projectKey}'s merge train, and {head.Key} is ready to merge.", evidence));
    }
}
