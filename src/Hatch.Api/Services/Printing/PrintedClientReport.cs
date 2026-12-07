using Hatch.Contracts;

namespace Hatch.Api.Services.Printing;

/// <summary>
/// What the print view of a list's client report draws from: the C# twin of Peck's own
/// <c>window.__peckReport</c>, read by <c>lib/printedClientReport.ts#readInjected</c>. Spelt the
/// same, so a field renamed there is renamed here. Handed to the page before its own script runs;
/// nobody is signed in behind the render, so <see cref="Report"/> holds nothing that print never
/// draws (<see cref="ListReportDto.LeftOut"/> and the per-person and per-todo time are zeroed).
/// </summary>
/// <param name="ListName">The list's name, as the masthead draws it.</param>
/// <param name="Report">
/// <c>ListReport.ReadAsync</c>'s client read, with <see cref="ListReportDto.Time"/>'s people and
/// todos left empty, its counted seconds zero unless <paramref name="Hours"/>,
/// <see cref="ListReportTotalsDto.MedianSecondsToDone"/> null, and
/// <see cref="ListReportDto.LeftOut"/> always <c>(0, 0)</c>: the print never draws any of them.
/// </param>
/// <param name="Period">The period, as Peck's own <c>Period</c> names it.</param>
/// <param name="ReadAt">The instant the report is read at, ISO 8601: the page's own <c>now</c>.</param>
/// <param name="OwnerName">The reader's own name, so "Also done" groups the same as the page does; null for a key.</param>
/// <param name="Hours">Whether the person chose to include the hours.</param>
public record PrintedClientReport(
    string ListName, ListReportDto Report, PrintedPeriod Period, string ReadAt, string? OwnerName, bool Hours);

/// <summary>The period a report covers, as Peck's own <c>Period</c> (<c>lib/reportPeriod.ts</c>) names it.</summary>
/// <param name="Kind"><c>week</c>, <c>month</c> or <c>range</c>.</param>
/// <param name="First">The period's first day, <c>yyyy-MM-dd</c>.</param>
/// <param name="Last">The period's last day, <c>yyyy-MM-dd</c>; the same as <paramref name="First"/> for one day.</param>
public record PrintedPeriod(string Kind, string First, string Last);
