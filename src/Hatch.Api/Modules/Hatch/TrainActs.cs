using Hatch.Api.Ef;
using Hatch.Api.Services.Auth;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one writer of a project's merge train's last driver act - see
/// <see cref="EfHatchProject.TrainActBy"/> and <see cref="TrainActKinds"/>.
/// Called beside the act itself, never after it: the caller's own
/// <c>SaveChangesAsync</c> carries the record, so an act and its record land
/// together or not at all (HA-2948).
/// </summary>
public class TrainActs(HatchContext db, Runners runners, IAuthService keys)
{
    /// <summary>
    /// Stages the project's last-act fields for <paramref name="runner"/>
    /// having just done <paramref name="kind"/> on <paramref name="issueId"/>.
    /// Whether <paramref name="runner"/> was the project's elected driver is
    /// read fresh, off the same election the heartbeat uses -
    /// <see cref="Runners.ProjectDriversAsync"/>.
    /// </summary>
    public async Task RecordAsync(
        EfHatchProject project, string runner, string kind, long issueId, DateTimeOffset now, CancellationToken ct)
    {
        var drivers = await runners.ProjectDriversAsync(db, keys, now, ct);
        var elected = drivers.TryGetValue(project.Id, out var driver)
            && string.Equals(driver.Name, runner, StringComparison.Ordinal);

        project.TrainActBy = runner;
        project.TrainActKind = kind;
        project.TrainActIssueId = issueId;
        project.TrainActAt = now;
        project.TrainActElected = elected;
        project.TrainOffElectionSince = elected ? null : project.TrainOffElectionSince ?? now;
    }
}
