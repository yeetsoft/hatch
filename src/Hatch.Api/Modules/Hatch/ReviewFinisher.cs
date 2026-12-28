using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Approves a review from a run: moves the ticket on from the review column, as the approve hop does. A link button
/// to the pull request sits beside it, read from the ticket - the waiting list's item carries none - and a review
/// with no pull request recorded is not offered, since there would be nothing to look at.
/// </summary>
public sealed class ReviewFinisher(HatchContext db, IssueMoves moves, ChatLinkRoster roster, IOptions<AuthOptions> auth)
    : MoveFinisher(db, moves, roster, auth)
{
    protected override string Kind => WaitingKinds.Review;
    protected override bool Primary => true;
    protected override string VerbOf(int place) => "approve";
    protected override int? PlaceOf(string verb) => verb == "approve" ? 0 : null;
    protected override string LabelOf(string key, bool grouped) => "Approve";

    protected override IReadOnlyList<WaitingButton>? Beside(EfHatchIssue issue) =>
        string.IsNullOrWhiteSpace(issue.PullRequestUrl)
            ? null
            : [new WaitingButton(ChatRunAction.Link, "Pull request", Url: issue.PullRequestUrl)];
}
