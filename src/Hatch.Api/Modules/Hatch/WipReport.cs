using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// How full each WIP (work in progress) slice was across a window: at the end of
/// each step, how many issues the slice's line of the tree counted, how many
/// parked issues gave their slot back, what the limit was, and how many runners
/// sat idle.
///
/// Pure in the way <see cref="DecisionsReport"/> is: rows in, a record out, with
/// no database, no clock and no DTOs, so the rules can be pinned by tests that
/// build a board and a history in memory. Not <see cref="Wip.LoadAsync"/>, which
/// is the live count the move gate enforces; this reads the same rules back
/// through the event trail.
/// </summary>
/// <remarks>
/// <para>The load at an instant is <see cref="Wip.LoadAsync"/>'s own: the issues of
/// the slice's types standing in a section column (<c>IsWip</c>, neither deferred
/// nor terminal), parked ones dropped, then the roots of what is left. A stretch
/// in a column is the one <see cref="BoardHealthReport.StretchesOf"/> cuts, the
/// rule the board health bars read. <c>Parked</c> counts the parked issues with no
/// section ancestor, so <c>Load + Parked</c> is the load before parking.</para>
/// <para>Parking is judged at the instant, in this order: human work (an issue's
/// own newest <c>human_work_changed</c>, else the nearest ancestor's that is not
/// inherit, else agent), a hold (its own newest <c>held</c> or <c>resumed</c>), and
/// an open question on the issue or an ancestor - one at <c>hold</c>, or at any
/// level where the issue is dangerous. A question's level at the instant is its
/// current one unless a <c>question_level_changed</c> after the instant says it
/// changed, in which case it is the earliest such change's <c>from</c>.</para>
/// <para><b>Known gaps.</b> Not in the trail, so not judged: a section with no live
/// runner to take an issue, an issue whose every open child is parked, stall
/// let-goes, a pause, a feeder column's claimed work, a claim that exempts an issue
/// from parking, and human work an issue was born with. The section's columns, the
/// limits, an issue's place in the tree, the omissions and tags runners declare,
/// and which issues are dangerous are today's, not the instant's.</para>
/// </remarks>
public static class WipReport
{
    /// <summary>One <c>human_work_changed</c> event: the issue's own value after it, null for inherit.</summary>
    public sealed record HumanWorkChange(long IssueId, long EventId, DateTimeOffset At, bool? To);

    /// <summary>One <c>held</c> or <c>resumed</c> event: whether the issue is held after it.</summary>
    public sealed record HoldChange(long IssueId, long EventId, DateTimeOffset At, bool Held);

    /// <summary>One <c>question_level_changed</c> event: the level the question had before it.</summary>
    public sealed record QuestionLevelChange(long QuestionId, long EventId, DateTimeOffset At, string From);

    /// <summary>A question as the flow folds read it, with the level its comment holds today (null reads as <c>hold</c>).</summary>
    public sealed record LeveledQuestion(FlowReport.Question Question, string? Level);

    /// <summary>A slice's stored limit: the number, and the multiple of runners where it is set as one.</summary>
    public sealed record Limit(int Value, int? PerRunner);

    /// <summary>One runner and its state timeline, oldest first, as <see cref="RunnerStateRule.Timeline"/> folds it.</summary>
    public sealed record Runner(string Name, IReadOnlyList<RunnerStateRule.Change> Timeline);

    /// <summary>One step: the instant it is read at, and the runners idle then.</summary>
    public sealed record Step(DateTimeOffset Start, DateTimeOffset End, int IdleRunners);

    /// <summary>One slice at one step. <paramref name="AtLimit"/> is a limit set and the load at or past it.</summary>
    public sealed record SliceStep(int Load, int Parked, int? Limit, int? PerRunner, int? Runners, bool AtLimit);

    public sealed record Slice(IReadOnlyList<string> Types, IReadOnlyList<SliceStep> Steps);

    public sealed record Result(
        DateTimeOffset From, DateTimeOffset To, int StepMinutes, IReadOnlyList<Step> Steps, IReadOnlyList<Slice> Slices);

