using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the loop is waiting on a person for: a pull request nobody has
/// reviewed, and a question nobody has answered - and, listed beside them but
/// not counted, the branches in review that have stopped merging.
///
/// The nav strip draws it on every page, so it has to be one request rather
/// than two. Two polls can be a poll interval apart, and a badge counting one
/// instant beside a panel drawn from another shows up as a lit control whose
/// list is empty - which is the one failure a widget like this cannot recover
/// from, because after it happens twice nobody reads it again.
/// </summary>
/// <remarks>
/// Neither half restates a rule that already lives somewhere. Which column is
/// the review column is <see cref="Columns.AwaitingReview"/>'s answer, measured
/// off the board's shape and not off a name, and what makes a question wait on
/// somebody is <see cref="Questions.WaitingAsync"/>'s - the same call the board
/// badges a card with. A browser that derived either for itself would be the
/// same rule written twice, in two languages, and the two would drift.
/// </remarks>
[ApiController]
[Route("api/attention")]
[RequireRole(PersonRole.User, AcceptKey = true)]
public class AttentionController(HatchContext db, IActorDirectory actors, Runners runners, TimeProvider time, Dispatch dispatch, BackupService backup, IAuthService keys, GooseWatch gooseWatch, IOptions<HatchOptions> options, ICallerIdentity caller, RunnerSessions sessions, IOptions<AuthOptions> auth, TrainShare? trainShare = null) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AttentionDto>> GetAttention(CancellationToken ct)
    {
        // One load for the whole request (HA-2797): every board-wide fold below
        // - the deadlock scan, waiting-on-a-runner, the project line, runner
        // capacity, this reader's own tree and the review column's match - folds
        // it in memory rather than reading its own.
        var load = await dispatch.SharedLoadAsync(ScanCaller.Attention, ct);

        var read = new AttentionRead(db, actors, runners, time, dispatch, backup, keys, gooseWatch, options, caller, sessions, auth, trainShare);
        return await read.ReadAsync(load, ct);
    }
}
