using System.Globalization;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the rows of the ambition report add up to. Pure, like <see cref="AmbitionProgress"/>:
/// the rows are handed in, so it makes no database call.
/// </summary>
public static class AmbitionReport
{
    /// <summary>
    /// The totals over <paramref name="rows"/>, which are in board order. The counts, the period's
    /// deliveries, epics and stories, the open epics, the spend and the unpriced sessions are the
    /// rows' sums. <c>Next</c> is the unfinished ambition with the earliest likely finish, the first
    /// in board order where two tie; a finished ambition is never next. <c>BudgetUsd</c> is the sum of
    /// the budgets there are, and <c>WithoutBudget</c> counts the rows that have none.
    /// </summary>
    public static AmbitionReportTotalsDto Totals(IReadOnlyList<AmbitionReportRowDto> rows)
    {
        var next = rows
            .Where(r => r.FinishedOn is null && r.Progress.Now.Likely is not null)
            .MinBy(r => r.Progress.Now.Likely!.To);

        return new AmbitionReportTotalsDto(
            new AmbitionCapabilityCountsDto(
                rows.Sum(r => r.Capabilities.Total),
                rows.Sum(r => r.Capabilities.Holds),
                rows.Sum(r => r.Capabilities.InFlight),
                rows.Sum(r => r.Capabilities.WaitsOnPerson),
                rows.Sum(r => r.Capabilities.NotStarted)),
            rows.Sum(r => r.Progress.Period.Delivered.Count),
            rows.Sum(r => r.Progress.OpenEpics.Count),
            rows.Sum(r => r.Progress.Period.Epics.Count),
            rows.Sum(r => r.Progress.Period.Stories.Count),
            next is null ? null : new AmbitionReportNextDto(next.Progress.Key, next.Progress.Title, next.Progress.Now.Likely!.To),
            rows.Sum(r => r.Budget.SpentUsd),
            rows.Sum(r => r.Budget.BudgetUsd ?? 0m),
            rows.Count(r => r.Budget.BudgetUsd is null),
            rows.Sum(r => r.Budget.UnpricedSessions));
    }

    /// <summary>
    /// <paramref name="row"/> with no likely range at its start, for a report read since each ambition
    /// started: verdicts recorded before a start can give one there, and a move measured from it would be
    /// a move since before the ambition began. <c>AtStart</c> becomes the figures with nothing recorded
    /// and <c>Moved</c> is measured from those, so it is <c>first</c>, or null where there is no range
    /// now. A row with no range at its start is returned as it is.
    /// </summary>
    public static AmbitionProgressDto WithNoRangeAtStart(AmbitionProgressDto row)
    {
        if (row.AtStart.Likely is null) return row;

        var atStart = AmbitionProgress.At([], row.StartedAt, row.From);

        return row with { AtStart = atStart, Moved = AmbitionProgress.Moved(atStart, row.Now) };
    }

    /// <summary>
    /// The first whole day of a range and its last, on the reader's own days (<paramref name="offsetMinutes"/>
    /// east of UTC). The last is the day <paramref name="to"/> falls on. The first is the day
    /// <paramref name="from"/> falls on where it is within that day's first hour, else the next day: the hour
    /// absorbs a clock change, which would otherwise make the usual two weeks 13 days, since the page cuts
    /// its midnight at the offset of the day it was and sends today's. Where no whole day comes before the
    /// last, the range is the last day alone. Days are counted on the calendar, never as hours over 24.
    /// </summary>
    public static (DateOnly First, DateOnly Last) Days(DateTimeOffset from, DateTimeOffset to, int offsetMinutes)
    {
        var last = AmbitionProgress.DayOf(to, offsetMinutes);
        var local = from.UtcDateTime.AddMinutes(offsetMinutes);
        var first = DateOnly.FromDateTime(local);
        if (local.TimeOfDay > TimeSpan.FromHours(1)) first = first.AddDays(1);

        return (first > last ? last : first, last);
    }

    /// <summary>
    /// The words for the period, from the days in its name (<see cref="Days"/>): <c>since each ambition
    /// started</c> where the range is <c>from=start</c>; otherwise <see cref="WordsForDays"/>.
    /// </summary>
    public static string PeriodWords(bool sinceStart, DateTimeOffset from, DateTimeOffset to, int offsetMinutes)
    {
        if (sinceStart) return "since each ambition started";

        var (first, last) = Days(from, to, offsetMinutes);

        return WordsForDays(first, last);
    }

