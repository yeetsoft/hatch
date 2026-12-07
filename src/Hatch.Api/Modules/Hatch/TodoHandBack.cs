using System.Text.Json;
using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The write that puts a todo in somebody else's hands - the one place its holder changes and, for a person, it lands in their
/// inbox. <see cref="TodosController.PostTodoHandoff"/> (a person gives a todo away) and a key's draft
/// (<see cref="IssueThreadController.AddComment"/>, an agent gives it back) both call it, so the two cannot drift. Stages only:
/// the caller's save carries the events and the columns.
/// </summary>
/// <remarks>
/// Two halves, because a hand-off writes its note between them and the trail reads in the order things were staged: the holder
/// first (<see cref="Assign"/>), then the inbox (<see cref="ToInboxAsync"/>). <see cref="HandBackAsync"/> is the two together.
/// </remarks>
public static class TodoHandBack
{
    /// <summary>
    /// <paramref name="to"/> now holds <paramref name="todo"/>: stages <c>assignee_changed</c>, naming the real holder it had (reaching or not),
    /// and sets the two assignee columns.
    /// </summary>
    public static async Task Assign(
        HatchContext db, IActorDirectory actors, EfHatchIssue todo, Actor to, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        var was = await IssueProjection.ToAssigneeAsync(actors, todo.AssigneePersonId, todo.AssigneeApiKeyId, ct);
        todo.Events.Add(new EfHatchIssueEvent
        {
            Actor = actorName,
            Kind = EfHatchIssueEvent.AssigneeChanged,
            Payload = JsonSerializer.Serialize(new { from = AssigneeController.Side(was), to = AssigneeController.Side(to) }),
            At = now,
        });
        todo.AssigneePersonId = to.Kind == ActorKind.Person ? to.Id : null;
        todo.AssigneeApiKeyId = to.Kind == ActorKind.Key ? to.Id : null;
    }

    /// <summary>
    /// Sends <paramref name="todo"/> to the top of the inbox of the person who now holds it: steps its today lines up, then sets
    /// <c>InboxAt</c> to <paramref name="now"/> with its <c>inbox_changed</c> event. An agent is not somebody who looks at an inbox,
    /// so a todo given to a key is left where it was.
    /// </summary>
    public static async Task ToInboxAsync(
        HatchContext db, EfHatchIssue todo, Actor to, string actorName, DateTimeOffset now, CancellationToken ct)
    {
        if (to.Kind != ActorKind.Person) return;

        await TodayLines.StepUpAsync(db, todo, ct);
        TodoInbox.Set(todo, now, actorName, now);
    }

    /// <summary>The holder and, where <paramref name="inbox"/> is true, the inbox: everything but the note and the giver.</summary>
    public static async Task HandBackAsync(
        HatchContext db, IActorDirectory actors, EfHatchIssue todo, Actor to, string actorName, DateTimeOffset now, bool inbox, CancellationToken ct)
    {
        await Assign(db, actors, todo, to, actorName, now, ct);
        if (inbox) await ToInboxAsync(db, todo, to, actorName, now, ct);
    }
}
