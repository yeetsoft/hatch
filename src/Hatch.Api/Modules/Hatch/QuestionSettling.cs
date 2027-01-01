namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The rule for when the board settles a waiting question: moves it to its project's question-clock
/// level for its undo grade because it waited too long with nobody answering. Static, with no database and no clock of its
/// own, so every refusal can be tested one at a time. <see cref="QuestionSettleJob"/> reads the facts
/// and applies the answer; <see cref="Questions.ProjectAsync"/> reads <see cref="Forecast"/> alone, to
/// show a question how and when it will settle without settling anything.
/// </summary>
/// <remarks>
/// Settling asks nothing of a person: it settles on the recommendation where a session can act on that
/// alone, on the option that goes on without a person where it cannot, and on nothing where there is
/// no such option. It never settles dangerous work, nor a question a person has set a level on
/// (<see cref="EfHatchComment.PersonLevelAt"/>), nor once a person has stopped the clock. The clock does not
/// run while the ticket is parked (<see cref="QuestionParking"/>), and the time parked is not part of the wait.
/// Nor does it run on the question a mark to split the ticket names, though that time is part of the wait.
/// What it changes is
/// <see cref="EfHatchComment.Level"/>, <see cref="EfHatchComment.SettledAt"/>,
/// <see cref="EfHatchComment.SettledWaitMinutes"/> and <see cref="EfHatchComment.SettledOn"/>. From then on
/// the question is a look back (<see cref="Questions.IsLookBack"/>) that a person keeps or overturns.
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
    /// <param name="ClockStopped">Whether a person has stopped this question's clock - see <see cref="EfHatchComment.ClockStoppedAt"/>.</param>
    /// <param name="PersonLevelAt">When a person last set its level, or null. Where set, the board leaves it alone.</param>
    /// <param name="Parked">Whether the issue is parked now, so the clock is not running - see <see cref="QuestionParking"/>.</param>
    /// <param name="Paused">How long the issue was parked since the question was asked, which is added to the wait.</param>
    /// <param name="Splitting">
    /// Whether a mark to split the issue names this question, so the clock is not running while the mark stands.
    /// The time marked still counts toward the wait.
    /// </param>
    public record Facts(
        string? Level, string? Undo, string? Options, DateTimeOffset CreatedAt, bool Answered,
        DateTimeOffset? SettledAt, bool Terminal, bool Deferred, bool Dangerous, bool ClockStopped = false,
        DateTimeOffset? PersonLevelAt = null, bool Parked = false, TimeSpan Paused = default, bool Splitting = false);

    /// <summary>A project's question clock - see <see cref="EfHatchProject.QuestionClockLevel"/>.</summary>
    /// <param name="Level">The level an easy question settles to.</param>
    /// <param name="HardLevel">The level a hard one settles to, or null to use <paramref name="Level"/>.</param>
    public record Clock(int? EasyMinutes, int? HardMinutes, string? Level, string? HardLevel = null);

    /// <summary>
    /// The <see cref="Clock"/> a question is judged by: each wait is the project's away wait where one is set and
    /// <paramref name="ownersAway"/>, and the usual wait otherwise. The one place the two pairs meet.
    /// </summary>
    public static Clock ClockFor(
        int? easy, int? hard, int? awayEasy, int? awayHard, string? level, string? hardLevel, bool ownersAway) =>
        ownersAway
            ? new Clock(awayEasy ?? easy, awayHard ?? hard, level, hardLevel)
            : new Clock(easy, hard, level, hardLevel);

    /// <summary>
    /// Whether a project's owners are all away at <paramref name="now"/>: true only with at least one owner and every
    /// owner's until after now. A null is an owner who is not away, and a time that is now or past is an owner who is back.
    /// </summary>
    public static bool AllOwnersAway(IEnumerable<DateTimeOffset?> awayUntilPerOwner, DateTimeOffset now)
    {
        var any = false;
        foreach (var until in awayUntilPerOwner)
        {
            if (until is not { } t || t <= now) return false;
            any = true;
        }

        return any;
    }

    /// <summary>What settling does: the grade it waited as, how long that wait is, the level it moves to, and what it goes ahead on.</summary>
    /// <param name="Option">The label of the option the board goes ahead on.</param>
    /// <param name="NeededPerson">Whether the recommendation needed a person, so <paramref name="Option"/> is not it.</param>
    public record Settling(string Grade, int WaitMinutes, string Level, string Option, bool NeededPerson);

    /// <summary>
    /// When a question will settle, and on what, or why it never will - see <see cref="Forecast"/>.
    /// </summary>
    /// <param name="At">When it will settle, or null where <paramref name="Why"/> is set.</param>
    /// <param name="Grade">The undo grade it is waiting as, or null where <see cref="EfHatchComment.Undo"/> is not one of <see cref="QuestionUndo"/>.</param>
    /// <param name="WaitMinutes">The clock's wait for <paramref name="Grade"/>, or null where there is none.</param>
    /// <param name="Level">The level it will settle to for its grade, or null where the project's clock names none.</param>
    /// <param name="Option">The label of the option the board would go ahead on - see <see cref="Taken"/> - or null where there is none.</param>
    /// <param name="NeedsPerson">Whether the recommended option needs a person - true whether or not this settles.</param>
    /// <param name="Why">
    /// Why it never settles - see <see cref="WhyCodes"/> - or null where <paramref name="At"/> is the answer instead.
    /// </param>
    public record QuestionForecast(
        DateTimeOffset? At, string? Grade, int? WaitMinutes, string? Level, string? Option, bool NeedsPerson, string? Why);

    /// <summary>The codes <see cref="QuestionForecast.Why"/> takes, first match wins - see <see cref="Sentence"/> for the sentence each reads.</summary>
    public static class WhyCodes
    {
        public const string Stopped = "stopped";
        public const string LevelSet = "level-set";
        public const string NoWait = "no-wait";
        public const string NoRecommendation = "no-recommendation";
        public const string NeedsPerson = "needs-person";
        public const string Dangerous = "dangerous";
        public const string NoGrade = "no-grade";
        public const string Parked = "parked";
        public const string Split = "split";
    }

    /// <summary>The sentence a person reads for a <see cref="WhyCodes"/> value.</summary>
    public static string Sentence(string why) => why switch
    {
        WhyCodes.Stopped => "The clock is stopped. It waits for you.",
        WhyCodes.LevelSet => "A person set its level, so it waits for you.",
        WhyCodes.NoWait => "No wait is set, so it waits for you.",
        WhyCodes.NoRecommendation => "Nothing is recommended, so it waits for you.",
        WhyCodes.NeedsPerson => "The recommendation needs a person, so it waits for you.",
        WhyCodes.Dangerous => "The ticket is flagged dangerous, so it waits for you.",
        WhyCodes.NoGrade => "Nobody said how hard it is to undo, so it waits for you.",
        WhyCodes.Parked => "The clock is stopped because the ticket is parked.",
        WhyCodes.Split => "The clock is stopped because the ticket is waiting to be split.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "not a forecast why code"),
    };

    /// <summary>
    /// When <paramref name="facts"/> will settle, and on what, or why it never will. Null only where
    /// the question is answered, already settled, held above <c>hold</c> by a person, or its issue
    /// stands in a terminal or deferred column - every one of those is a question with nothing left
    /// to forecast. Everything else gets a record: either an <see cref="QuestionForecast.At"/> to settle
    /// by, or a <see cref="QuestionForecast.Why"/> saying it waits for a person instead.
    /// </summary>
    public static QuestionForecast? Forecast(Facts facts, Clock clock)
    {
        if (facts.Answered || facts.SettledAt is not null) return null;
        if (QuestionLevels.Normalise(facts.Level) != QuestionLevels.HoldName) return null;
        if (facts.Terminal || facts.Deferred) return null;

        var options = Questions.ReadOptions(facts.Options);
        var recommended = options?.FirstOrDefault(o => o.Recommended);
        var needsPerson = recommended?.NeedsPerson ?? false;
        var taken = Taken(options);
        var grade = QuestionUndo.IsValid(facts.Undo) ? facts.Undo : null;
        var (wait, stored) = grade switch
        {
            QuestionUndo.Easy => (clock.EasyMinutes, clock.Level),
            QuestionUndo.Hard => (clock.HardMinutes, clock.HardLevel ?? clock.Level),
            // No grade, so no wait: any level the clock names keeps this reading as no-grade below.
            _ => ((int?)null, clock.Level ?? clock.HardLevel),
        };
        var level = stored is QuestionLevels.BuildName or QuestionLevels.MergeName ? stored : null;

        var why =
            facts.ClockStopped ? WhyCodes.Stopped
            : facts.PersonLevelAt is not null ? WhyCodes.LevelSet
            : level is null ? WhyCodes.NoWait
            : recommended is null ? WhyCodes.NoRecommendation
            : taken is null ? WhyCodes.NeedsPerson
            : facts.Dangerous ? WhyCodes.Dangerous
            : grade is null ? WhyCodes.NoGrade
            : wait is null ? WhyCodes.NoWait
            // Last: a question that waits for a person anyway still says so while its ticket is parked or marked.
            : facts.Parked ? WhyCodes.Parked
            : facts.Splitting ? WhyCodes.Split
            : null;

        var at = why is null ? facts.CreatedAt + TimeSpan.FromMinutes(wait!.Value) + facts.Paused : (DateTimeOffset?)null;

        return new QuestionForecast(at, grade, wait, level, taken?.Label, needsPerson, why);
    }

    /// <summary>
    /// The option the board would go ahead on: the recommendation, or where that needs a person the
    /// option that goes on without one. Null where nothing is recommended or there is no such option.
    /// </summary>
    public static QuestionOptionDto? Taken(IReadOnlyList<QuestionOptionDto>? options)
    {
        var recommended = options?.FirstOrDefault(o => o.Recommended);
        if (recommended is null) return null;

        return recommended.NeedsPerson ? options!.FirstOrDefault(o => o.GoesOn && !o.NeedsPerson) : recommended;
    }

    /// <summary>
    /// The settling that applies to <paramref name="facts"/> at <paramref name="now"/>, or null where none does -
    /// a <see cref="Forecast"/> with no <see cref="QuestionForecast.Why"/> whose <see cref="QuestionForecast.At"/>
    /// has come. The wait is elapsed time since the question was asked, less the time its ticket was parked,
    /// and exactly the wait settles.
    /// </summary>
    public static Settling? Decide(Facts facts, Clock clock, DateTimeOffset now)
    {
        if (Forecast(facts, clock) is not
            { Why: null, At: { } at, Grade: { } grade, WaitMinutes: { } wait, Level: { } level, Option: { } option } forecast)
            return null;

        return at <= now ? new Settling(grade, wait, level, option, forecast.NeedsPerson) : null;
    }
}
