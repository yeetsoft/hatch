namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether an issue was parked at an instant, read back through the event trail:
/// human work, a hold, or an open question that holds it. The one rule behind
/// <see cref="WipReport"/>'s parked count and <see cref="TimeSplitReport"/>'s
/// <c>person</c> reason, so the two cannot disagree.
/// </summary>
/// <remarks>
/// Built from the lookups the folds already hold, so it reads nothing itself. A
/// question's level at an instant is its current one unless a
/// <c>question_level_changed</c> after the instant says it changed, in which case
/// it is the earliest such change's <c>from</c>.
/// </remarks>
internal sealed class ParkingTrail(
    IReadOnlyDictionary<long, long?> parents,
    ILookup<long, WipReport.HumanWorkChange> humanByIssue,
    ILookup<long, WipReport.HoldChange> holdsByIssue,
    ILookup<long, WipReport.LeveledQuestion> questionsByIssue,
    ILookup<long, WipReport.QuestionLevelChange> levelsByQuestion,
    IReadOnlySet<long> dangerous)
{
    /// <summary>An issue's own newest <c>human_work_changed</c>, else the nearest ancestor's that is not inherit, else agent.</summary>
    public bool Human(long id, DateTimeOffset t)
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

    /// <summary>An issue's own newest <c>held</c> or <c>resumed</c>.</summary>
    public bool Held(long id, DateTimeOffset t) =>
        holdsByIssue[id].Where(h => h.At <= t).OrderBy(h => h.At).ThenBy(h => h.EventId).LastOrDefault()?.Held == true;

    /// <summary>An open question on the issue or an ancestor - at <c>hold</c>, or at any level where the issue is dangerous.</summary>
    public bool Questioned(long id, DateTimeOffset t)
    {
        var isDangerous = dangerous.Contains(id);
        return OpenLevels(id, t).Any(level => isDangerous || level == QuestionLevels.HoldName);
    }

    /// <summary>Human work, a hold, or a question that parks: the three reasons the WIP report gives a slot back for.</summary>
    public bool Parked(long id, DateTimeOffset t) => Human(id, t) || Held(id, t) || Questioned(id, t);

    /// <summary>The level of every question open at <paramref name="t"/> on the issue or an ancestor.</summary>
    public IEnumerable<string> OpenLevels(long id, DateTimeOffset t)
    {
        var seen = new HashSet<long>();
        long? at = id;
        while (at is { } current && seen.Add(current))
        {
            foreach (var q in questionsByIssue[current])
            {
                if (WipReport.OpenAt(q.Question, t)) yield return LevelAt(q, t);
            }

            at = parents.GetValueOrDefault(current);
        }
    }

    private string LevelAt(WipReport.LeveledQuestion q, DateTimeOffset t) =>
        levelsByQuestion[q.Question.Id].Where(c => c.At > t).OrderBy(c => c.At).ThenBy(c => c.EventId).FirstOrDefault() is { } later
            ? QuestionLevels.Normalise(later.From)
            : QuestionLevels.Normalise(q.Level);
}
