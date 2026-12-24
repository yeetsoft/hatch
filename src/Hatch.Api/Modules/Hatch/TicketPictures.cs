using System.Text.RegularExpressions;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// A ticket's pictures: the images its Specification links, then those its
/// description links - each once, in order of first appearance, at most
/// <see cref="Max"/>. A picture is a markdown link or image whose target is
/// <c>/api/images/&lt;id&gt;</c>, relative or absolute, and nothing else: not an
/// attachment link, not a bare path.
///
/// <para>The browser says the same in <c>lib/ticketPictures.ts</c>. One sample
/// and its expected list are pinned on both sides, so the two cannot drift.</para>
/// </summary>
public static partial class TicketPictures
{
    public const int Max = 12;

    [GeneratedRegex(
        @"\[(?<alt>(?:\\.|[^\[\]\\\n])*)\]\([ \t]*(?:https?://[^/\s()]+)?/api/images/"
        + @"(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})"
        + @"(?:[?#][^\s()]*)?(?:[ \t]+""[^""\n]*"")?[ \t]*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    /// <summary>A backslash before ASCII punctuation, which markdown draws as the punctuation alone.</summary>
    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])")]
    private static partial Regex Escape();

    public static IReadOnlyList<PictureDto> Of(string? specification, string? description)
    {
        var pictures = new List<PictureDto>();
        var seen = new HashSet<string>();

        foreach (var text in new[] { specification, description })
        {
            if (string.IsNullOrEmpty(text)) continue;

            foreach (Match match in Link().Matches(text))
            {
                if (pictures.Count == Max) return pictures;

                var id = match.Groups["id"].Value.ToLowerInvariant();
                if (!seen.Add(id)) continue;

                var alt = Escape().Replace(match.Groups["alt"].Value, "$1").Trim();
                pictures.Add(new PictureDto(id, alt.Length > 0 ? alt : $"Picture {pictures.Count + 1}"));
            }
        }

        return pictures;
    }
}
