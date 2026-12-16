using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Whether a project's merge train has been stuck on the same head long
/// enough that its driver should be passed over - the data HA-2076's stall
/// rule is judged on. A pure static class for the reason
/// <see cref="BroughtCurrent"/> is one: it reads nothing and writes nothing
/// of its own, only mutating the two watch columns it is handed.
/// </summary>
public static class TrainWatch
{
    /// <summary>
    /// Folds one project's watch columns forward by one heartbeat and says
    /// whether its head has been judged <see cref="WorkKinds.Merge"/> or
    /// <see cref="WorkKinds.Update"/> continuously for at least
    /// <paramref name="bound"/>.
    /// </summary>
    /// <param name="head">
    /// This project's current head - see <see cref="Dispatch.TrainHeadsAsync"/> -
    /// or null while its merges column has none.
    /// </param>
    /// <param name="hasDriver">
    /// Whether some live, eligible runner currently drives this project -
    /// passing a head over with nobody to pass it to would strand it, not
    /// fix it.
    /// </param>
    /// <remarks>
    /// Not a stateless <c>since</c>: a head that has merely sat in the column
    /// for hours - the next row up after an earlier merge - has done nothing
    /// a driver could be blamed for, so the clock starts only once this head
    /// is first seen acting, and restarts whenever it changes, is cleared, or
    /// is given a fresh window by a pass-over of its own.
    /// </remarks>
    public static bool Observe(EfHatchProject project, Dispatch.TrainHead? head, bool hasDriver, DateTimeOffset now, TimeSpan bound)
    {
        if (head is null || head.Kind is not (WorkKinds.Merge or WorkKinds.Update))
        {
            Clear(project);
            return false;
        }

        if (!hasDriver)
        {
            // Every eligible runner may have been passed over on this head, so
            // the election has nobody left to name. Clearing then would wipe the
            // roster at the very moment it is true - keep it, and restart the
            // clock so a runner that turns up later gets a full window. With no
            // roster, or a different head, there is nothing to keep.
            if (head.IssueId == project.TrainWatchedIssueId && RunnerTagColumn.Read(project.TrainStalledDrivers).Count > 0)
            {
                project.TrainWatchedSince = now;
                return false;
            }

            Clear(project);
            return false;
        }

        if (head.IssueId != project.TrainWatchedIssueId || project.TrainWatchedSince is null)
        {
            // A new head is a new case: the runners passed over on the last one
            // say nothing about this one.
            project.TrainWatchedIssueId = head.IssueId;
            project.TrainWatchedSince = now;
            project.TrainReadySince = now;
            project.TrainStalledDriver = null;
            project.TrainStalledDrivers = "[]";
            return false;
        }

        return now - SinceOf(project.TrainWatchedSince.Value, head) >= bound;
    }

    /// <summary>
    /// When the head's clock started: the later of the watch's own start and the
    /// moment its branch was brought current, since a head that has just been
    /// brought current has done nothing yet to be blamed for.
    /// </summary>
    internal static DateTimeOffset SinceOf(DateTimeOffset watchedSince, Dispatch.TrainHead head) =>
        head.BroughtCurrentAt is { } broughtCurrentAt && broughtCurrentAt > watchedSince ? broughtCurrentAt : watchedSince;

    /// <summary>
    /// When <see cref="Observe"/> will judge the head stalled, were nothing to
    /// move it first: <see cref="SinceOf"/> and <paramref name="bound"/>. Null where
    /// <see cref="Observe"/> would clear the watch - no head, or a head that is
    /// not <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/> - and
    /// where the project is not watching this head yet.
    /// </summary>
    internal static DateTimeOffset? NextPassOverAt(EfHatchProject project, Dispatch.TrainHead? head, bool hasDriver, TimeSpan bound)
    {
        if (head is null || head.Kind is not (WorkKinds.Merge or WorkKinds.Update)) return null;
        if (!hasDriver || head.IssueId != project.TrainWatchedIssueId || project.TrainWatchedSince is not { } since) return null;

        return SinceOf(since, head) + bound;
    }

    /// <summary>
    /// The runner a <c>driver_stalled</c> event passed over and the one it
    /// elected, each null where the payload did not say. The one reader of that
    /// payload, so the attention page, the ready check and the trains read
    /// cannot take it differently.
    /// </summary>
    internal static (string? PassedOver, string? Elected) StalledPayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return (null, null);

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return (Read(doc.RootElement, "passedOver"), Read(doc.RootElement, "elected"));
        }
        catch (JsonException)
        {
            return (null, null);
        }

        static string? Read(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Forgets everything the watch holds for <paramref name="project"/> - the head, both clocks, the latest pass-over
    /// and the roster of them - the one forgetting, for a restart to call. The next beat's <see cref="Observe"/> looks at
    /// the head as for the first time.
    /// </summary>
    internal static void Forget(EfHatchProject project) => Clear(project);

    private static void Clear(EfHatchProject project)
    {
        project.TrainWatchedIssueId = null;
        project.TrainWatchedSince = null;
        project.TrainReadySince = null;
        project.TrainStalledDriver = null;
        project.TrainStalledDrivers = "[]";
    }
}
