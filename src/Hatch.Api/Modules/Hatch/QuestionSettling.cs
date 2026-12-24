namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rule for when the board settles a waiting question: moves it to its project's question-clock
/// level because it waited too long with nobody answering. Static, with no database and no clock of its
/// own, so every refusal can be tested one at a time. <see cref="QuestionSettleJob"/> reads the facts
/// and applies the answer.
/// </summary>
/// <remarks>
/// Settling asks nothing of a person: it settles on the recommendation where a session can act on that
/// alone, on the option that goes on without a person where it cannot, and on nothing where there is
/// no such option. It never settles dangerous work, nor a question a person has set a level on
/// (<see cref="EfHatchComment.PersonLevelAt"/>). What it changes is <see cref="EfHatchComment.Level"/>,
/// <see cref="EfHatchComment.SettledAt"/> and <see cref="EfHatchComment.SettledOn"/>. From then on the question is a look back
/// (<see cref="Questions.IsLookBack"/>) that a person keeps or overturns.
/// </remarks>
public static class QuestionSettling
{
    /// <summary>What the rule reads of one question and its issue.</summary>
    /// <param name="Level">The question's stored level; null reads as <c>hold</c>.</param>
    /// <param name="Undo">How hard the recommendation is to undo, as stored.</param>
    /// <param name="Options">The stored options JSON, as <see cref="Questions.ReadOptions"/> reads it.</param>
    /// <param name="CreatedAt">When the question was asked.</param>
    /// <param name="Answered">Whether any comment answers it.</param>
    /// <param name="SettledAt">When the board settled it, or null.</param>
    /// <param name="Terminal">Whether its issue stands in a terminal column.</param>
    /// <param name="Deferred">Whether its issue stands in a deferred column.</param>
    /// <param name="Dangerous">Whether the issue or an ancestor is flagged dangerous.</param>
    /// <param name="PersonLevelAt">When a person last set its level, or null. Where set, the board leaves it alone.</param>
    public record Facts(
        string? Level, string? Undo, string? Options, DateTimeOffset CreatedAt, bool Answered,
        DateTimeOffset? SettledAt, bool Terminal, bool Deferred, bool Dangerous,
        DateTimeOffset? PersonLevelAt = null);

    /// <summary>The three values of a project's question clock - see <see cref="EfHatchProject.QuestionClockLevel"/>.</summary>
    public record Clock(int? EasyMinutes, int? HardMinutes, string? Level);

    /// <summary>What settling does: the grade it waited as, how long that wait is, the level it moves to, and what it goes ahead on.</summary>
    /// <param name="Option">The label of the option the board goes ahead on.</param>
    /// <param name="NeededPerson">Whether the recommendation needed a person, so <paramref name="Option"/> is not it.</param>
    public record Settling(string Grade, int WaitMinutes, string Level, string Option, bool NeededPerson);

    /// <summary>
    /// The settling that applies to <paramref name="facts"/> at <paramref name="now"/>, or null where none does.
    /// The wait is plain elapsed time since the question was asked, and exactly the wait settles.
    /// </summary>
    public static Settling? Decide(Facts facts, Clock clock, DateTimeOffset now)
    {
        if (clock.Level is not (QuestionLevels.BuildName or QuestionLevels.MergeName)) return null;

        if (facts.Answered || facts.SettledAt is not null || facts.PersonLevelAt is not null) return null;
        if (QuestionLevels.Normalise(facts.Level) != QuestionLevels.HoldName) return null;
        if (facts.Terminal || facts.Deferred || facts.Dangerous) return null;

        var options = Questions.ReadOptions(facts.Options);
        var recommended = options?.FirstOrDefault(o => o.Recommended);
        if (recommended is null) return null;
        var taken = recommended.NeedsPerson ? options!.FirstOrDefault(o => o.GoesOn && !o.NeedsPerson) : recommended;
        if (taken is null) return null;

        var wait = facts.Undo switch
        {
            QuestionUndo.Easy => clock.EasyMinutes,
            QuestionUndo.Hard => clock.HardMinutes,
            _ => null,
        };
        if (wait is not { } minutes) return null;

        return now - facts.CreatedAt >= TimeSpan.FromMinutes(minutes)
            ? new Settling(facts.Undo!, minutes, clock.Level, taken.Label, recommended.NeedsPerson)
            : null;
    }
}
