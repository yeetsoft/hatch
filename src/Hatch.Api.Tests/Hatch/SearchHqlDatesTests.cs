using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The five dates of a query, and the route's own parameters.
/// </summary>
/// <remarks>The board is the one <see cref="SearchHqlTests"/> describes.</remarks>
public class SearchHqlDatesTests : SearchHqlTestBase
{
    // ---- The five dates ----

    private static readonly DateTimeOffset LastTick = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero).AddTicks(-1);

    private static string[] Except(params string[] keys) => Everything.Except(keys).Order().ToArray();

    private static string[] Only(params string[] keys) => keys.Order().ToArray();

    private static async Task<string[]> SortedAsync(Harness h, string q) => (await h.KeysAsync(q)).Order().ToArray();

    [Fact]
    public async Task ADay_IsItsWholeSpanInUtc_ForEachOfTheSixComparisons()
    {
        var h = await NewAsync();
        var first = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        // The 1st's first and last tick, the last tick of the 30th, and the 2nd's first.
        await h.StampAsync("AER-4", first);
        await h.StampAsync("AER-1", LastTick);
        await h.StampAsync("AER-3", first.AddTicks(-1));
        await h.StampAsync("AER-2", first.AddDays(1));

        // The rest were made in September.
        var september = new[] { "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };

        Assert.Equal(Only("AER-1", "AER-4"), await SortedAsync(h, "created = 2026-12-01"));
        Assert.Equal(Except("AER-1", "AER-4"), await SortedAsync(h, "created != 2026-12-01"));
        Assert.Equal(Only(["AER-3", .. september]), await SortedAsync(h, "created < 2026-12-01"));
        Assert.Equal(Only(["AER-1", "AER-3", "AER-4", .. september]), await SortedAsync(h, "created <= 2026-12-01"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "created > 2026-12-01"));
        Assert.Equal(Only("AER-1", "AER-2", "AER-4"), await SortedAsync(h, "created >= 2026-12-01"));
    }

    [Fact]
    public async Task AnInstant_IsComparedExactly_ForEachOfTheSixComparisons()
    {
        var h = await NewAsync();
        var noon = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        await h.StampAsync("AER-1", noon);
        await h.StampAsync("AER-2", noon.AddSeconds(1));
        await h.StampAsync("AER-3", noon.AddSeconds(-1));

        // The rest were made in September, before.
        var before = new[] { "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };

        Assert.Equal(Only("AER-1"), await SortedAsync(h, "created = 2026-12-01T12:00:00Z"));
        Assert.Equal(Except("AER-1"), await SortedAsync(h, "created != 2026-12-01T12:00:00Z"));
        Assert.Equal(Only(before), await SortedAsync(h, "created < 2026-12-01T12:00:00Z"));
        Assert.Equal(Only(["AER-1", .. before]), await SortedAsync(h, "created <= 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "created > 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-1", "AER-2"), await SortedAsync(h, "created >= 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "created = '2026-12-01T12:00Z'"));
    }

    [Fact]
    public async Task CreatedFromAndToAsTwoClauses_ListWhatTheRouteBoundsList()
    {
        var h = await NewAsync();

        // Either side of the 16th's last tick and the 15th's first.
        await h.StampAsync("OPS-2", new DateTimeOffset(2026, 9, 17, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("OPS-3", new DateTimeOffset(2026, 9, 17, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("OPS-1", new DateTimeOffset(2026, 9, 15, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));

        var bounds = await h.KeysAsync(null, mode: null, createdFrom: "2026-09-15", createdTo: "2026-09-16");
        var query = await h.KeysAsync("created >= 2026-09-15 and created <= 2026-09-16");

        Assert.NotEmpty(bounds);
        Assert.Equal(bounds, query);
        Assert.Contains("OPS-3", query);
        Assert.DoesNotContain("OPS-2", query);
        Assert.DoesNotContain("OPS-1", query);
    }

    [Fact]
    public async Task ClosedFromAndToAsTwoClauses_ListWhatTheRouteBoundsList()
    {
        var h = await NewAsync();

        // AER-4 closed on the 12th. The 13th's last tick is in; the 14th's first is not; nor is the 11th's last.
        // AER-3 is in with AER-4.
        await h.StampAsync("AER-2", new DateTimeOffset(2026, 9, 13, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 14, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 14, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("AER-5", new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 12, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));

        var bounds = await h.KeysAsync(null, mode: null, closedFrom: "2026-10-12", closedTo: "2026-10-13");
        var query = await h.KeysAsync("closed >= 2026-10-12 and closed <= 2026-10-13");

        Assert.Equal(Only("AER-3", "AER-4"), query.Order());
        Assert.Equal(bounds, query);
    }

    [Fact]
    public async Task AnEmptyDate_MatchesNoComparisonButNotEqual()
    {
        var h = await NewAsync();
        var open = Except("AER-4");

        Assert.Equal(open, await SortedAsync(h, "closed is empty"));
        Assert.Equal(open, await SortedAsync(h, "not (closed >= 2026-09-01)"));
        Assert.Equal(open, await SortedAsync(h, "not closed > 2026-01-01"));
        Assert.Equal(Only("AER-4"), await SortedAsync(h, "closed is not empty"));

        // Every comparison of an open issue is false, so each negation lists it.
        foreach (var op in new[] { "=", "<", "<=", ">", ">=" })
        {
            var yes = await SortedAsync(h, $"closed {op} 2026-10-12");
            var no = await SortedAsync(h, $"not closed {op} 2026-10-12");

            Assert.Empty(yes.Except(["AER-4"]));
            Assert.Empty(yes.Intersect(no));
            Assert.Equal(Everything.Order(), yes.Concat(no).Order());
        }

        Assert.Equal(Except("AER-4"), await SortedAsync(h, "closed != 2026-10-12"));
        Assert.Empty(await h.KeysAsync("closed = 2026-10-12 and closed is empty"));
    }

    [Fact]
    public async Task DueBeforeToday_AndNotClosed_ListsTheOpenIssuesThatAreOverdue()
    {
        var h = await NewAsync();

        // Today is the 7th, by the route's clock.
        await h.StampAsync("AER-1", Day, readyAt: null, dueAt: new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-2", Day.AddDays(1), dueAt: new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", Day.AddDays(2), dueAt: new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-4", Day.AddDays(3), Day.AddDays(30), dueAt: new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-5", Day.AddDays(4), dueAt: new DateTimeOffset(2026, 9, 6, 23, 59, 59, TimeSpan.Zero));

        Assert.Equal(Only("AER-1", "AER-5"), await SortedAsync(h, "due < today and closed is empty"));
        Assert.Equal(Only("AER-1", "AER-4", "AER-5"), await SortedAsync(h, "due < today"));
        Assert.Equal(Only("AER-3"), await SortedAsync(h, "due = today"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "due > today"));
        Assert.Equal(Only("AER-3", "AER-2"), await SortedAsync(h, "due >= today"));
        Assert.Equal(Only("AER-1", "AER-4", "AER-5", "AER-3"), await SortedAsync(h, "due <= today"));
        Assert.Equal(Except("AER-1", "AER-2", "AER-3", "AER-4", "AER-5"), await SortedAsync(h, "due is empty"));
    }

    [Fact]
    public async Task UpdatedAndReady_AreReadAgainstWhatWasStamped()
    {
        var h = await NewAsync();
        await h.StampAsync("AER-1", Day, updatedAt: new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-2", Day.AddDays(1), updatedAt: new DateTimeOffset(2026, 11, 5, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", Day.AddDays(2), readyAt: new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-4", Day.AddDays(3), readyAt: new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(Only("AER-1", "AER-2"), await SortedAsync(h, "updated > 2026-10-01"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "updated = 2026-11-01"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "updated <= 2026-11-01T10:00:00Z and updated > 2026-10-01"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "updated >= 2026-11-02"));

        // Every other issue was last written at the route's own now.
        Assert.Equal(Except("AER-1", "AER-2"), await SortedAsync(h, "updated = today"));

        Assert.Equal(Only("AER-3"), await SortedAsync(h, "ready <= 2026-12-01"));
        Assert.Equal(Only("AER-3", "AER-4"), await SortedAsync(h, "ready >= 2026-12-01"));
        Assert.Equal(Except("AER-3"), await SortedAsync(h, "ready != 2026-12-01"));
        Assert.Equal(Except("AER-3", "AER-4"), await SortedAsync(h, "ready is empty"));
        Assert.Equal(Only("AER-3", "AER-4"), await SortedAsync(h, "ready is not empty"));
    }

    [Fact]
    public async Task CreatedAndUpdated_CanNeverBeEmpty()
    {
        var h = await NewAsync();

        Assert.Empty(await h.KeysAsync("created is empty"));
        Assert.Empty(await h.KeysAsync("updated is empty"));
        Assert.Equal(Everything.Order(), await SortedAsync(h, "created is not empty"));
        Assert.Equal(Everything.Order(), await SortedAsync(h, "updated is not empty"));
    }

    [Theory]
    [InlineData("-12h", 12)]
    [InlineData("-7d", 7 * 24)]
    [InlineData("-2w", 2 * 7 * 24)]
    [InlineData("-2W", 2 * 7 * 24)]
    public async Task ATimeBeforeNow_IsTheInstantThatFarBeforeTheRoutesClock(string ago, int hours)
    {
        var h = await NewAsync();
        var at = Now.AddHours(-hours);

        await h.StampAsync("AER-1", at);
        await h.StampAsync("AER-2", at.AddSeconds(1));
        await h.StampAsync("AER-3", at.AddSeconds(-1));

        Assert.Equal(Only("AER-1"), await SortedAsync(h, $"created = {ago}"));
        Assert.Equal(Only("AER-3"), await SortedAsync(h, $"created < {ago}"));
        Assert.Equal(Only("AER-1", "AER-3"), await SortedAsync(h, $"created <= {ago}"));
        Assert.Equal(Except("AER-1", "AER-3"), await SortedAsync(h, $"created > {ago}"));
        Assert.Equal(Except("AER-3"), await SortedAsync(h, $"created >= {ago}"));
    }

    [Theory]
    [InlineData("today")]
    [InlineData("TODAY")]
    [InlineData("Today")]
    public async Task Today_IsTheWholeCurrentDayInUtc_ByTheRoutesClock(string today)
    {
        var h = await NewAsync();

        await h.StampAsync("OPS-3", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("OPS-2", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero).AddDays(1).AddTicks(-1));
        await h.StampAsync("AER-1", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("AER-2", new DateTimeOffset(2026, 9, 8, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(Only("OPS-3", "OPS-2"), await SortedAsync(h, $"created = {today}"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, $"created < {today}"));
        Assert.Equal(Except("AER-1", "OPS-3", "OPS-2"), await SortedAsync(h, $"created > {today}"));
    }

    [Theory]
    [InlineData("in (2026-09-01)")]
    [InlineData("not in (2026-09-01)")]
    [InlineData("~ 2026")]
    [InlineData("!~ 2026")]
    public async Task ASetOrALikeness_IsRefusedOnADate(string rest)
    {
        var h = await NewAsync();

        foreach (var field in new[] { "created", "updated", "closed", "ready", "due" })
        {
            var sentence = await h.RefusalAsync($"{field} {rest}");

            Assert.StartsWith($"column {field.Length + 2}: {field} does not take ", sentence);
            Assert.Contains("it takes =, !=, <, <=, >, >=, is empty, is not empty", sentence);
        }
    }

    [Theory]
    [InlineData("banana")]
    [InlineData("-7")]
    [InlineData("7d")]
    [InlineData("--7d")]
    [InlineData("-7x")]
    [InlineData("-1.5d")]
    [InlineData("2026-13-45")]
    [InlineData("-99999999999999999999d")]
    [InlineData("-9999999999d")]
    public async Task ANonDate_IsRefusedWithOneSentence_OnEachOfTheFive(string value)
    {
        var h = await NewAsync();

        foreach (var field in new[] { "created", "updated", "closed", "ready", "due" })
        {
            Assert.Equal(
                $"column {field.Length + 4}: \"{value}\" is not a date - give {IssueMoment.Expected}, today, or a time before now (-12h, -7d, -2w)",
                await h.RefusalAsync($"{field} = {value}"));
        }

        Assert.StartsWith("column 7: \"", await h.RefusalAsync($"due < {value}"));
    }

    // ---- The route ----

    [Fact]
    public void TheRoute_StillTakesTheSameParameters_ByPosition()
    {
        var parameters = typeof(SearchController).GetMethod(nameof(SearchController.GetSearch))!.GetParameters();

        // Callers - the old tests among them - pass these by position, so a new one goes last.
        Assert.Equal(
            ["q", "projectId", "type", "statusId", "createdFrom", "createdTo", "closedFrom", "closedTo", "limit", "offset", "ct", "mode"],
            parameters.Select(p => p.Name));
    }
}
