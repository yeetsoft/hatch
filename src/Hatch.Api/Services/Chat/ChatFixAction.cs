using System.Globalization;

namespace Hatch.Api.Services.Chat;

/// <summary>What a button of a filing reply asks for.</summary>
public enum ChatFixKind
{
    /// <summary>Set the ticket's type.</summary>
    Type,

    /// <summary>Move the ticket to another project.</summary>
    Project,

    /// <summary>File the ticket the reply asked about, in this project.</summary>
    Ask,
}

/// <summary>What a button of a filing reply says: the kind, and its type or its project.</summary>
/// <param name="Type">The type to set, for <see cref="ChatFixKind.Type"/>; null otherwise.</param>
/// <param name="ProjectId">The project, for <see cref="ChatFixKind.Project"/> and <see cref="ChatFixKind.Ask"/>; 0 otherwise.</param>
public sealed record ChatFixTarget(ChatFixKind Kind, string? Type, int ProjectId);

/// <summary>
/// The one place that writes and reads what a button under a filing reply carries, so the reply that
/// draws a button and the handler that answers its press cannot disagree. The ticket is never in the
/// text: a press finds it by the message it was made on, so it cannot name another.
/// </summary>
/// <remarks>
/// Forms: <c>hatch.fix:type:{epic|story|task|bug}</c>, <c>hatch.fix:project:{projectId}</c> and
/// <c>hatch.fix:ask:{projectId}</c>. Anything else reads as null, a <c>hatch.answer:</c> button
/// included: a button of another kind is not an error.
/// </remarks>
public static class ChatFixAction
{
    public const string Prefix = "hatch.fix:";

    /// <summary>The types a reply offers, in the order its buttons run.</summary>
    public static readonly IReadOnlyList<string> Types = ["epic", "story", "task", "bug"];

    public static string WriteType(string type)
    {
        if (!Types.Contains(type)) throw new ArgumentOutOfRangeException(nameof(type), "Not a type a reply offers.");
        return $"{Prefix}type:{type}";
    }

    public static string WriteProject(int projectId) => $"{Prefix}project:{Id(projectId)}";

    public static string WriteAsk(int projectId) => $"{Prefix}ask:{Id(projectId)}";

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatFixTarget? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var parts = actionId[Prefix.Length..].Split(':');
        if (parts.Length != 2) return null;

        switch (parts[0])
        {
            case "type":
                return Types.Contains(parts[1]) ? new ChatFixTarget(ChatFixKind.Type, parts[1], 0) : null;
            case "project":
                return ProjectOf(parts[1]) is { } project ? new ChatFixTarget(ChatFixKind.Project, null, project) : null;
            case "ask":
                return ProjectOf(parts[1]) is { } asked ? new ChatFixTarget(ChatFixKind.Ask, null, asked) : null;
            default:
                return null;
        }
    }

    private static string Id(int projectId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(projectId);
        return projectId.ToString(CultureInfo.InvariantCulture);
    }

    // The form is ASCII digits only: NumberStyles.None still lets some others through.
    private static int? ProjectOf(string text) =>
        text.Length > 0 && text.All(c => c is >= '0' and <= '9')
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
