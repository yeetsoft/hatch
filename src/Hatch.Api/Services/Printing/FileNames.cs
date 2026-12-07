using System.Text;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// The one rule every printed file's name follows: a character a file system refuses becomes a
/// hyphen - the same set on every platform, not the one this machine's happens to refuse.
/// </summary>
public static class FileNames
{
    public static string Safe(string name)
    {
        var clean = new StringBuilder(name.Length);
        foreach (var c in name)
            clean.Append(c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? '-' : c);

        return clean.ToString();
    }
}
