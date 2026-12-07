using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// Which Node.js release a <c>hatch install node@...</c> means, chosen from the vendor's own release
/// index. Pure: it reads text and answers text, so it is tested without a network.
/// </summary>
public static class NodeRelease
{
    /// <summary>The vendor's release index, newest first.</summary>
    public const string IndexUrl = "https://nodejs.org/dist/index.json";

    /// <summary>The directory one release's files, and its checksum list, are published in.</summary>
    public static string ReleaseUrl(string version) => $"https://nodejs.org/dist/v{version}/";

    /// <summary>The checksum list of one release.</summary>
    public static string ShasumsUrl(string version) => ReleaseUrl(version) + "SHASUMS256.txt";

    /// <summary>Whether <paramref name="version"/> names one release exactly - three components.</summary>
    public static bool IsExact(string version) => version.Split('.').Length == 3;

    /// <summary>
    /// The release <paramref name="wanted"/> means, out of the index text: the latest long-term-support
    /// release for null, the highest <c>major</c> or <c>major.minor</c> release for one or two components.
    /// Prereleases are skipped, and versions are compared as numbers, so 22.10 is above 22.9. Answers
    /// the version without its <c>v</c>, or null when the index holds none that fits.
    /// </summary>
    public static string? Choose(string indexJson, string? wanted)
    {
        var parts = wanted?.Split('.') ?? [];
        var best = (Key: (int[]?)null, Version: (string?)null);

        using var document = JsonDocument.Parse(indexJson);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("version", out var versionElement) || versionElement.GetString() is not { } raw) continue;

            var version = raw.TrimStart('v');
            if (version.Contains('-') || Key(version) is not { } key) continue;

            if (wanted is null)
            {
                // The index is newest first, and the first long-term release is the latest one.
                if (entry.TryGetProperty("lts", out var lts) && lts.ValueKind == JsonValueKind.String) return version;
                continue;
            }

            if (parts.Where((part, i) => !int.TryParse(part, out var number) || number != key[i]).Any()) continue;

            if (best.Key is null || Compare(key, best.Key) > 0) best = (key, version);
        }

        return best.Version;
    }

    /// <summary>The numbers of a <c>major.minor.patch</c> version, or null where it is not three whole numbers.</summary>
    public static int[]? Key(string version)
    {
        var parts = version.Split('.');
        if (parts.Length != 3) return null;

        var key = new int[3];
        for (var i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], out key[i])) return null;

        return key;
    }

    private static int Compare(int[] left, int[] right)
    {
        for (var i = 0; i < 3; i++)
            if (left[i] != right[i]) return left[i].CompareTo(right[i]);

        return 0;
    }

    /// <summary>The archive name for a release on a platform, or null for an operating system with none.</summary>
    public static string? ArchiveName(string version, string os, string arch) => os switch
    {
        "windows" => $"node-v{version}-win-{arch}.zip",
        "macos" => $"node-v{version}-darwin-{arch}.tar.gz",
        "linux" => $"node-v{version}-linux-{arch}.tar.gz",
        _ => null,
    };

    /// <summary>
    /// The SHA-256 the checksum list <paramref name="shasums"/> gives for <paramref name="file"/>, or null
    /// when it has no line for that file. A line is <c>hash  name</c>.
    /// </summary>
    public static string? Checksum(string shasums, string file)
    {
        foreach (var line in shasums.Split('\n'))
        {
            var fields = line.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 2 && fields[1].Trim().TrimStart('*') == file) return fields[0];
        }

        return null;
    }
}
