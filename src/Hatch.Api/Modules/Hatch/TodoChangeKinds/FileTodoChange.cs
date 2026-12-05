using Hatch.Api.Ef;
using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Modules.Hatch.TodoChangeKinds;

/// <summary>
/// <c>file</c>: files a board ticket from a todo, through <see cref="IssuesController.CreateIssueAsync"/>, as <c>POST /api/issues</c>
/// files one. It carries <c>todo</c>, <c>project</c> (a board's key) and <c>type</c>. The ticket takes the todo's title and
/// description and is filed from the todo; the todo is left as it was. The answer is the ticket's key.
/// </summary>
public sealed class FileTodoChange : ITodoChangeKind
{
    private const string NoSuchProject = "there is no such project";

    public string Kind => "file";

    public async Task<TodoChangeOutcome> ApplyAsync(TodoChange change, TodoChangeRun run, CancellationToken ct)
    {
        var named = Fields.Todo(change, run);
        if (named.Key is null) return TodoChangeOutcome.Refuse(named.Refusal!);

        if (!change.TryText("project", out var projectKey, out var problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(projectKey)) return TodoChangeOutcome.Refuse("a ticket is filed into a project: name a board's key in project");
        if (!change.TryText("type", out var type, out problem)) return TodoChangeOutcome.Refuse(problem!);
        if (string.IsNullOrWhiteSpace(type)) return TodoChangeOutcome.Refuse("a ticket has a type: name it in type");

        var db = run.Service<HatchContext>();
        if (!IssueKey.TryParse(named.Key, out var todoProject, out var number)) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);
        var todo = await db.Issues.AsNoTracking().WithKey(todoProject, number).FirstOrDefaultAsync(ct);
        if (todo is null || todo.Type != EfHatchIssue.Todo) return TodoChangeOutcome.Refuse(ActionOutcome.NoSuchTodo);

        // The query filter has hidden a board outside the caller's scope, so one that is out of reach reads as one that is not there.
        var wanted = projectKey.Trim().ToUpperInvariant();
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Key == wanted, ct);
        if (project is null) return TodoChangeOutcome.Refuse(NoSuchProject);
        if (project.Kind == ProjectKinds.List) return TodoChangeOutcome.Refuse("a list takes todos, not tickets - name a board's project");

        var request = Ticket(todo, project.Id, type.Trim());
        var answer = await run.Controller<IssuesController>().CreateIssueAsync(request, null, ct, filedFromTodoId: todo.Id);

        // The key is the one the route gave the new ticket.
        if (answer.Result is ObjectResult { Value: IssueDto filed, StatusCode: >= 200 and < 300 }) return TodoChangeOutcome.Wrote(filed.Key);
        return ActionOutcome.From(answer, "", NoSuchProject);
    }

    /// <summary>The ticket a todo becomes: its title and its description. Kept apart so a change that carries texts of its own can replace them.</summary>
    private static IssueCreateRequest Ticket(EfHatchIssue todo, int projectId, string type) =>
        new(projectId, type, todo.Title, todo.Description, null, null, null);
}
