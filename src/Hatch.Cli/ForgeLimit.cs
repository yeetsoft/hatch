using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// Which forge hosts this user has used up the rate limit of, and until when. One small file in the
/// user's own folder, host to time, so every loop and every <c>hatch</c> command this user runs on this
/// machine sees the same hold: runners signed in to one account share one allowance.
/// </summary>
/// <remarks>
/// Nothing here throws. A file that cannot be read or parsed is no hold, an entry past its time is
/// ignored, and a write that fails leaves the hold unkept - the forge then asks <c>gh</c> again, which is
/// what it did before there was a store. The file is created only by a write. It is read with
/// <see cref="JsonDocument"/> and written with <see cref="Utf8JsonWriter"/>, since the binary is trimmed.
/// </remarks>
public sealed class ForgeLimit
{
    /// <summary>The file's name in the user's folder.</summary>
    public const string FileName = "forge-limits.json";

    /// <summary>What every reason begins with, which is how <see cref="IsHold"/> knows one.</summary>
    public const string ReasonStart = "GitHub's rate limit for this account is used up";

    // One lock for every store in the process: each forge makes its own, over the same file.
    private static readonly Lock Gate = new();

    private readonly string? _folder;
    private readonly bool _memory;
    private readonly Dictionary<string, DateTimeOffset> _kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A store over <paramref name="folder"/>, or over <see cref="Settings.UserFolder"/> - read when first needed - where none is given.</summary>
    public ForgeLimit(string? folder = null) => _folder = folder;

    private ForgeLimit(bool memory) => _memory = memory;

    /// <summary>A store that keeps holds in this object alone and touches no file, for a forge built over a fake <c>gh</c>.</summary>
    public static ForgeLimit InMemory() => new(memory: true);

    /// <summary>When <paramref name="host"/> is held until, or null where it is not held at <paramref name="now"/>.</summary>
    public DateTimeOffset? Until(string host, DateTimeOffset now)
    {
        lock (Gate)
        {
            var live = Live(now);
            return live.TryGetValue(host, out var until) ? until : null;
        }
    }

    /// <summary>
    /// Holds <paramref name="host"/> until <paramref name="until"/>. True where that is news: no live hold
    /// stood, or this one is later. A hold that stands as long or longer is left, and is not news.
    /// </summary>
    public bool Hold(string host, DateTimeOffset until, DateTimeOffset now)
    {
        lock (Gate)
        {
            var live = Live(now);
            if (live.TryGetValue(host, out var standing) && standing >= until) return false;

            live[host] = until;
            Save(live);
            return true;
        }
    }

    /// <summary>The one line a held call answers with.</summary>
    public static string Reason(DateTimeOffset until) =>
        $"{ReasonStart} until {until.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC";

    /// <summary>Whether <paramref name="why"/> is the line <see cref="Reason"/> writes.</summary>
    public static bool IsHold(string? why) => why is not null && why.StartsWith(ReasonStart, StringComparison.Ordinal);

    private Dictionary<string, DateTimeOffset> Live(DateTimeOffset now)
    {
        var all = _memory ? new Dictionary<string, DateTimeOffset>(_kept, StringComparer.OrdinalIgnoreCase) : Read();
        foreach (var dead in all.Where(p => p.Value <= now).Select(p => p.Key).ToList()) all.Remove(dead);
        return all;
    }

    private Dictionary<string, DateTimeOffset> Read()
    {
        var held = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var file = FilePath();
            if (!File.Exists(file)) return held;

            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return held;

            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(entry.Value.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var until))
                    held[entry.Name] = until;
            }
        }
        catch (Exception)
        {
            // Whatever went wrong, no hold is the safe answer.
            return new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        }

        return held;
    }

    private void Save(Dictionary<string, DateTimeOffset> live)
    {
        if (_memory)
        {
            _kept.Clear();
            foreach (var (host, until) in live) _kept[host] = until;
            return;
        }

        try
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                foreach (var (host, until) in live.OrderBy(p => p.Key, StringComparer.Ordinal))
                    writer.WriteString(host, until.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteEndObject();
            }

            AtomicFile.WriteText(FilePath(), Encoding.UTF8.GetString(stream.ToArray()) + "\n");
        }
        catch (Exception)
        {
            // No hold kept: the next call asks gh again, as it did before.
        }
    }

    private string FilePath() => Path.Combine(_folder ?? Settings.UserFolder(), FileName);
}
