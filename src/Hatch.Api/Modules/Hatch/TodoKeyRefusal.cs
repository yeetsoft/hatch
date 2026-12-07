using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Marks the one kind of write a key may make to a todo it holds: a comment. Every other route that names a todo is refused
/// to a key by <see cref="TodoKeyRefusalFilter"/>, so a route added later is held without anyone remembering to hold it.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class KeyMayWriteTodoAttribute : Attribute
{
}

/// <summary>
/// Names the act a route is, for the sentence a key is refused with: one of the constants on <see cref="TodoKeyRefusals"/>.
/// A route with none is refused in the generic sentence.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class TodoActAttribute(string act) : Attribute
{
    public string Act { get; } = act;
}

/// <summary>
/// What a key is told when it tries to change a todo it holds. One sentence for each kind of act, all of the same shape: the
/// act, who may do it, and what the key can do instead.
/// </summary>
public static class TodoKeyRefusals
{
    public const string State = "closing, dropping or reopening a todo";
    public const string Handoff = "handing a todo on";
    public const string Place = "placing a todo in the rank";
    public const string Inbox = "sending a todo to the inbox";
    public const string Edit = "changing a todo";
    public const string Delete = "deleting a todo";
    public const string Attach = "attaching a file to a todo";
    public const string Wait = "making a todo wait on a ticket, or stopping the wait,";
    public const string File = "filing a ticket from a todo";
    public const string Move = "moving a todo";
    public const string Claim = "claiming a todo";
    public const string Assignee = "setting who has a todo";
    public const string Sent = "saying a draft was sent";

    /// <summary>A route that names no act of its own.</summary>
    public const string Generic = "doing that to a todo";

    /// <summary>What a key can do to a todo it holds, said in every sentence.</summary>
    public const string Instead = "comment on it, or post a draft and it goes back to them";

    /// <summary>The sentence a key is refused with for <paramref name="act"/>.</summary>
    public static string For(string act) => $"{act} is a person's call, not an agent's - {Instead}";
}

/// <summary>
/// Answers a key that writes to a todo it holds with 403 and a sentence, and writes nothing. A key has no more than its own
/// reads, its comments and its drafts on a todo: the single routes that would change it hide it from a key (404) and this is
/// what says why.
/// </summary>
/// <remarks>
/// <para>A resource filter, so it runs before model binding and a request that would be a 400 for its body is answered
/// first. It acts only when the caller is a key, the method writes, the route's <c>key</c> names a todo that key holds
/// (<see cref="ListAgents.HeldByAsync"/>) and the action is not marked <see cref="KeyMayWriteTodoAttribute"/>. Anything else
/// falls through to the answer it has always had, so a list, a todo the key does not hold and a board issue read exactly as
/// before and the key learns nothing about what it cannot see.</para>
///
/// <para>Refusing is the default, and allowing is the marker, so a route added next year is held without anyone remembering.
/// A queue of changes names its todos in a body and calls controller methods directly, so this filter never sees a change:
/// <see cref="ITodoChangeKind.KeyRefusal"/> is the same rule for it.</para>
/// </remarks>
public sealed class TodoKeyRefusalFilter : IAsyncResourceFilter
{
    private static readonly string ModuleNamespace = typeof(TodoKeyRefusalFilter).Namespace!;

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (await RefusalAsync(context) is { } refusal)
        {
            context.Result = refusal;
            return;
        }

        await next();
    }

    private static async Task<IActionResult?> RefusalAsync(ResourceExecutingContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) return null;

        if (context.ActionDescriptor is not ControllerActionDescriptor { ControllerTypeInfo.Namespace: { } ns } descriptor
            || ns != ModuleNamespace) return null;

        var metadata = descriptor.EndpointMetadata;
        if (metadata.OfType<KeyMayWriteTodoAttribute>().Any()) return null;

        if (!context.RouteData.Values.TryGetValue("key", out var named)
            || !IssueKey.TryParse(named as string, out var projectKey, out var number)) return null;

        var services = context.HttpContext.RequestServices;
        var ct = context.HttpContext.RequestAborted;
        var actors = services.GetRequiredService<IActorDirectory>();
        if (await actors.MeAsync(ct) is not { Kind: ActorKind.Key } me) return null;

        var held = await ListAgents.HeldByAsync(services.GetRequiredService<HatchContext>(), actors, me.Id, ct);
        if (!held.Keys.Contains(IssueKey.Format(projectKey, number))) return null;

        var act = metadata.OfType<TodoActAttribute>().LastOrDefault()?.Act ?? TodoKeyRefusals.Generic;
        return new ObjectResult(TodoKeyRefusals.For(act)) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
