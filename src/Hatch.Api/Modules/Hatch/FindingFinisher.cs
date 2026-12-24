using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Files a bug for a goose finding from a run, by the body the finding's bug route runs
/// (<see cref="FindingBugFiler"/>), as the linked person.
/// </summary>
/// <remarks>
/// <para>The finding's id is the item's basis, since a finding with no ticket has no key. It is not offered where the
/// finding names no project (the route needs a <c>projectKey</c>, which a button cannot ask), where the person cannot
/// see the project, or where it has a bug already. The bug is filed as the route files it by default: in the finding's
/// own project, expedited, with no pre-approval and in no chosen column.</para>
/// <para>The role is <see cref="PersonRole.User"/>, asked when the button is offered and again at the press, as in
/// <see cref="StalledFinisher"/>.</para>
/// </remarks>
public sealed class FindingFinisher(
    HatchContext db, FindingBugFiler filer, ChatLinkRoster roster, IOptions<AuthOptions> auth) : IWaitingFinisher
{
    private const string Verb = "bug";

    public bool Handles(string kind) => kind == WaitingKinds.GooseFinding;

    public async Task<WaitingOffer?> OfferAsync(
        WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct)
    {
        if (item.FindingId is not { } id) return null;

        var basis = id.ToString(CultureInfo.InvariantCulture);
        if (seenBases.Contains(basis)) return null;

        var finding = await db.GooseFindings.AsNoTracking().Include(f => f.Project).FirstOrDefaultAsync(f => f.Id == id, ct);
        if (finding is not { Project: { } project, BugIssueId: null }) return null;
        if (!await PersonScope.SeesAsync(db, auth, personId, project.Id, ct)) return null;
        if (!await roster.MaySetHumanWorkAsync(personId, ct)) return null;

        return new WaitingOffer(
            basis,
            [$"Files a bug in {project.Key}: {FindingBugs.Title(finding)}"],
            [new WaitingButton(Verb, "File a bug", Primary: true)]);
    }

    public async Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct)
    {
        if (verb != Verb || !long.TryParse(row.Basis, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");

        var names = await roster.NamesAsync([personId], ct);
        if (!names.TryGetValue(personId, out var name))
            return Refused("Hatch does not know who you are", "Your link to Hatch no longer names a person. Link your account in Settings, then press the button again.");

        if (!await roster.MaySetHumanWorkAsync(personId, ct))
            return Refused("You may not do this", "Filing a bug takes the User role or above, so nothing was changed.");

        var finding = await db.GooseFindings.AsNoTracking().Include(f => f.Project).FirstOrDefaultAsync(f => f.Id == id, ct);
        if (finding is null)
            return Refused("This finding is gone", "The goose has no such finding any more, and nothing was changed.");

        if (finding.BugIssueId is { } filed)
            return new WaitingFinish.Cleared($"{await KeyOfAsync(filed, ct)} was filed for it by somebody else, so nothing changed.");

        if (finding.Project is not { } project)
            return Refused("This finding names no project", "A bug needs a project, and this finding names none. File it from Hatch, where you can say which.");

        // The projects the person sees now, not at the start of the run.
        if (!await PersonScope.SeesAsync(db, auth, personId, project.Id, ct))
            return Refused("You cannot see this project", $"The finding is about {project.Key}, a project you no longer see, so nothing was changed.");

        // Not an owner or approver, and with no pre-approval asked: the route's defaults.
        var who = MovingPerson.Of(name, personId, approves: false);
        switch (await filer.FileAsync(id, who, project, PriorityLevels.Expedited, ct))
        {
            case FindingBug.Filed made:
                return new WaitingFinish.Finished($"Filed {made.Bug.Key}.");

            case FindingBug.Existing existing:
                return new WaitingFinish.Cleared($"{existing.Bug.Key} was filed for it by somebody else, so nothing changed.");

            case FindingBug.Refused refused:
                return Refused("No bug was filed", refused.Words);

            default:
                return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");
        }
    }

    private async Task<string> KeyOfAsync(long issueId, CancellationToken ct) =>
        await IssueProjection.KeyOfAsync(db, issueId, ct) ?? "A bug";

    private static WaitingFinish Refused(string title, string body) =>
        new WaitingFinish.Refused(new ChatMessageContent(title, body, [], []));
}
