using System.Text.Json;
using Hatch.Contracts;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The one reader and writer of <see cref="EfHatchProject.TrainRestartHeard"/>: the loops that have said they heard
/// the project's newest restart, so the route that records it, the heartbeat that tells and the read that shows cannot
/// take it differently.
/// </summary>
internal static class TrainRestarts
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Row(string Runner, DateTimeOffset At);

    /// <summary>Every loop that heard the project's newest restart, in the order it said so. A column that does not parse reads as nobody.</summary>
    public static IReadOnlyList<TrainHeardDto> HeardOf(EfHatchProject project)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<Row>>(project.TrainRestartHeard, Web) ?? [])
                .Where(r => !string.IsNullOrEmpty(r.Runner))
                .Select(r => new TrainHeardDto(r.Runner, r.At))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Whether the runner named <paramref name="runner"/> has said it heard the project's newest restart.</summary>
    public static bool HeardBy(EfHatchProject project, string runner) =>
        HeardOf(project).Any(h => string.Equals(h.Runner, runner, StringComparison.Ordinal));

    /// <summary>Adds <paramref name="runner"/> to who heard, once. Returns false, writing nothing, where it already had.</summary>
    public static bool Hear(EfHatchProject project, string runner, DateTimeOffset now)
    {
        var heard = HeardOf(project);
        if (heard.Any(h => string.Equals(h.Runner, runner, StringComparison.Ordinal))) return false;

        project.TrainRestartHeard = JsonSerializer.Serialize(
            heard.Select(h => new Row(h.Runner, h.At)).Append(new Row(runner, now)), Web);
        return true;
    }
}
