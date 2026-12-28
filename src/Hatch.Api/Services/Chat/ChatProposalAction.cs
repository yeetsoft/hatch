using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>What a button of a part's proposal does.</summary>
public enum ChatProposalVerb
{
    /// <summary>Do what was proposed, as the person who pressed.</summary>
    Do,

    /// <summary>Say no: the same kind is not proposed on the ticket while it stays in its column.</summary>
    No,

    /// <summary>Put back what the part did alone.</summary>
    Undo,
}

/// <summary>What a button of a proposal says: which proposal, and what to do with it.</summary>
public sealed record ChatProposalTarget(long ProposalId, ChatProposalVerb Verb);

/// <summary>
/// The one place that writes and reads what a proposal's button carries, so the message that draws it and the
/// handler that answers its press cannot disagree. The press is read from the action id alone: never from the
/// button's label, and never from anything an agent wrote - a button is made from the proposal's kind and state.
/// </summary>
/// <remarks>
/// Form: <c>hatch.proposal-do:{id}</c>, <c>hatch.proposal-no:{id}</c> or <c>hatch.proposal-undo:{id}</c>, a prefix
/// apiece so the buttons of one message are unique, as Slack asks, and none can be mistaken for a question's
/// (<c>hatch.answer:</c>), its clock's (<c>hatch.clock:</c>) or a run's (<c>hatch.run:</c>). Anything else reads as
/// null: a button of another kind is not an error.
/// </remarks>
public static class ChatProposalAction
{
    public const string DoPrefix = "hatch.proposal-do:";
    public const string NoPrefix = "hatch.proposal-no:";
    public const string UndoPrefix = "hatch.proposal-undo:";

    private static readonly (string Prefix, ChatProposalVerb Verb)[] Forms =
    [
        (DoPrefix, ChatProposalVerb.Do), (NoPrefix, ChatProposalVerb.No), (UndoPrefix, ChatProposalVerb.Undo),
    ];

    /// <summary>The text for <paramref name="verb"/> on proposal <paramref name="proposalId"/>.</summary>
    public static string Write(long proposalId, ChatProposalVerb verb)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(proposalId);

        var prefix = Forms.First(f => f.Verb == verb).Prefix;
        return $"{prefix}{proposalId.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatProposalTarget? Read(string? actionId)
    {
        if (actionId is null) return null;

        foreach (var (prefix, verb) in Forms)
        {
            if (!actionId.StartsWith(prefix, StringComparison.Ordinal)) continue;

            // ASCII digits only, as the other action ids read them.
            var id = actionId[prefix.Length..];
            return id.Length > 0 && id.All(c => c is >= '0' and <= '9')
                && long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var proposalId)
                ? new ChatProposalTarget(proposalId, verb)
                : null;
        }

        return null;
    }
}
