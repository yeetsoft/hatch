using Hatch.Contracts;

namespace Hatch.Cli;

/// <summary>
/// What this process last learned about installing a dependency, as the board is told on a beat:
/// the id, and why it fails where it does. Both installers - <see cref="Provision"/> and the pinned
/// SDK check before a development session - record here, so they cannot drift.
/// </summary>
/// <remarks>
/// The board keeps one <c>install</c> row per checkout whatever the tool, and ends it on any fine
/// report. So a failure is held until that same id is later fine: another tool's result, fine or
/// failing, leaves it alone.
/// </remarks>
public sealed class InstallSlot
{
    private readonly object _gate = new();
    private (string Id, string? Why)? _answer;

    /// <summary>Records one check of <paramref name="id"/>. A null <paramref name="why"/> means it is fine.</summary>
    public void Record(string id, string? why)
    {
        lock (_gate)
        {
            if (_answer is { Why: not null } held && held.Id != id) return;
            _answer = (id, why is null ? null : OneLine(why));
        }
    }

    /// <summary>
    /// The id and why it fails; a null <c>Why</c> says that id is fine. Null where nothing has been
    /// checked.
    /// </summary>
    public (string Id, string? Why)? Answer()
    {
        lock (_gate) return _answer;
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
