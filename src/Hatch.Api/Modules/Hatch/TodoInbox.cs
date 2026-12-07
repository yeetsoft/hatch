using System.Text.Json;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one place a todo's inbox time is set, and the <c>inbox_changed</c> event that says so.
/// </summary>
/// <remarks>
/// Lifted out of <see cref="TodosController"/> so a todo sent back by a ticket landing (<see cref="TodoReturns"/>) writes exactly
/// the event a person's own press does. Stages only: the caller's one save carries both the time and the event.
/// </remarks>
public static class TodoInbox
{
    /// <summary>The ticket the todo waited on reached a terminal column.</summary>
    public const string Landed = "landed";

    /// <summary>The ticket the todo waited on went to a deferred column.</summary>
    public const string Shelved = "shelved";

    /// <summary>
    /// Sets <c>InboxAt</c> to <paramref name="to"/> and stages the todo's <c>inbox_changed</c> event. A <paramref name="reason"/>
    /// is added to the payload only when given, so a person's own change keeps the payload it always had.
    /// </summary>
    public static void Set(EfHatchIssue todo, DateTimeOffset? to, string actor, DateTimeOffset now, string? reason = null)
    {
        todo.Events.Add(new EfHatchIssueEvent
        {
            Actor = actor,
            Kind = EfHatchIssueEvent.InboxChanged,
            Payload = reason is null
                ? JsonSerializer.Serialize(new { from = todo.InboxAt, to })
                : JsonSerializer.Serialize(new { from = todo.InboxAt, to, reason }),
            At = now,
        });
        todo.InboxAt = to;
    }
}
