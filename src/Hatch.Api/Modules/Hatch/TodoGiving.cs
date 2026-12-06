using Hatch.Api.Services.Auth;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Sets and clears who gave a todo to whoever holds it now - the one place
/// that touches <see cref="EfHatchIssue.GivenByPersonId"/> and its three
/// companion columns, so every writer that gives a todo away agrees on what
/// that looks like. Stages the change; the caller saves.
/// </summary>
public static class TodoGiving
{
    /// <summary><paramref name="todo"/> was just given to whoever it now belongs to, by <paramref name="by"/>.</summary>
    public static void Give(EfHatchIssue todo, Actor by, DateTimeOffset now, long? commentId = null)
    {
        todo.GivenByPersonId = by.Kind == ActorKind.Person ? by.Id : null;
        todo.GivenByApiKeyId = by.Kind == ActorKind.Key ? by.Id : null;
        todo.GivenAt = now;
        todo.GivenCommentId = commentId;
    }

    /// <summary>Nobody gave <paramref name="todo"/> to whoever holds it: it was taken, or it belongs to nobody now.</summary>
    public static void Clear(EfHatchIssue todo)
    {
        todo.GivenByPersonId = null;
        todo.GivenByApiKeyId = null;
        todo.GivenAt = null;
        todo.GivenCommentId = null;
    }
}