    /// <summary>
    /// The slices over <c>[start, end]</c>, each step read at its end.
    /// </summary>
    /// <param name="rows">Every issue of every project: a parent outside the caller's scope still parks its children.</param>
    /// <param name="moves">Status changes, with the newest before <paramref name="start"/> for each issue.</param>
    /// <param name="humanWork">Human work changes, with the newest before <paramref name="start"/> for each issue.</param>
    /// <param name="holds">Holds and resumes, with the newest of each kind before <paramref name="start"/> for each issue.</param>
    /// <param name="levelChanges">Question level changes, from <paramref name="start"/> on.</param>
    /// <param name="questions">The questions open at any instant of the window, as <see cref="QuestionTrail.ReadAsync"/> reads them.</param>
    /// <param name="dangerous">The issues that are dangerous today, their own or inherited.</param>
    /// <param name="limits">Each slice's stored limit, keyed by its types as <see cref="EfHatchWipLimit.Types"/> holds them; no entry, no limit.</param>
    /// <param name="runners">Every runner, with its state timeline.</param>
    /// <param name="claims">Every claim event from <paramref name="start"/>, plus each issue's newest before it when it is a take.</param>
    /// <param name="runnersFor">How many runners could take at least one of these issues, among the names given - those not gone at the instant.</param>
    public static Result Fold(
        IReadOnlyList<TimelineReport.Row> rows, IReadOnlyList<EfHatchStatus> statuses,
        IReadOnlyList<BoardHealthReport.Move> moves, IReadOnlyList<HumanWorkChange> humanWork,
        IReadOnlyList<HoldChange> holds, IReadOnlyList<QuestionLevelChange> levelChanges,
        IReadOnlyList<LeveledQuestion> questions, IReadOnlySet<long> dangerous,
        IReadOnlyDictionary<string, Limit> limits, IReadOnlyList<Runner> runners,
        IReadOnlyList<BoardHealthReport.ClaimEvent> claims,
        Func<IReadOnlyCollection<long>, IReadOnlySet<string>, int> runnersFor,
        DateTimeOffset start, DateTimeOffset end)
    {
        var ordered = statuses.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var board = Columns.Board(ordered);
        var index = TimelineReport.IndexOf(statuses);
        var section = statuses.Where(s => s.IsWip && !s.IsDeferred && !s.IsTerminal).Select(s => s.Id).ToHashSet();

        var slot = new Dictionary<int, int>();
        for (var i = 0; i < board.Count; i++) slot[board[i].Id] = i;

        var stepWidth = DecisionsReport.StepWidth(start, end);
        var count = DecisionsReport.StepCount(start, end);
        var starts = Enumerable.Range(0, count).Select(k => start + stepWidth * k).ToList();
        var reads = starts.Select((s, k) => k == count - 1 ? end : s + stepWidth).ToList();

        var parents = new Dictionary<long, long?>();
        foreach (var r in rows) parents[r.Id] = r.ParentId;

        var movesByIssue = moves.ToLookup(m => m.IssueId);
        var humanByIssue = humanWork.ToLookup(h => h.IssueId);
        var holdsByIssue = holds.ToLookup(h => h.IssueId);
        var levelsByQuestion = levelChanges.ToLookup(c => c.QuestionId);
        var questionsByIssue = questions.ToLookup(q => q.Question.IssueId);

        // Each issue's stretches in a section column, cut once.
        var standing = new Dictionary<long, List<(int Id, DateTimeOffset Opens, DateTimeOffset? To)>>();
        foreach (var row in rows)
        {
            var stretches = BoardHealthReport.StretchesOf(row, movesByIssue[row.Id], index, slot)
                .Where(s => section.Contains(s.Id))
                .ToList();
            if (stretches.Count > 0) standing[row.Id] = stretches;
        }

        var sliceTypes = EfHatchWipLimit.Slices.Select(types => (Key: types, Names: EfHatchPlaybook.SplitTypes(types))).ToList();
        var typeOf = rows.ToDictionary(r => r.Id, r => r.Type);

        bool Human(long id, DateTimeOffset t)
        {
            var seen = new HashSet<long>();
            long? at = id;
            while (at is { } current && seen.Add(current))
            {
                var own = humanByIssue[current].Where(h => h.At <= t).OrderBy(h => h.At).ThenBy(h => h.EventId).LastOrDefault();
                if (own?.To is { } value) return value;
                at = parents.GetValueOrDefault(current);
            }

            return false;
        }

        bool Held(long id, DateTimeOffset t) =>
            holdsByIssue[id].Where(h => h.At <= t).OrderBy(h => h.At).ThenBy(h => h.EventId).LastOrDefault()?.Held == true;

        string LevelAt(LeveledQuestion q, DateTimeOffset t) =>
            levelsByQuestion[q.Question.Id].Where(c => c.At > t).OrderBy(c => c.At).ThenBy(c => c.EventId).FirstOrDefault() is { } later
                ? QuestionLevels.Normalise(later.From)
                : QuestionLevels.Normalise(q.Level);

        bool Questioned(long id, DateTimeOffset t)
        {
            var isDangerous = dangerous.Contains(id);
            var seen = new HashSet<long>();
            long? at = id;
            while (at is { } current && seen.Add(current))
            {
                foreach (var q in questionsByIssue[current])
                {
                    if (!OpenAt(q.Question, t)) continue;
                    if (isDangerous || LevelAt(q, t) == QuestionLevels.HoldName) return true;
                }

                at = parents.GetValueOrDefault(current);
            }

            return false;
        }

        // Each runner's claim intervals, capped as the lanes cap them.
        var (intervals, _) = RunnerLanes.Replay(claims);
        var heldBy = runners
            .GroupBy(r => r.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .Select(r => (Runner: r, Held: RunnerLanes.Capped(intervals.Where(i => i.Runner == r.Name), r.Timeline)))
            .ToList();

        var slices = sliceTypes
            .Select(s => (s.Key, s.Names, Steps: new List<SliceStep>(count)))
            .ToList();
        var steps = new List<Step>(count);

        for (var k = 0; k < count; k++)
        {
            var t = reads[k];

            var notGone = heldBy
                .Where(r => RunnerLanes.StateAt(r.Runner.Timeline, t) is { } state && state.State != RunnerStateRule.Gone)
                .Select(r => r.Runner.Name)
                .ToHashSet(StringComparer.Ordinal);

            var idle = heldBy.Count(r =>
                RunnerLanes.StateAt(r.Runner.Timeline, t) is { State: RunnerStateRule.Running or RunnerStateRule.Stopping }
                && !r.Held.Any(h => h.Start <= t && (h.End is null || h.End > t)));

            steps.Add(new Step(starts[k], t, idle));

            var inSection = standing
                .Where(s => s.Value.Any(x => x.Opens <= t && (x.To is null || x.To > t)))
                .Select(s => s.Key)
                .ToList();

            foreach (var slice in slices)
            {
                var types = slice.Names.ToHashSet();
                var unparked = inSection.Where(id => typeOf.TryGetValue(id, out var type) && types.Contains(type)).ToHashSet();
                var parked = unparked.Where(id => Human(id, t) || Held(id, t) || Questioned(id, t)).ToHashSet();

                var counted = unparked.Where(id => !parked.Contains(id)).ToHashSet();
                var load = counted.Count(id => !Wip.HasAncestorIn(id, counted, parents));
                var gaveBack = parked.Count(id => !Wip.HasAncestorIn(id, unparked, parents));

                int? limit = null;
                int? perRunner = null;
                int? runnerCount = null;
                if (limits.TryGetValue(slice.Key, out var held))
                {
                    limit = held.Value;
                    perRunner = held.PerRunner;

                    // At least one runner is assumed, as the live limit assumes it.
                    if (perRunner is { } multiple)
                    {
                        runnerCount = runnersFor(counted, notGone);
                        limit = multiple * Math.Max(1, runnerCount.Value);
                    }
                }

                slice.Steps.Add(new SliceStep(load, gaveBack, limit, perRunner, runnerCount, limit is { } l && load >= l));
            }
        }

        return new Result(
            start, end, (int)stepWidth.TotalMinutes, steps,
            slices.Select(s => new Slice(s.Names, s.Steps)).ToList());
    }

    /// <summary>Open at <paramref name="t"/>: asked by then, and neither answered nor lapsed yet.</summary>
    private static bool OpenAt(FlowReport.Question q, DateTimeOffset t)
    {
        if (q.AskedAt > t) return false;
        if (q.AnsweredAt is { } answered && answered <= t) return false;
        return !(q.LapsedAt is { } lapsed && lapsed <= t);
    }

    /// <summary>The <c>to</c> side of a <c>human_work_changed</c> payload: null for inherit or anything that will not parse.</summary>
    internal static bool? HumanWorkOf(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;
        if (!json.TryGetProperty("to", out var to) || to.ValueKind != JsonValueKind.String) return null;
        return HumanWorkValues.TryParse(to.GetString(), out var value) ? value : null;
    }

    /// <summary>The question id and <c>from</c> level of a <c>question_level_changed</c> payload, or null when it will not parse.</summary>
    internal static (long QuestionId, string? From)? LevelChangeOf(string? payload)
    {
        if (IssueEventPayload.Parse(payload) is not { ValueKind: JsonValueKind.Object } json) return null;
        if (!json.TryGetProperty("questionId", out var id) || !id.TryGetInt64(out var questionId)) return null;

        var from = json.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        return (questionId, from);
    }
}