    /// <summary>
    /// The words for a period from its first day to its last: <c>in this week</c> for seven days, <c>in these
    /// two weeks</c> for fourteen, <c>in these four weeks</c> for twenty-eight, <c>on 29 January</c> for one,
    /// and for any other <c>from 2 to 15 January</c>, <c>from 23 November to 6 December</c>. A year is said on
    /// the first day only where it is not the last day's, as in <c>from 20 December 2026 to 2 January</c>.
    /// The page makes the same words (<c>coveringWords</c> in <c>reportSettings.ts</c>); the schedule's Slack
    /// post uses this one to name its period.
    /// </summary>
    public static string WordsForDays(DateOnly first, DateOnly last)
    {
        var days = last.DayNumber - first.DayNumber + 1;

        switch (days)
        {
            case 1: return $"on {last.ToString("d MMMM", CultureInfo.InvariantCulture)}";
            case 7: return "in this week";
            case 14: return "in these two weeks";
            case 28: return "in these four weeks";
        }

        var start = first.Year != last.Year ? first.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)
            : first.Month != last.Month ? first.ToString("d MMMM", CultureInfo.InvariantCulture)
            : first.Day.ToString(CultureInfo.InvariantCulture);

        return $"from {start} to {last.ToString("d MMMM", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// A period named by its days, as the Covering choice carries it: <c>2 – 15 January</c>, and <c>29 January</c> for
    /// one day. A year follows an end only where it is not <paramref name="today"/>'s, and both ends carry one where
    /// they differ. The page makes the same words (<c>periodName</c> in <c>reportSettings.ts</c>).
    /// </summary>
    public static string PeriodName(DateOnly first, DateOnly last, DateOnly today)
    {
        if (first >= last) return DayWords(last, today);

        if (first.Year != last.Year) return $"{DayWords(first, today)} – {DayWords(last, today)}";

        var start = first.Month == last.Month
            ? first.Day.ToString(CultureInfo.InvariantCulture)
            : first.ToString("d MMMM", CultureInfo.InvariantCulture);

        return $"{start} – {DayWords(last, today)}";
    }

