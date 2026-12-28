using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A project's level, written one way for <c>PUT /api/projects/{id}/priority</c> and for the part's proposal to
/// set it, each naming the actor it is given: the level, who set it and when, and the one event the change leaves.
/// </summary>
internal static class ProjectPriorityWrites
{
    /// <summary>
    /// Stages the change on <paramref name="project"/> and its event, and returns whether anything changed. Setting what
    /// the project already holds stages nothing. The caller saves. <paramref name="keepBy"/> and <paramref name="keepAt"/>
    /// put back who set the level and when, as an undo does; without them the change is <paramref name="actor"/>'s, now.
    /// </summary>
    public static bool Stage(
        HatchContext db, EfHatchProject project, string level, string actor, DateTimeOffset now,
        (string? By, DateTimeOffset? At)? keep = null)
    {
        if (level == project.Priority) return false;

        var was = project.Priority;
        var since = project.PriorityAt;
        project.Priority = level;
        project.PriorityBy = keep is { } held ? held.By : actor;
        project.PriorityAt = keep is { } kept ? kept.At : now;

        // The row keeps only the level in force, so each change leaves one event: what a pause read
        // folds to know when a project was paused. It names no area or capability.
        db.ProjectEvents.Add(new EfHatchProjectEvent
        {
            ProjectId = project.Id,
            Actor = actor,
            Kind = EfHatchProjectEvent.PriorityChanged,
            Payload = JsonSerializer.Serialize(new { from = was, to = level, since }),
            At = now,
        });
        return true;
    }
}
