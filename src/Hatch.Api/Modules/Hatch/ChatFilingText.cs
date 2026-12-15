using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A message that mentions the app, read as a ticket. Its first words may name the type - a word,
/// <c>bug</c> or <c>bug:</c>, or the type's emoji - and the project, by its key, in either order.
/// What is left is the ticket: its first line the title, the rest the description. A type not named
/// is <see cref="DefaultType"/>. A project not named is the room's one project; a room with several
/// needs it named.
/// </summary>
public static class ChatFilingText
{
    /// <summary>The type of a ticket whose message names none.</summary>
    public const string DefaultType = "task";

    /// <summary>The types a message may name. A todo is not a ticket on a board.</summary>
    public static IReadOnlyList<string> Types => EfHatchIssue.BoardTypes;

    private static readonly char[] Spaces = [' ', '\t'];

    /// <summary>
    /// What the message says, as a ticket. <paramref name="projectKeys"/> are the room's projects;
    /// <paramref name="typeEmoji"/> is the workspace's pattern, or null.
    /// </summary>
    public static ChatFiling Read(string text, IReadOnlyList<string> projectKeys, string? typeEmoji)
    {
        var rest = (text ?? "").Replace("\r\n", "\n").Trim();
        string? type = null;
        string? key = null;

        // At most one type and one project, from the front, in either order.
        for (var i = 0; i < 2; i++)
        {
            var end = rest.IndexOfAny([' ', '\t', '\n']);
            var word = end < 0 ? rest : rest[..end];
            var bare = word.TrimEnd(':', ',', '.');

            // An emoji's name ends in a colon of its own, so it is read whole.
            if (type is null && (TypeWord(bare) ?? ChatTypeEmoji.TypeOf(word.TrimEnd(',', '.'), typeEmoji) ?? ChatTypeEmoji.TypeOf(bare, typeEmoji)) is { } named)
                type = named;
            else if (key is null && projectKeys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.OrdinalIgnoreCase)) is { } found)
                key = found;
            else
                break;

            rest = (end < 0 ? "" : rest[end..]).TrimStart(Spaces).TrimStart(':', '-', '–', '—').Trim();
        }

        var lines = rest.Split('\n');
        var title = lines[0].Trim();
        var description = string.Join('\n', lines.Skip(1)).Trim();

        // A title too long for one is cut, and the whole of it goes in the description, so nothing is lost.
        if (title.Length > EfHatchIssue.MaxTitleLength)
        {
            description = rest;
            title = Cut(title, EfHatchIssue.MaxTitleLength);
        }

        if (title.Length > 0) title = char.ToUpperInvariant(title[0]) + title[1..];

        if (key is null && projectKeys.Count == 1) key = projectKeys[0];

        return new ChatFiling(type ?? DefaultType, key, title, description);
    }

    private static string? TypeWord(string word) =>
        Types.FirstOrDefault(t => string.Equals(t, word, StringComparison.OrdinalIgnoreCase));

    /// <summary>At most <paramref name="max"/> characters, at a space where there is one, ending in an ellipsis.</summary>
    private static string Cut(string text, int max)
    {
        var room = text[..(max - 1)];
        var space = room.LastIndexOf(' ');
        return (space > max / 2 ? room[..space] : room).TrimEnd() + "…";
    }
}

/// <summary>
/// A message read as a ticket. <see cref="ProjectKey"/> is null where the room carries several
/// projects and the message named none of them. <see cref="Title"/> is empty where it said nothing
/// but a type or a project.
/// </summary>
public record ChatFiling(string Type, string? ProjectKey, string Title, string Description);