    /// <summary>A day as a figure says it: <c>30 Jan</c>, with the year only where it is not <paramref name="today"/>'s (<c>30 Jan 2027</c>). Twin of <c>shortDay</c> in <c>ambitionReport.ts</c>.</summary>
    public static string ShortDay(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// A range of days saying once what both ends share: <c>30 Jan</c>, <c>25 – 30 Jan</c>, <c>9 Apr – 5 May</c>,
    /// <c>28 Dec – 4 Jan 2027</c>. Twin of <c>rangeWords</c> over <c>shortDay</c> in <c>ambitionForecast.ts</c>.
    /// </summary>
    public static string ShortRange(DateOnly first, DateOnly last, DateOnly today)
    {
        if (first == last) return ShortDay(last, today);

        var sameMonth = first.Year == last.Year && first.Month == last.Month;

        return $"{(sameMonth ? first.Day.ToString(CultureInfo.InvariantCulture) : ShortDay(first, today))} – {ShortDay(last, today)}";
    }

    /// <summary>
    /// Why an ambition's scope moved, from its <paramref name="because"/>: one clause per day and
    /// kind, oldest first and added before removed within a day ("2 capabilities were added on
    /// 8 January"), joined by "and". More than three clauses collapse to the totals over the whole
    /// list, said with <paramref name="period"/> ("9 capabilities were added and 2 were removed in
    /// these two weeks"). Null where there is no change.
    /// </summary>
    /// <param name="because">The row's changes of scope, oldest first.</param>
    /// <param name="period">The words <see cref="PeriodWords"/> gives.</param>
    /// <param name="today">The reader's day at the end of the range, which decides when a year is said.</param>
    public static string? Reason(IReadOnlyList<AmbitionScopeChangeDto> because, string period, DateOnly today)
    {
        var clauses = new List<string>();
        foreach (var change in because)
        {
            if (change.Added > 0) clauses.Add($"{Capabilities(change.Added)} {Was(change.Added)} added on {DayWords(change.Day, today)}");
            if (change.Removed > 0) clauses.Add($"{Capabilities(change.Removed)} {Was(change.Removed)} removed on {DayWords(change.Day, today)}");
        }

        if (clauses.Count == 0) return null;
        if (clauses.Count <= 3) return Join(clauses);

        var added = because.Sum(c => c.Added);
        var removed = because.Sum(c => c.Removed);
        if (removed == 0) return $"{Capabilities(added)} {Was(added)} added {period}";
        if (added == 0) return $"{Capabilities(removed)} {Was(removed)} removed {period}";

        return $"{Capabilities(added)} {Was(added)} added and {removed} {Was(removed)} removed {period}";
    }

    /// <summary>
    /// The summary paragraph in both wordings, built from the rows and the totals and nothing else.
    /// Null where there is no row. A part with nothing to say is left out.
    /// </summary>
    /// <param name="rows">The report's rows, in board order, each with its <c>Reason</c>.</param>
    /// <param name="totals">What <see cref="Totals"/> gives for those rows.</param>
    /// <param name="period">The words <see cref="PeriodWords"/> gives.</param>
    /// <param name="today">The reader's day at the end of the range.</param>
    /// <param name="offsetMinutes">Minutes east of UTC; what makes a date the reader's own.</param>
    public static AmbitionReportSummaryDto? Summary(
        IReadOnlyList<AmbitionReportRowDto> rows, AmbitionReportTotalsDto totals, string period, DateOnly today, int offsetMinutes) =>
        rows.Count == 0
            ? null
            : new AmbitionReportSummaryDto(
                Compose(rows, totals, period, today, offsetMinutes, team: false),
                Compose(rows, totals, period, today, offsetMinutes, team: true));

    /// <summary>
    /// The paragraph's first two sentences, in the wording asked for: how many ambitions are running,
    /// complete and finished, then how many capabilities are delivered (or hold, for the team) and how
    /// many of those in the period. Nothing else of the paragraph. <see cref="Summary"/> goes on from
    /// here, so the two cannot disagree.
    /// </summary>
    /// <param name="rows">The report's rows, in board order.</param>
    /// <param name="totals">What <see cref="Totals"/> gives for those rows.</param>
    /// <param name="period">The words <see cref="PeriodWords"/> gives.</param>
    /// <param name="team">True for the board's own word "hold"; false for "delivered".</param>
    internal static string SummaryOpening(
        IReadOnlyList<AmbitionReportRowDto> rows, AmbitionReportTotalsDto totals, string period, bool team) =>
        string.Join(" ", OpeningSentences(rows, totals, period, team));

    private static List<string> OpeningSentences(
        IReadOnlyList<AmbitionReportRowDto> rows, AmbitionReportTotalsDto totals, string period, bool team)
    {
        var finished = rows.Count(r => r.FinishedOn is not null);
        var complete = rows.Count(r => r.FinishedOn is null && r.Capabilities.Total > 0 && r.Capabilities.Holds == r.Capabilities.Total);
        var running = rows.Count - finished - complete;

        var parts = new List<string>();
        if (running > 0) parts.Add($"{Ambitions(running)} {(running == 1 ? "is" : "are")} running");
        if (complete > 0) parts.Add($"{(parts.Count == 0 ? Ambitions(complete) : complete.ToString(CultureInfo.InvariantCulture))} {(complete == 1 ? "is" : "are")} complete");
        if (finished > 0) parts.Add($"{(parts.Count == 0 ? Ambitions(finished) : finished.ToString(CultureInfo.InvariantCulture))} finished {period}");

        var sentences = new List<string> { Join(parts) + "." };

        var counts = totals.Capabilities;
        if (counts.Total > 0)
        {
            var verb = team ? (counts.Total == 1 ? "holds" : "hold") : (counts.Total == 1 ? "is delivered" : "are delivered");
            var inPeriod = totals.DeliveredInPeriod > 0 ? $", {totals.DeliveredInPeriod} of them {period}" : "";
            sentences.Add($"{counts.Holds} of {Capabilities(counts.Total)} {verb}{inPeriod}.");
        }

        return sentences;
    }

    private static string Compose(
        IReadOnlyList<AmbitionReportRowDto> rows, AmbitionReportTotalsDto totals, string period, DateOnly today, int offsetMinutes, bool team)
    {
        var sentences = OpeningSentences(rows, totals, period, team);

        if (totals.Next is { } next)
        {
            var by = DayWords(AmbitionProgress.DayOf(next.At, offsetMinutes), today);
            sentences.Add($"{Titled(next.Title, next.Key, team)} is likely to finish next, by {by}.");
        }

        foreach (var row in rows)
        {
            if (row.FinishedOn is not null || row.Progress.Moved is not { Kind: "sooner" or "later" } moved) continue;

            var days = Math.Abs(moved.Days);
            var reason = row.Reason is { Length: > 0 } why ? $": {why}" : "";
            sentences.Add($"{Titled(row.Progress.Title, row.Progress.Key, team)} is now likely to finish {days} {(days == 1 ? "day" : "days")} {moved.Kind}{reason}.");
        }

        return string.Join(" ", sentences);
    }

    private static string Titled(string title, string key, bool team) => team ? $"{title} ({key})" : title;

    private static string Ambitions(int n) => n == 1 ? "1 ambition" : $"{n} ambitions";

    private static string Capabilities(int n) => n == 1 ? "1 capability" : $"{n} capabilities";

    private static string Was(int n) => n == 1 ? "was" : "were";

    /// <summary>"A", "A and B", "A, B and C".</summary>
    private static string Join(IReadOnlyList<string> parts) =>
        parts.Count <= 1 ? string.Concat(parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];

    /// <summary>A day, day then month in full, with the year only where it is not <paramref name="today"/>'s.</summary>
    private static string DayWords(DateOnly day, DateOnly today) =>
        day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);
}
