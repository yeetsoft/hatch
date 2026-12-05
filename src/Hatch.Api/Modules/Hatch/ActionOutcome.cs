using Microsoft.AspNetCore.Mvc;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Reads what a route's action answered as what became of a change. The route's own sentence is the reason, word for word:
/// nothing here words a refusal of its own except for a bare <c>404</c>, which a route answers with no sentence at all.
/// </summary>
internal static class ActionOutcome
{
    /// <summary>The refusal of a todo that is not there, and of one in a list the caller is not in: one sentence for both.</summary>
    public const string NoSuchTodo = "there is no such todo";

    /// <summary>The same, for a list.</summary>
    public const string NoSuchList = "there is no such list";

    public static TodoChangeOutcome From<T>(ActionResult<T> result, string key, string missing) =>
        result.Result is { } answer ? From(answer, key, missing) : TodoChangeOutcome.Wrote(key);

    /// <summary>
    /// A value or any 2xx is written, under <paramref name="key"/>. A string body or a problem detail is the reason. A bare <c>404</c>
    /// reads <paramref name="missing"/>.
    /// </summary>
    public static TodoChangeOutcome From(IActionResult result, string key, string missing)
    {
        switch (result)
        {
            case NotFoundResult:
                return TodoChangeOutcome.Refuse(missing);
            case ObjectResult answer:
                var status = answer.StatusCode ?? StatusCodes.Status200OK;
                if (status is >= 200 and < 300) return TodoChangeOutcome.Wrote(key);
                return TodoChangeOutcome.Refuse(Describe(answer.Value) ?? (status == StatusCodes.Status404NotFound ? missing : Refused(status)));
            case StatusCodeResult answer:
                if (answer.StatusCode is >= 200 and < 300) return TodoChangeOutcome.Wrote(key);
                return TodoChangeOutcome.Refuse(answer.StatusCode == StatusCodes.Status404NotFound ? missing : Refused(answer.StatusCode));
            default:
                return TodoChangeOutcome.Refuse("that change could not be read as written - send it again");
        }
    }

    private static string Refused(int status) => $"the route that makes this write refused it ({status}) and gave no reason";

    private static string? Describe(object? body) => body switch
    {
        string sentence when !string.IsNullOrWhiteSpace(sentence) => sentence,
        ProblemDetails problem => problem.Detail ?? problem.Title,
        _ => null,
    };
}
