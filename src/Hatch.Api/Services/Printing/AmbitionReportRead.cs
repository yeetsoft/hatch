using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// What <c>GET /api/ambitions/report</c> read, with what it was read from, so a
/// printed report is built from the same read and never from a second query of
/// the board.
/// </summary>
/// <param name="Report">The answer, as the route gives it.</param>
/// <param name="Statuses">The columns the read already holds, in board order.</param>
/// <param name="ProjectIds">The projects the caller chose; empty where none is chosen.</param>
/// <param name="Start">The first instant of the period.</param>
/// <param name="End">The last instant of the period.</param>
/// <param name="Covering">How the period was asked for: <see cref="TwoWeeks"/>, <see cref="SinceStart"/> or <see cref="Dates"/>.</param>
public sealed record AmbitionReportRead(
    AmbitionReportDto Report,
    IReadOnlyList<EfHatchStatus> Statuses,
    IReadOnlyList<int> ProjectIds,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Covering)
{
    /// <summary>Neither bound was given: the page's own two weeks.</summary>
    public const string TwoWeeks = "2w";

    /// <summary>Since each ambition started.</summary>
    public const string SinceStart = "start";

    /// <summary>A period named by its two instants.</summary>
    public const string Dates = "dates";
}
