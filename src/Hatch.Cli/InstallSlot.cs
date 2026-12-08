using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// What this process last learned about installing a dependency, as the board is told on a beat:
/// the id, and why it fails where it does. Two installers write here - <see cref="Provision"/> for
/// a declared dependency, and the pinned SDK check before a development session for a
/// <c>global.json</c> pin - each through its own source, so a fine report from one can never clear
/// a failure the other recorded for the same id.
/// </summary>
/// <remarks>
/// The board keeps one <c>install</c> row per checkout whatever the tool, and ends it on any fine
/// report. So a failure is held until that same id is later fine, within the source that recorded
/// it: another tool's result, or the same tool reported by the other source, leaves it alone.
/// </remarks>
public sealed class InstallSlot
{
    /// <summary>The source <see cref="Provision"/> writes through.</summary>
    public const string Declared = "declared";

    /// <summary>The source a <c>global.json</c> pin check writes through.</summary>
    public const string Pin = "pin";

    private readonly object _gate = new();
    private readonly Dictionary<string, (string Id, string? Why)> _answers = new(StringComparer.Ordinal);

    /// <summary>Records one check of <paramref name="id"/> from <paramref name="source"/>. A null <paramref name="why"/> means it is fine.</summary>
    public void Record(string source, string id, string? why)
    {
        lock (_gate)
        {
            if (_answers.TryGetValue(source, out var held) && held.Why is not null && held.Id != id) return;
            _answers[source] = (id, why is null ? null : OneLine(why));
        }
    }

    /// <summary>
    /// The id and why it fails; a null <c>Why</c> says that id is fine. Either source's failure wins
    /// over the other's fine, since a tool one source holds failed is not fine because the other
    /// reports something else is. Null where neither source has recorded anything.
    /// </summary>
    public (string Id, string? Why)? Answer()
    {
        lock (_gate)
        {
            if (_answers.Count == 0) return null;

            var failing = _answers.Values.FirstOrDefault(a => a.Why is not null);
            if (failing.Id is not null) return failing;

            return _answers.Values.First();
        }
    }

    /// <summary>
    /// A reason as it leaves the machine: its first line, keys masked. Never empty, since the board
    /// reads an empty reason as the tool being fine.
    /// </summary>
    internal static string OneLine(string why)
    {
        var first = why.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";
        return Scrub.Lines([first]).FirstOrDefault() ?? "the install failed";
    }
}
