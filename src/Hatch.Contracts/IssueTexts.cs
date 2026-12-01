namespace Hatch.Contracts;

/// <summary>
/// Which of an issue's two texts a reader shows: the Specification where there is one,
/// and the description where there is none.
/// </summary>
/// <remarks>
/// One rule, kept here so the Api and the command line never come to disagree. A
/// Specification that is only white space counts as none. A reader that needs both
/// texts - the principles under an ambition, the files a shaping session is handed -
/// reads both and does not call this.
/// </remarks>
public static class IssueTexts
{
    /// <summary>
    /// <paramref name="specification"/> unless it is null or white space, else
    /// <paramref name="description"/>, else an empty string.
    /// </summary>
    public static string Chosen(string? description, string? specification) =>
        !string.IsNullOrWhiteSpace(specification) ? specification : description ?? "";
}
