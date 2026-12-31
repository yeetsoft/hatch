using System.Globalization;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Services.Chat;

/// <summary>What a question's chat message says about its clock - see <see cref="QuestionSettleNotes"/>.</summary>
/// <param name="Lines">The lines, in order.</param>
/// <param name="Stoppable">True while the question will settle, so the message offers <em>Stop the clock</em>.</param>
public sealed record QuestionSettleNote(IReadOnlyList<string> Lines, bool Stoppable);

/// <summary>
/// The words a question's chat message uses for when it will settle, and for having settled - see
/// docs/hatch-in-slack.md, "Questions in a room". A message is edited only when something happens to
/// its question, so every time here is a moment and never "in 40 minutes".
/// </summary>
public static class QuestionSettleNotes
{
    /// <summary>
    /// The note of an open question, as <paramref name="forecast"/> has it: when it goes ahead and on what,
    /// or why it waits.
    /// </summary>
    /// <param name="now">When the message is being written, which decides whether the time needs its date.</param>
    public static QuestionSettleNote Open(QuestionSettling.QuestionForecast forecast, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(forecast);

        if (forecast.Why is { } why) return new QuestionSettleNote([QuestionSettling.Sentence(why)], Stoppable: false);

        var since = forecast.NeedsPerson ? ", since the recommendation needs a person" : "";
        var undo = forecast.Grade == QuestionUndo.Hard ? "Hard to undo." : "Easy to undo.";

        return new QuestionSettleNote(
            [$"Goes ahead on \"{forecast.Option}\" at {At(forecast.At!.Value, now)}{since}. {undo}"], Stoppable: true);
    }

    /// <summary>
    /// The note of a question the board has just settled at <paramref name="at"/>. <paramref name="humanWork"/> is
    /// true where settling also marked the ticket as human work, which the message says plainly.
    /// </summary>
    public static QuestionSettleNote Settled(QuestionSettling.Settling settling, DateTimeOffset at, bool humanWork = false)
    {
        ArgumentNullException.ThrowIfNull(settling);

        List<string> lines =
        [
            $"The board went ahead on \"{settling.Option}\" at {At(at, at)}, after the {Wait(settling.WaitMinutes)} wait "
            + $"for {settling.Grade} questions, at {settling.Level}.",
        ];
        if (settling.NeededPerson) lines.Add("The recommendation needed a person, and nobody was there.");
        if (humanWork) lines.Add("The ticket is now human work.");

        return new QuestionSettleNote(lines, Stoppable: false);
    }

    /// <summary>
    /// One question's note as it stands at <paramref name="now"/>, or null where it has nothing to forecast -
    /// see <see cref="QuestionSettling.Forecast"/>. Reads what is saved, so a caller saves its own change first.
    /// </summary>
    public static async Task<QuestionSettleNote?> ReadAsync(
        HatchContext db, DateTimeOffset now, long questionId, CancellationToken ct, IActorDirectory? actors = null)
    {
        if (await QuestionSettleRead.ReadAsync(db, now, questionId, ct, actors) is not { } read) return null;

        return QuestionSettling.Forecast(read.Facts, read.Clock) is { } forecast ? Open(forecast, now) : null;
    }

    /// <summary><c>14:20 UTC</c> on the day of <paramref name="now"/>, else with the date.</summary>
    private static string At(DateTimeOffset moment, DateTimeOffset now) =>
        moment.UtcDateTime.Date == now.UtcDateTime.Date
            ? moment.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC"
            : ChatText.When(moment);

    /// <summary>A wait in whole hours where it is some, else in minutes.</summary>
    private static string Wait(int minutes) =>
        minutes % 60 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}-hour")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}-minute");
}
