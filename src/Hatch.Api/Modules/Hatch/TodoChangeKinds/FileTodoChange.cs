using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>file</c>: files a board ticket from a todo, through <see cref="IssuesController.CreateIssueAsync"/>, as <c>POST /api/issues</c>
/// files one. It carries <c>todo</c>, <c>project</c> (a board's key) and <c>type</c>, and may carry a <c>title</c> and a
/// <c>description</c> of the ticket's own. The ticket is filed from the todo, and the todo then waits on it and no longer needs a
/// ticket. The answer is the ticket's key.
/// </summary>
/// <remarks>
/// <para>A text that is sent is used, even if empty; one that is absent or null is the todo's. Nothing else of the todo reaches the
/// board: not who asked, not where the ask came from, not the todo's key or its list.</para>
///
/// <para>Every refusal this kind owns is judged before the ticket is filed, because the queue can undo a change only where there is a
/// transaction. A refusal after that - the route that clears the flag refusing - is returned and the queue rolls the change back.</para>
/// </remarks>
public sealed class FileTodoChange : ITodoChangeKind
{
    private const string NoSuchProject = "there is no such project";

    public string Kind => "file";

    /// <summary>The sentence a key is refused with for this kind, said before the todo is read, so a todo the key does not have is answered the same.</summary>
    public string KeyRefusal(TodoChange change) => TodoKeyRefusals.For(TodoKeyRefusals.File);

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var named = Fields.Todo(change, run);
        if (named.Key is null) return TodoChangeOutcome.Refuse(named.Refusal!);

        if (!change.TryText("project", out var projectKey, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(projectKey)) return TodoChangeOutcome.Refuse("a ticket is filed into a project: name a board's key in project");
        if (!change.TryText("type", out var type, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(type)) return TodoChangeOutcome.Refuse("a ticket has a type: name it in type");
        if (!change.TryText("title", out var title, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (!change.TryText("description", out var description, out problem)) return TodoChangeOutcome.Refuse(problem!);

        var db = run.Service<HatchContext>();
        if (!IssueKey.TryParse(named.Key, out var todoProject, out var number)) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);
        var todo = await db.Issues.Include(i => i.Project).WithKey(todoProject, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

        // The query filter has hidden a board outside the caller's scope, so one that is out of reach reads as one that is not there.
        var wanted = projectKey.Trim().ToUpperInvariant();
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Key == wanted, ct);
        if (project is null) return TodoChangeOutcome.Refuse(NoSuchProject);
        if (project.Kind == ProjectKinds.List) return TodoChangeOutcome.Refuse("a list takes todos, not tickets - name a board's project");

        // A closed todo waits on nothing, so it is refused here, before a ticket exists for it to wait on.
        var waits = run.Controller<TodoWaitsController>();
        var canonical = Fields.Canonical(named.Key);
        if (await waits.IsClosedAsync(todo, ct)) return TodoChangeOutcome.Refuse($"{canonical} is closed - reopen it before filing a ticket from it");

        var needsTicket = todo.NeedsTicket;
        var todoId = todo.Id;
        var request = Ticket(todo, project.Id, type.Trim(), title, description);
        var answer = await run.Controller<IssuesController>().CreateIssueAsync(request, null, ct, filedFromTodoId: todoId);

        // The key is the one the route gave the new ticket.
        if (answer.Result is not ObjectResult { Value: IssueDto filed, StatusCode: >= 200 and < 300 }) return ActionOutcome.From(answer, "", NoSuchProject);

        // Creating a ticket may clear what the context tracks, so both ends are read again.
        todo = await db.Issues.Include(i => i.Project).FirstAsync(i => i.Id == todoId, ct);
        if (!IssueKey.TryParse(filed.Key, out var ticketProject, out var ticketNumber)) return TodoChangeOutcome.Wrote(filed.Key);
        var ticket = await db.Issues.Include(i => i.Project).WithKey(ticketProject, ticketNumber).FirstAsync(ct);

        // The ticket has just been filed, so it has not landed, whatever column it was born in: the wait skips the route's landed check.
        await waits.AddWaitAsync(todo, ticket, ct);

        if (needsTicket)
        {
            // Cleared through the route that writes the event, which writes none where the field is already false.
            var cleared = await run.Controller<IssuesController>().PatchIssue(
                canonical, new IssuePatchRequest(null, null, null, null, null, null, null, null, null, null, NeedsTicket: false), ct);
            var outcome = ActionOutcome.From(cleared, filed.Key, ActionOutcome.NoSuchTodo);
            if (!outcome.IsWritten) return outcome;
        }

        return TodoChangeOutcome.Wrote(filed.Key);
    }

    /// <summary>The ticket a todo becomes: the title and description it was given, or else the todo's own.</summary>
    private static IssueCreateRequest Ticket(EfHatchIssue todo, int projectId, string type, string? title, string? description) =>
        new(projectId, type, title ?? todo.Title, description ?? todo.Description, null, null, null);
}
