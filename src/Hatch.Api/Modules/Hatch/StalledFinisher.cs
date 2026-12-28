using System.Globalization;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Finishes a stalled or held ticket from a run, by the two writes the issue page makes: <em>Try again</em> resumes it
/// (<see cref="IssueHolds.SetAsync"/>), and <em>Make it human work</em> sets its human work to <c>human</c>
/// (<see cref="IssueHumanWork.SetAsync(HatchContext, EfHatchIssue, string, string, DateTimeOffset, CancellationToken)"/>),
/// both as the linked person.
/// </summary>
/// <remarks>
/// <para>The stall as it stands is the item's basis (<c>s</c> and the time it began, or <c>held</c>), so a run gives one
/// stall once. A press checks the ticket is still held or stalled and in that same stall: where somebody resumed it
/// meanwhile, or it stalled again, nothing is written and the item is cleared. The ticket keeps its stall mark after
/// <em>Make it human work</em>, as on the page; the run does not offer that stall again.</para>
/// <para>All three routes this and <see cref="FindingFinisher"/> stand for need the role <see cref="PersonRole.User"/>,
/// which is asked of the person the link names, when the buttons are offered and again at the press.</para>
/// </remarks>
public sealed class StalledFinisher(
    HatchContext db, ChatLinkRoster roster, IOptions<AuthOptions> auth, TimeProvider time) : IWaitingFinisher
{
    private const string Retry = "retry";
    private const string Human = "human";

    public bool Handles(string kind) => kind == WaitingKinds.Stalled;

    public async Task<WaitingOffer?> OfferAsync(
        WaitingItemDto item, Guid personId, IReadOnlySet<string> seenBases, CancellationToken ct)
    {
        if (item.Key is null || !IssueKey.TryParse(item.Key, out var projectKey, out var number)) return null;

        var issue = await db.Issues.AsNoTracking().Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null || BasisOf(issue) is not { } basis) return null;
        if (!await PersonScope.SeesAsync(db, auth, personId, issue.ProjectId, ct)) return null;
        if (!await roster.MaySetHumanWorkAsync(personId, ct)) return null;
        if (seenBases.Contains(basis)) return null;

        var lines = new List<string>
        {
            issue.StalledWhy is { Length: > 0 } why
                ? $"{item.Key} is stalled: {why}"
                : issue.Held ? $"{item.Key} is held until somebody releases it." : $"{item.Key} is stalled.",
        };
        var buttons = new List<WaitingButton> { new(Retry, "Try again", Primary: true) };
        if (!IsHuman(issue)) buttons.Add(new WaitingButton(Human, "Make it human work"));

        return new WaitingOffer(basis, lines, buttons);
    }

    public async Task<WaitingFinish> FinishAsync(EfHatchChatWaitingRunItem row, string verb, Guid personId, CancellationToken ct)
    {
        if (verb is not (Retry or Human) || row.Basis is null || row.IssueKey is null || !IssueKey.TryParse(row.IssueKey, out var projectKey, out var number))
            return Refused("This button no longer works", "Hatch cannot act on it any more. Do it from Hatch instead.");

        var names = await roster.NamesAsync([personId], ct);
        if (!names.TryGetValue(personId, out var name))
            return Refused("Hatch does not know who you are", "Your link to Hatch no longer names a person. Link your account in Settings, then press the button again.");

        if (!await roster.MaySetHumanWorkAsync(personId, ct))
            return Refused("You may not do this", "Resuming a ticket and setting its human work take the User role or above, so nothing was changed.");

        var key = row.IssueKey;
        var issue = await db.Issues.Include(i => i.Project).WithKey(projectKey, number).FirstOrDefaultAsync(ct);
        if (issue is null)
            return Refused("This ticket is gone", $"There is no {key} any more, and nothing was changed.");

        // The projects the person sees now, not at the start of the run.
        if (!await PersonScope.SeesAsync(db, auth, personId, issue.ProjectId, ct))
            return Refused("You cannot see this project", $"{key} is in a project you no longer see, so nothing was changed.");

        if (BasisOf(issue) != row.Basis)
            return new WaitingFinish.Cleared($"{key} was resumed by somebody else, so nothing changed.");

        var now = time.GetUtcNow();
        if (verb == Retry)
        {
            await IssueHolds.SetAsync(db, issue, held: false, name, now, ct);
            return new WaitingFinish.Finished($"Resumed {key}. The board will take it up again.");
        }

        if (IsHuman(issue))
            return new WaitingFinish.Cleared($"{key} is human work already, so nothing changed.");

        await IssueHumanWork.SetAsync(db, issue, HumanWorkValues.Human, name, now, ct);
        return new WaitingFinish.Finished($"Made {key} human work.");
    }

    /// <summary>The stall as it stands, or null where the ticket is neither stalled nor held.</summary>
    private static string? BasisOf(EfHatchIssue issue) =>
        issue.StalledAt is { } at ? "s" + at.UtcTicks.ToString(CultureInfo.InvariantCulture)
        : issue.Held ? "held"
        : null;

    /// <summary>Whether the ticket's own human work is already <c>human</c>, which the button would set.</summary>
    private static bool IsHuman(EfHatchIssue issue) =>
        HumanWorkValues.Name(issue.HumanWork, issue.HumanWorkLocal == true) == HumanWorkValues.Human;

    private static WaitingFinish Refused(string title, string body) =>
        new WaitingFinish.Refused(new ChatMessageContent(title, body, [], []));
}
