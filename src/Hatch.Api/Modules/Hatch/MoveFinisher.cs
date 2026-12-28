using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the finishers that move a ticket share: the column a ticket is offered a move into (<see cref="RunMoves"/>),
/// whether the linked person may make that move, and the move itself, which is <see cref="IssueMoves.MoveAsync"/> -
/// the body the issue page's move route runs - made as the linked person and without an override.
/// </summary>
/// <remarks>
/// The ticket's own column is the item's basis, as text, so a run gives a ticket's move once from where it stands.
/// A press checks the ticket is still in that column: where somebody moved it meanwhile, nothing is written and the
/// item is cleared. A person who is not an owner or approver is not offered a move into a protected column, and a
/// press from one who lost the right since is refused with nothing changed: the rule is asked again at the press,
/// of the person the link names now.
/// </remarks>
public abstract class MoveFinisher(
    HatchContext db, IssueMoves moves, ChatLinkRoster roster, IOptions<AuthOptions> auth) : IWaitingFinisher
{
    /// <summary>The longest a button's label runs.</summary>
    private const int MaxLabelLength = QuestionFinisher.MaxLabelLength;

    /// <summary>The kind of item this finisher gives out.</summary>
    protected abstract string Kind { get; }

    /// <summary>The verb of the button for the ticket at <paramref name="place"/> in the item.</summary>
    protected abstract string VerbOf(int place);

    /// <summary>The place a verb stands for, or null when it is none of this finisher's.</summary>
    protected abstract int? PlaceOf(string verb);

    /// <summary>The label of the button for <paramref name="key"/>, which <paramref name="grouped"/> says is one of several.</summary>
    protected abstract string LabelOf(string key, bool grouped);

    /// <summary>Whether the button is the one to press.</summary>
    protected virtual bool Primary => false;

    /// <summary>What the offer adds beside the move's button: buttons that move nothing. Null for no offer at all.</summary>
    protected virtual IReadOnlyList<WaitingButton>? Beside(EfHatchIssue issue) => [];

    public bool Handles(string kind) => kind == Kind;

    public async Task<WaitingOffer?> OfferAsync(
        WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct)
    {
        var keys = item.Tickets is { Count: > 0 } grouped ? grouped.Select(t => t.Key).ToList() : item.Key is { } one ? [one] : [];
        if (keys.Count == 0) return null;

        var statuses = await StatusesAsync(ct);
        var lines = new List<string>();
        var buttons = new List<WaitingButton>();
        var bases = new List<(string Key, int StatusId)>();
        var isGroup = item.Tickets is { Count: > 0 };

        foreach (var (key, place) in keys.Select((k, i) => (k, i)))
        {
            if (await LoadAsync(key, tracked: false, ct) is not { } issue) continue;
            if (statuses.FirstOrDefault(s => s.Id == issue.StatusId) is not { } from) continue;
            if (RunMoves.TargetFor(Kind, statuses, from) is not { } target) continue;
            if (!await PersonScope.SeesAsync(db, auth, personId, issue.ProjectId, ct)) continue;
            if (!SetterAuthority.MayMoveInto(target, await ApprovesAsync(db, personId, issue.ProjectId, ct))) continue;
            if (IssueMoves.MergeColumnRefusal(issue, target) is not null) continue;
            if (Beside(issue) is not { } beside) continue;

            lines.Add($"Moves {key} from {from.Name} into {target.Name}.");
            buttons.Add(new WaitingButton(VerbOf(place), Cut(LabelOf(key, isGroup)), Primary && !isGroup));
            buttons.AddRange(beside);
            bases.Add((key, issue.StatusId));
        }

        if (bases.Count == 0) return null;

        var basis = isGroup
            ? string.Join(',', bases.Select(b => $"{b.Key}={b.StatusId.ToString(CultureInfo.InvariantCulture)}"))
            : bases[0].StatusId.ToString(CultureInfo.InvariantCulture);

        // Nothing is given out twice from one place: what the run already gave out from here is not given again.
        return seenBases.Contains(basis) ? null : new WaitingOffer(basis, lines, buttons);
    }

    public async Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct)
    {
        if (PlaceOf(verb) is not { } place || row.Basis is null || row.IssueKey is null) return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");

        var (key, expected) = Read(row, place);
        if (key is null || expected is not { } expectedId) return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");

        var names = await roster.NamesAsync([personId], ct);
        if (!names.TryGetValue(personId, out var name))
            return Refused("Hatch does not know who you are", "Your link to Hatch no longer names a person. Link your account in Settings, then press the button again.");

        if (await LoadAsync(key, tracked: true, ct) is not { } issue)
            return Refused("This ticket is gone", $"There is no {key} any more, and nothing was changed.");

        // The projects the person sees now, not at the start of the run.
        if (!await PersonScope.SeesAsync(db, auth, personId, issue.ProjectId, ct))
            return Refused("You cannot see this project", $"{key} is in a project you no longer see, so nothing was changed.");

        if (issue.StatusId != expectedId)
            return new WaitingFinish.Cleared($"{key} was moved by somebody else, so nothing changed.");

        var statuses = await StatusesAsync(ct);
        if (statuses.FirstOrDefault(s => s.Id == issue.StatusId) is not { } from
            || RunMoves.TargetFor(Kind, statuses, from) is not { } target)
            return Refused("This move is no longer open", $"{key} has no column to move into from here, so nothing was changed.");

        var approves = await ApprovesAsync(db, personId, issue.ProjectId, ct);
        var who = MovingPerson.Of(name, personId, approves);

        // A person without an override: a full column refuses.
        switch (await moves.MoveAsync(issue, target, expectedId, who, wipOverride: false, after: null, before: null, ct, key))
        {
            case MoveResult.Moved:
                return new WaitingFinish.Finished($"Moved {key} into {target.Name}.");

            case MoveResult.Stale:
                return new WaitingFinish.Cleared($"{key} was moved by somebody else, so nothing changed.");

            case MoveResult.Refused refused:
                return Refused("Nothing was moved", refused.Words);

            default:
                return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");
        }
    }

    /// <summary>The ticket and the column the item was given out for, at <paramref name="place"/>.</summary>
    private static (string? Key, int? StatusId) Read(EfHatchChatWaitingRunItem row, int place)
    {
        if (!row.Basis!.Contains('='))
            return place == 0 && int.TryParse(row.Basis, NumberStyles.None, CultureInfo.InvariantCulture, out var one)
                ? (row.IssueKey, one) : (null, null);

        var parts = row.Basis.Split(',');
        if (place >= parts.Length) return (null, null);

        var pair = parts[place].Split('=');
        return pair.Length == 2 && int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out var status)
            ? (pair[0], status) : (null, null);
    }

    /// <summary>The issue a key names, with its project; tracked where it is about to move.</summary>
    protected async Task<EfHatchIssue?> LoadAsync(string key, bool tracked, CancellationToken ct)
    {
        if (!IssueKey.TryParse(key, out var projectKey, out var number)) return null;

        var query = db.Issues.Include(i => i.Project).WithKey(projectKey, number);
        return await (tracked ? query : query.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    private Task<List<EfHatchStatus>> StatusesAsync(CancellationToken ct) =>
        db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);

    /// <summary>
    /// Whether <paramref name="personId"/> is an owner or approver of the project, read from the member rows by the
    /// person's id: not the request's <see cref="IProjectAccess"/>, which answers for the caller of a request and a
    /// listener has none. A listener has no request either, so the context's filters hide no project from it.
    /// </summary>
    internal static async Task<bool> ApprovesAsync(HatchContext db, Guid personId, int projectId, CancellationToken ct)
    {
        var roles = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == projectId && m.PersonId == personId)
            .Select(m => m.Role)
            .ToListAsync(ct);
        return SetterAuthority.Approves(roles.Contains(ProjectMemberRole.Owner), roles.Contains(ProjectMemberRole.Approver));
    }

    private static WaitingFinish Refused(string title, string body) =>
        new WaitingFinish.Refused(new ChatMessageContent(title, body, [], []));

    private static string Cut(string text) =>
        text.Length <= MaxLabelLength ? text : text[..(MaxLabelLength - 1)].TrimEnd() + "…";
}
