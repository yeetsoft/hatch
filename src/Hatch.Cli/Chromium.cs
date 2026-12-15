using System.Globalization;
using System.Text.RegularExpressions;

namespace Hatch.Cli;

/// <summary>
/// Finds the Chromium Playwright keeps in its browsers cache - the one a runner
/// already has, declared as <c>playwright-browsers</c> - so a command can run it
/// headless without installing a browser of its own.
/// </summary>
public static partial class Chromium
{
    // Playwright's own folder names, newest build number last in the name. The
    // headless shell is the smaller, quicker program and is preferred; the full
    // browser is the fallback, since it takes the same flags.
    private static readonly string[] Families = ["chromium_headless_shell-", "chromium-"];

    [GeneratedRegex(@"^(?<family>chromium_headless_shell|chromium)-(?<number>\d+)$")]
    private static partial Regex FolderName();

    /// <summary>
    /// The browser's executable, or null where the cache is missing, empty,
    /// unreadable or kept inside <c>node_modules</c> (<c>PLAYWRIGHT_BROWSERS_PATH=0</c>).
    /// Reads only <paramref name="env"/> and the cache.
    /// </summary>
    public static string? Find(string os, Func<string, string?> env)
    {
        var (dir, _) = Detect.PlaywrightCache(os, env);
        if (dir is null || !Directory.Exists(dir)) return null;

        var names = os switch
        {
            "windows" => new[] { "chrome-headless-shell.exe", "chrome.exe" },
            "macos" => ["chrome-headless-shell", "Chromium"],
            _ => ["chrome-headless-shell", "chrome"],
        };

        try
        {
            foreach (var family in Families)
            {
                var folders = Directory.EnumerateDirectories(dir)
                    .Select(path => (Path: path, Match: FolderName().Match(System.IO.Path.GetFileName(path))))
                    .Where(f => f.Match.Success && f.Match.Groups["family"].Value + "-" == family)
                    .OrderByDescending(f => long.Parse(f.Match.Groups["number"].Value, CultureInfo.InvariantCulture));

                foreach (var folder in folders)
                {
                    var found = Directory
                        .EnumerateFiles(folder.Path, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true })
                        .Where(file => names.Contains(System.IO.Path.GetFileName(file), StringComparer.Ordinal))
                        .OrderBy(file => Array.IndexOf(names, System.IO.Path.GetFileName(file)))
                        .ThenBy(file => file, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (found is not null) return found;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OverflowException)
        {
            return null;
        }

        return null;
    }
}
