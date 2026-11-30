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
}
