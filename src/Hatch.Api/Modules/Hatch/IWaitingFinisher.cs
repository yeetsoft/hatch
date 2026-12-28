using Hatch.Api.Services.Chat;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>A button a finisher offers: what it does, what it says, and whether it is the one to press.</summary>
/// <param name="Verb">What a press of it asks the finisher to do, in lower-case letters and digits.</param>
/// <param name="Label">Plain text on the button. A finisher cuts it to what a button holds.</param>
/// <param name="Url">Where the button goes where it is a link and does nothing else (<see cref="ChatRunAction.Link"/>), or null for one that asks the finisher.</param>
public sealed record WaitingButton(string Verb, string Label, bool Primary = false, string? Url = null);

/// <summary>What a finisher gives out for a list item.</summary>
/// <param name="Basis">What it was about: a question's id, or the column's. A run gives the same basis once, so a ticket's next question can follow its first.</param>
/// <param name="Lines">What the person needs to read before pressing: the question and its options, in full, since a button's label is cut.</param>
/// <param name="Buttons">The buttons, in order. A run adds <see cref="ChatRunAction.Later"/> itself.</param>
public sealed record WaitingOffer(string Basis, IReadOnlyList<string> Lines, IReadOnlyList<WaitingButton> Buttons);

/// <summary>How a press came out, as a finisher says it.</summary>
public abstract record WaitingFinish
{
    private WaitingFinish() { }

    /// <summary>The thing was done, as the person. <paramref name="Said"/> is what the edited message says.</summary>
    public sealed record Finished(string Said) : WaitingFinish;

    /// <summary>Somebody had already cleared it, and nothing was written. <paramref name="Said"/> says so and who.</summary>
    public sealed record Cleared(string Said) : WaitingFinish;

    /// <summary>Nothing was written and the item stays as it was; <paramref name="Reply"/> is told to the presser alone.</summary>
    public sealed record Refused(ChatMessageContent Reply) : WaitingFinish;
}

/// <summary>
/// The one kind of finisher a run knows about: it decides which list items a button can finish, what to
/// show for one, and does the thing when its button is pressed, by the write the web page makes and with the
/// same checks. A kind with none is never given out.
/// </summary>
public interface IWaitingFinisher
{
    /// <summary>Whether this finisher gives out items of <paramref name="kind"/> (<see cref="WaitingKinds"/>).</summary>
    bool Handles(string kind);

    /// <summary>
    /// What to show for <paramref name="item"/>, or null where there is nothing here to finish: whatever it
    /// would show that is in <paramref name="seenBases"/> was given out already.
    /// </summary>
    Task<WaitingOffer?> OfferAsync(WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct);

    /// <summary>
    /// Does what <paramref name="verb"/> says to what <paramref name="row"/> was given out for, as
    /// <paramref name="personId"/>. The caller has checked the row is Hatch's, the person's and still open, and holds
    /// a transaction and a lock on it where the database has them.
    /// </summary>
    Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct);
}

/// <summary>The list a run gives out, read for one person.</summary>
public interface IWaitingForPerson
{
    /// <summary>What waits on <paramref name="personId"/> and they can clear, best first, kept to the projects they see.</summary>
    Task<WaitingDto> ReadAsync(Guid personId, CancellationToken ct);
}
