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
/// <param name="AskId">The stored row a command's private message is tied to, since it has no message id to find it by: the ask, for <see cref="ChatFixKind.Ask"/>, or the filed answer, for a type or a project. 0 for a reply in a thread, found by its message.</param>
public sealed record ChatFixTarget(ChatFixKind Kind, string? Type, int ProjectId, long AskId = 0);

/// <summary>
/// The one place that writes and reads what a button under a filing reply carries, so the reply that
/// draws a button and the handler that answers its press cannot disagree. The ticket is never in the
/// text: a press finds it by the message it was made on, so it cannot name another.
/// </summary>
/// <remarks>
/// Forms: <c>hatch.fix:type:{work|epic|story|task|bug}</c>, <c>hatch.fix:project:{projectId}</c> and
/// <c>hatch.fix:ask:{projectId}</c>, or <c>hatch.fix:ask:{projectId}:{askId}</c> where a command asked, since a private reply has no message id to find it by. A command's answer to a filing carries its row the same way: <c>hatch.fix:type:{type}:{rowId}</c> and <c>hatch.fix:project:{projectId}:{rowId}</c>. Anything else reads as null, a <c>hatch.answer:</c> button
/// included: a button of another kind is not an error.
/// </remarks>
public static class ChatFixAction
{
    public const string Prefix = "hatch.fix:";

    /// <summary>The types a reply offers, in the order its buttons run.</summary>
    public static readonly IReadOnlyList<string> Types = ["work", "epic", "story", "task", "bug"];

    /// <summary>The type button; with a <paramref name="rowId"/> above 0, the one under a command's private answer.</summary>
    public static string WriteType(string type, long rowId = 0)
    {
        if (!Types.Contains(type)) throw new ArgumentOutOfRangeException(nameof(type), "Not a type a reply offers.");
        return $"{Prefix}type:{type}{Row(rowId)}";
    }

    /// <summary>The project button; with a <paramref name="rowId"/> above 0, the one under a command's private answer.</summary>
    public static string WriteProject(int projectId, long rowId = 0) => $"{Prefix}project:{Id(projectId)}{Row(rowId)}";

    /// <summary>The ask button; with an <paramref name="askId"/> above 0, the one under a command's private ask.</summary>
    public static string WriteAsk(int projectId, long askId = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(askId);
        return askId > 0
            ? $"{Prefix}ask:{Id(projectId)}:{askId.ToString(CultureInfo.InvariantCulture)}"
            : $"{Prefix}ask:{Id(projectId)}";
    }

    /// <summary>What <paramref name="actionId"/> says, or null when it is not one of these.</summary>
    public static ChatFixTarget? Read(string? actionId)
    {
        if (actionId is null || !actionId.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var parts = actionId[Prefix.Length..].Split(':');
        // Three parts only where a command made the message: its row says which, as it has no message id.
        if (parts.Length == 3)
        {
            if (IdOf(parts[2]) is not { } row || row <= 0) return null;
            switch (parts[0])
            {
                case "ask":
                    return ProjectOf(parts[1]) is { } asked ? new ChatFixTarget(ChatFixKind.Ask, null, asked, row) : null;
                case "type":
                    return Types.Contains(parts[1]) ? new ChatFixTarget(ChatFixKind.Type, parts[1], 0, row) : null;
                case "project":
                    return ProjectOf(parts[1]) is { } moved ? new ChatFixTarget(ChatFixKind.Project, null, moved, row) : null;
                default:
                    return null;
            }
        }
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

    private static string Row(long rowId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowId);
        return rowId > 0 ? $":{rowId.ToString(CultureInfo.InvariantCulture)}" : "";
    }

    private static string Id(int projectId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(projectId);
        return projectId.ToString(CultureInfo.InvariantCulture);
    }

    private static long? IdOf(string text) =>
        text.Length > 0 && text.All(c => c is >= '0' and <= '9')
        && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    // The form is ASCII digits only: NumberStyles.None still lets some others through.
    private static int? ProjectOf(string text) =>
        text.Length > 0 && text.All(c => c is >= '0' and <= '9')
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
