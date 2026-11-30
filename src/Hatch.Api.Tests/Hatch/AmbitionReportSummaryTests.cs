using System.Globalization;
using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The report's summary paragraph and each row's reason (HA-2888): every sentence, every part left out,
/// one and many, both wordings, and the words for the period. All of it is pure: the rows are built by
/// hand, so there is no database and no clock.
/// </summary>
public class AmbitionReportSummaryTests
{
    private const string TwoWeeks = "in these two weeks";

    private static readonly DateOnly Today = new(2027, 1, 14);

    private static DateTimeOffset At(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private static AmbitionReportRowDto Row(
        string key, string title, int total = 3, int holds = 1, DateOnly? finishedOn = null,
        DateTimeOffset? likelyTo = null, AmbitionMovedDto? moved = null, string? reason = null)
    {
        var likely = likelyTo is { } to ? new AmbitionLikelyDto(to, to, "both") : null;
        var now = new AmbitionNowDto(total, holds, total - holds, null, 0, likely, likely is null ? "no-pace" : null, null);
        var progress = new AmbitionProgressDto(
            key, key[..key.IndexOf('-')], title, null, At(2026, 12, 31), At(2027, 1, 14), now, now, moved, [],
            new AmbitionPeriodDto([], [], []), [], [], [], [], "", At(2027, 1, 14));

        return new AmbitionReportRowDto(
            progress, finishedOn, new AmbitionCapabilityCountsDto(total, holds, 0, 0, total - holds),
            new IssueBudgetDto(null, 0m, 0, false), "building", reason);
    }

    // ---- No range at the start, under "since each ambition started" (HA-2890) ----

    [Fact]
    public void ARangeAtStart_IsDropped_AndTheMoveBecomesTheFirstForecast()
    {
        var row = Row("AER-12", "Stock counts", total: 9, holds: 3, likelyTo: At(2027, 1, 30), moved: new("later", 10)).Progress;

        var read = AmbitionReport.WithNoRangeAtStart(row);

        Assert.Null(read.AtStart.Likely);
        Assert.Equal((0, 0), (read.AtStart.Scope, read.AtStart.Delivered));
        Assert.Equal(new AmbitionMovedDto("first", 0), read.Moved);
        Assert.Equal(row.Now, read.Now);
    }

    [Fact]
    public void ARangeAtStart_IsDropped_AndThereIsNoMove_WhereThereIsNoRangeNow()
    {
        var then = Row("AER-12", "Stock counts", likelyTo: At(2027, 1, 30)).Progress;
        var row = Row("AER-12", "Stock counts").Progress with { AtStart = then.Now };

        var read = AmbitionReport.WithNoRangeAtStart(row);

        Assert.Null(read.AtStart.Likely);
        Assert.Null(read.Moved);
    }

    [Fact]
    public void ARowWithNoRangeAtStart_IsReturnedAsItIs()
    {
        var row = Row("AER-12", "Stock counts").Progress;

        Assert.Same(row, AmbitionReport.WithNoRangeAtStart(row));
    }

    private static AmbitionReportSummaryDto Summary(
        IReadOnlyList<AmbitionReportRowDto> rows, int deliveredInPeriod = 0, string period = TwoWeeks, DateOnly? today = null, int offset = 0)
    {
        var totals = AmbitionReport.Totals(rows) with { DeliveredInPeriod = deliveredInPeriod };

        return AmbitionReport.Summary(rows, totals, period, today ?? Today, offset)!;
    }

    // ---- The paragraph, whole ----

    private static List<AmbitionReportRowDto> TheTicketsRows() =>
    [
        Row("AER-12", "Stock counts are never a day old", total: 14, holds: 3, likelyTo: At(2027, 1, 30)),
        Row("AER-13", "Returns are handled without an email", total: 12, holds: 2, likelyTo: At(2027, 2, 20), moved: new("sooner", -12)),
        Row(
            "AER-14", "Invoices go out the day an order ships", total: 12, holds: 2, likelyTo: At(2027, 3, 1), moved: new("later", 10),
            reason: AmbitionReport.Reason([new(new DateOnly(2027, 1, 8), 2, 0)], TwoWeeks, Today)),
        Row("AER-15", "Payments reconcile on their own", total: 6, holds: 6),
        Row("AER-16", "Labels print at the dock", total: 8, holds: 8, finishedOn: new DateOnly(2027, 1, 6)),
    ];

    [Fact]
    public void ForTheClient_TheParagraph_ReadsAsTheTicketSaysIt()
    {
        var summary = Summary(TheTicketsRows(), deliveredInPeriod: 11);

        Assert.Equal(
            "3 ambitions are running, 1 is complete and 1 finished in these two weeks. "
            + "21 of 52 capabilities are delivered, 11 of them in these two weeks. "
            + "Stock counts are never a day old is likely to finish next, by 30 January. "
            + "Returns are handled without an email is now likely to finish 12 days sooner. "
            + "Invoices go out the day an order ships is now likely to finish 10 days later: 2 capabilities were added on 8 January.",
            summary.Client);
    }

    [Fact]
    public void ForTheTeam_TheParagraph_UsesTheBoardsWords_AndTheKeyAfterEachTitle()
    {
        var summary = Summary(TheTicketsRows(), deliveredInPeriod: 11);

        Assert.Equal(
            "3 ambitions are running, 1 is complete and 1 finished in these two weeks. "
            + "21 of 52 capabilities hold, 11 of them in these two weeks. "
            + "Stock counts are never a day old (AER-12) is likely to finish next, by 30 January. "
            + "Returns are handled without an email (AER-13) is now likely to finish 12 days sooner. "
            + "Invoices go out the day an order ships (AER-14) is now likely to finish 10 days later: 2 capabilities were added on 8 January.",
            summary.Team);
    }

    [Fact]
    public void NoRows_GiveNoSummary()
    {
        var rows = new List<AmbitionReportRowDto>();

        Assert.Null(AmbitionReport.Summary(rows, AmbitionReport.Totals(rows), TwoWeeks, Today, 0));
    }

    // ---- The first sentence ----

    [Fact]
    public void TheThreeCounts_AddUpToTheRows()
    {
        var rows = TheTicketsRows();
        rows.Add(Row("AER-17", "No capability yet", total: 0, holds: 0));

        // A row with no capabilities is running, as its stage says: not complete, not finished.
        Assert.StartsWith("4 ambitions are running, 1 is complete and 1 finished in these two weeks.", Summary(rows).Client);
    }

    [Fact]
    public void AnAmbitionWithNoCapabilities_IsRunning_NotComplete()
    {
        var summary = Summary([Row("AER-1", "Empty", total: 0, holds: 0)]);

        Assert.Equal("1 ambition is running.", summary.Client);
    }

    [Fact]
    public void AnAmbitionWhoseEveryCapabilityHolds_IsComplete_AndAFinishedOneIsNeverCounted_AsComplete()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-1", "Done in the column", total: 2, holds: 2),
            Row("AER-2", "Closed", total: 2, holds: 2, finishedOn: new DateOnly(2027, 1, 5)),
        };

        Assert.StartsWith("1 ambition is complete and 1 finished in these two weeks.", Summary(rows).Client);
    }

    [Theory]
    [InlineData(1, "1 ambition is running.")]
    [InlineData(2, "2 ambitions are running.")]
    public void OneAndMany_ForRunning(int running, string sentence)
    {
        var rows = Enumerable.Range(1, running).Select(n => Row($"AER-{n}", $"Ambition {n}", total: 0, holds: 0)).ToList();

        Assert.Equal(sentence, Summary(rows).Client);
    }

    [Fact]
    public void WithNothingRunning_TheFirstPartCarriesTheWordAmbition()
    {
        var onlyComplete = Summary([Row("AER-1", "A", total: 1, holds: 1), Row("AER-2", "B", total: 1, holds: 1)]);
        var onlyFinished = Summary([Row("AER-1", "A", total: 1, holds: 1, finishedOn: new DateOnly(2027, 1, 5))]);
        var finishedFirst = Summary([
            Row("AER-1", "A", total: 1, holds: 1, finishedOn: new DateOnly(2027, 1, 5)),
            Row("AER-2", "B", total: 1, holds: 1, finishedOn: new DateOnly(2027, 1, 6)),
            Row("AER-3", "C", total: 1, holds: 1)]);

        Assert.StartsWith("2 ambitions are complete.", onlyComplete.Client);
        Assert.StartsWith("1 ambition finished in these two weeks.", onlyFinished.Client);
        Assert.StartsWith("1 ambition is complete and 2 finished in these two weeks.", finishedFirst.Client);
    }

    [Fact]
    public void NoComplete_NoSuchPart()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-1", "A"),
            Row("AER-2", "B", total: 1, holds: 1, finishedOn: new DateOnly(2027, 1, 5)),
        };

        Assert.StartsWith("1 ambition is running and 1 finished in these two weeks.", Summary(rows).Client);
    }

    [Fact]
    public void NoFinished_NoSuchPart()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A"), Row("AER-2", "B", total: 1, holds: 1) };

        Assert.StartsWith("1 ambition is running and 1 is complete. ", Summary(rows).Client);
    }

    [Fact]
    public void TheFinishedPart_FollowsThePeriodWords()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A"), Row("AER-2", "B", total: 1, holds: 1, finishedOn: new DateOnly(2027, 1, 5)) };

        Assert.StartsWith("1 ambition is running and 1 finished since each ambition started.", Summary(rows, period: "since each ambition started").Client);
        Assert.StartsWith("1 ambition is running and 1 finished from 2 to 11 January.", Summary(rows, period: "from 2 to 11 January").Client);
    }

    // ---- The capability sentence ----

    [Fact]
    public void NoneDeliveredInThePeriod_LeavesOutOfThem()
    {
        var summary = Summary([Row("AER-1", "A", total: 10, holds: 4)], deliveredInPeriod: 0);

        Assert.Equal("1 ambition is running. 4 of 10 capabilities are delivered.", summary.Client);
        Assert.Equal("1 ambition is running. 4 of 10 capabilities hold.", summary.Team);
    }

    [Fact]
    public void OneCapability_ReadsInTheSingular_InBothWordings()
    {
        var summary = Summary([Row("AER-1", "A", total: 1, holds: 1)], deliveredInPeriod: 1);

        Assert.Equal("1 ambition is complete. 1 of 1 capability is delivered, 1 of them in these two weeks.", summary.Client);
        Assert.Equal("1 ambition is complete. 1 of 1 capability holds, 1 of them in these two weeks.", summary.Team);
    }

    [Fact]
    public void NoCapabilitiesAtAll_LeavesOutTheSentence()
    {
        var summary = Summary([Row("AER-1", "A", total: 0, holds: 0), Row("AER-2", "B", total: 0, holds: 0)]);

        Assert.Equal("2 ambitions are running.", summary.Client);
        Assert.Equal("2 ambitions are running.", summary.Team);
    }

    [Fact]
    public void ThePeriodWords_FollowTheRange_InTheCapabilitySentence()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", total: 10, holds: 4) };

        Assert.Contains("3 of them in these four weeks.", Summary(rows, 3, "in these four weeks").Client);
        Assert.Contains("3 of them from 2 to 11 January.", Summary(rows, 3, "from 2 to 11 January").Client);
        Assert.Contains("3 of them since each ambition started.", Summary(rows, 3, "since each ambition started").Client);
    }

    // ---- Which finishes next ----

    [Fact]
    public void NoRange_LeavesOutTheNextSentence()
    {
        var summary = Summary([Row("AER-1", "A", total: 10, holds: 4)]);

        Assert.DoesNotContain("finish next", summary.Client);
        Assert.DoesNotContain("finish next", summary.Team);
    }

    [Fact]
    public void AFinishedAmbition_IsNeverNext()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-1", "Closed", total: 2, holds: 2, finishedOn: new DateOnly(2027, 1, 5), likelyTo: At(2027, 1, 20)),
        };

        Assert.DoesNotContain("finish next", Summary(rows).Client);
    }

    [Fact]
    public void TheNextDate_IsTheReadersOwnDay()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", likelyTo: At(2027, 1, 30, hour: 23)) };

        Assert.Contains("by 30 January.", Summary(rows, offset: 0).Client);
        Assert.Contains("by 31 January.", Summary(rows, offset: 120).Client);
        Assert.Contains("by 30 January.", Summary(rows, offset: -300).Client);
    }

    [Fact]
    public void TheYear_IsSaidOnlyWhereItIsNotThisYears()
    {
        var next = new List<AmbitionReportRowDto> { Row("AER-1", "A", likelyTo: At(2028, 2, 3)) };
        var same = new List<AmbitionReportRowDto> { Row("AER-1", "A", likelyTo: At(2027, 12, 31)) };

        Assert.Contains("by 3 February 2028.", Summary(next).Client);
        Assert.Contains("by 31 December.", Summary(same).Client);
    }

    [Fact]
    public void TheDayAreReadInEnglish_WhateverTheServersCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", likelyTo: At(2027, 1, 30)) };

            Assert.Contains("by 30 January.", Summary(rows).Client);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // ---- Moves ----

    [Fact]
    public void OnlySoonerAndLater_GetAMoveSentence()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-1", "First forecast", moved: new("first", 0)),
            Row("AER-2", "Holding", moved: new("steady", 2)),
            Row("AER-3", "No range", moved: null),
            Row("AER-4", "Closed", total: 2, holds: 2, finishedOn: new DateOnly(2027, 1, 5), moved: new("later", 20)),
        };

        var summary = Summary(rows);

        Assert.DoesNotContain("is now likely", summary.Client);
        Assert.DoesNotContain("is now likely", summary.Team);
    }

    [Fact]
    public void OneDay_ReadsInTheSingular()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", moved: new("later", 1)) };

        Assert.Contains("A is now likely to finish 1 day later.", Summary(rows).Client);
    }

    [Fact]
    public void AMoveWithNoReason_HasNoColon()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", moved: new("sooner", -5)) };

        Assert.Contains("A is now likely to finish 5 days sooner.", Summary(rows).Client);
        Assert.Contains("A (AER-1) is now likely to finish 5 days sooner.", Summary(rows).Team);
    }

    [Fact]
    public void Moves_AreInBoardOrder()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-2", "Second", moved: new("later", 4)),
            Row("AER-1", "First", moved: new("sooner", -9)),
        };

        var text = Summary(rows).Client;

        Assert.True(text.IndexOf("Second is now", StringComparison.Ordinal) < text.IndexOf("First is now", StringComparison.Ordinal));
    }

    // ---- The reason ----

    [Fact]
    public void NoChangeOfScope_GivesNoReason() =>
        Assert.Null(AmbitionReport.Reason([], TwoWeeks, Today));

    [Fact]
    public void Reason_Added_AndRemoved_OneAndMany()
    {
        Assert.Equal("2 capabilities were added on 8 January", AmbitionReport.Reason([new(new DateOnly(2027, 1, 8), 2, 0)], TwoWeeks, Today));
        Assert.Equal("1 capability was added on 8 January", AmbitionReport.Reason([new(new DateOnly(2027, 1, 8), 1, 0)], TwoWeeks, Today));
        Assert.Equal("1 capability was removed on 3 January", AmbitionReport.Reason([new(new DateOnly(2027, 1, 3), 0, 1)], TwoWeeks, Today));
        Assert.Equal("3 capabilities were removed on 3 January", AmbitionReport.Reason([new(new DateOnly(2027, 1, 3), 0, 3)], TwoWeeks, Today));
    }

    [Fact]
    public void Reason_BothOnOneDay_IsAddedThenRemoved()
    {
        Assert.Equal(
            "2 capabilities were added on 8 January and 1 capability was removed on 8 January",
            AmbitionReport.Reason([new(new DateOnly(2027, 1, 8), 2, 1)], TwoWeeks, Today));
    }

    [Fact]
    public void Reason_SeveralDays_AreJoinedByAnd_OldestFirst()
    {
        var two = AmbitionReport.Reason([new(new DateOnly(2027, 1, 3), 0, 1), new(new DateOnly(2027, 1, 8), 2, 0)], TwoWeeks, Today);
        var three = AmbitionReport.Reason(
            [new(new DateOnly(2027, 1, 3), 0, 1), new(new DateOnly(2027, 1, 8), 2, 0), new(new DateOnly(2027, 1, 10), 1, 0)], TwoWeeks, Today);

        Assert.Equal("1 capability was removed on 3 January and 2 capabilities were added on 8 January", two);
        Assert.Equal(
            "1 capability was removed on 3 January, 2 capabilities were added on 8 January and 1 capability was added on 10 January", three);
    }

    [Fact]
    public void Reason_MoreThanThreeClauses_CollapseToTheTotals()
    {
        var days = new List<AmbitionScopeChangeDto>
        {
            new(new DateOnly(2027, 1, 2), 4, 0), new(new DateOnly(2027, 1, 4), 3, 1), new(new DateOnly(2027, 1, 9), 2, 1),
        };

        Assert.Equal("9 capabilities were added and 2 were removed in these two weeks", AmbitionReport.Reason(days, TwoWeeks, Today));
        Assert.Equal("9 capabilities were added and 2 were removed in these four weeks", AmbitionReport.Reason(days, "in these four weeks", Today));
    }

    [Fact]
    public void Reason_Collapsed_LeavesOutAKindWithNone_AndReadsOneAndMany()
    {
        var added = new List<AmbitionScopeChangeDto>
        {
            new(new DateOnly(2027, 1, 2), 1, 0), new(new DateOnly(2027, 1, 3), 2, 0), new(new DateOnly(2027, 1, 4), 1, 0), new(new DateOnly(2027, 1, 5), 3, 0),
        };
        var removed = new List<AmbitionScopeChangeDto>
        {
            new(new DateOnly(2027, 1, 2), 0, 1), new(new DateOnly(2027, 1, 3), 0, 1), new(new DateOnly(2027, 1, 4), 0, 1), new(new DateOnly(2027, 1, 5), 0, 1),
        };
        var oneRemoved = new List<AmbitionScopeChangeDto>
        {
            new(new DateOnly(2027, 1, 2), 1, 0), new(new DateOnly(2027, 1, 3), 1, 0), new(new DateOnly(2027, 1, 4), 1, 0), new(new DateOnly(2027, 1, 5), 0, 1),
        };

        Assert.Equal("7 capabilities were added from 2 to 11 January", AmbitionReport.Reason(added, "from 2 to 11 January", Today));
        Assert.Equal("4 capabilities were removed from 2 to 11 January", AmbitionReport.Reason(removed, "from 2 to 11 January", Today));
        Assert.Equal("3 capabilities were added and 1 was removed from 2 to 11 January", AmbitionReport.Reason(oneRemoved, "from 2 to 11 January", Today));
    }

    [Fact]
    public void Reason_Collapsed_SaysSinceEachAmbitionStarted_UnderFromStart()
    {
        var days = Enumerable.Range(1, 4).Select(n => new AmbitionScopeChangeDto(new DateOnly(2027, 1, n), 1, 0)).ToList();

        Assert.Equal("4 capabilities were added since each ambition started", AmbitionReport.Reason(days, "since each ambition started", Today));
    }

    [Fact]
    public void Reason_SaysTheYear_OnlyWhereItIsNotThisYears()
    {
        Assert.Equal("2 capabilities were added on 8 December 2026", AmbitionReport.Reason([new(new DateOnly(2026, 12, 8), 2, 0)], "since each ambition started", Today));
    }

    [Fact]
    public void TheReason_IsTheSamePhrase_ForBothReaders()
    {
        var rows = new List<AmbitionReportRowDto> { Row("AER-1", "A", moved: new("later", 6), reason: "1 capability was removed on 3 January") };
        var summary = Summary(rows);

        Assert.Contains("6 days later: 1 capability was removed on 3 January.", summary.Client);
        Assert.Contains("6 days later: 1 capability was removed on 3 January.", summary.Team);
    }

    // ---- The period words ----

    // From the days in the period's name: its first whole day to the day it ends in, on the reader's own days.

    [Theory]
    // Midnight to 09:00 two weeks on: the first whole day is the one the start falls on, or the next.
    [InlineData("2027-01-02T00:00:00Z", "2027-01-15T09:00:00Z", "in these two weeks")]
    [InlineData("2027-01-01T09:00:00Z", "2027-01-15T09:00:00Z", "in these two weeks")]
    [InlineData("2026-12-18T09:00:00Z", "2027-01-01T09:00:00Z", "in these two weeks")]
    // The first hour of a day counts as the start of it; a second past it does not.
    [InlineData("2027-01-02T00:59:59Z", "2027-01-15T09:00:00Z", "in these two weeks")]
    [InlineData("2027-01-02T01:00:00Z", "2027-01-15T09:00:00Z", "in these two weeks")]
    [InlineData("2027-01-02T01:00:01Z", "2027-01-15T09:00:00Z", "from 3 to 15 January")]
    // One, seven, twenty-eight, and any other.
    [InlineData("2027-01-29T09:00:00Z", "2027-01-29T17:00:00Z", "on 29 January")]
    [InlineData("2027-01-28T09:00:00Z", "2027-01-29T09:00:00Z", "on 29 January")]
    [InlineData("2027-01-07T09:00:00Z", "2027-01-14T09:00:00Z", "in this week")]
    [InlineData("2027-01-01T09:00:00Z", "2027-01-29T09:00:00Z", "in these four weeks")]
    [InlineData("2027-01-01T09:00:00Z", "2027-01-11T09:00:00Z", "from 2 to 11 January")]
    [InlineData("2027-01-01T09:00:00Z", "2027-01-31T09:00:00Z", "from 2 to 31 January")]
    // Over a month end and a year end.
    [InlineData("2026-11-23T09:00:00Z", "2026-12-07T09:00:00Z", "in these two weeks")]
    [InlineData("2026-11-23T09:00:00Z", "2026-12-08T09:00:00Z", "from 24 November to 8 December")]
    [InlineData("2026-12-19T09:00:00Z", "2027-01-05T09:00:00Z", "from 20 December 2026 to 5 January")]
    [InlineData("2026-12-19T09:00:00Z", "2027-01-02T09:00:00Z", "in these two weeks")]
    public void ThePeriodWords_FollowTheDaysInTheRangesName(string from, string to, string words)
    {
        Assert.Equal(words, AmbitionReport.PeriodWords(false, DateTimeOffset.Parse(from), DateTimeOffset.Parse(to), 0));
    }

    [Fact]
    public void ThePeriodWords_FollowTheReadersOwnDays()
    {
        var from = DateTimeOffset.Parse("2027-01-01T22:00:00Z");
        var to = DateTimeOffset.Parse("2027-01-15T09:00:00Z");

        // 22:00 UTC on the 1st is 09:00 on the 2nd at +11 hours, so the first whole day is the 3rd.
        Assert.Equal("from 3 to 15 January", AmbitionReport.PeriodWords(false, from, to, 660));
        Assert.Equal("in these two weeks", AmbitionReport.PeriodWords(false, from, to, 0));
        Assert.Equal((new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 15)), AmbitionReport.Days(from, to, 660));
    }

    [Fact]
    public void ThePeriodWords_ForAClockChange_StayTheSame()
    {
        var to = At(2027, 3, 29, 10);

        // The page cuts from at local midnight and sends today's offset, so an hour can be lost or gained.
        Assert.Equal("in these two weeks", AmbitionReport.PeriodWords(false, At(2027, 3, 15, 23), to, 0));
        Assert.Equal("in these two weeks", AmbitionReport.PeriodWords(false, At(2027, 3, 16, 1), to, 0));
        Assert.Equal("in these four weeks", AmbitionReport.PeriodWords(false, At(2027, 3, 2, 1), to, 0));
        Assert.Equal("in these four weeks", AmbitionReport.PeriodWords(false, At(2027, 3, 1, 23), to, 0));
    }

    [Fact]
    public void TheDays_ForTheUsualTwoWeeks_AreFourteenWhateverTheHour()
    {
        for (var hour = 0; hour <= 1; hour++)
        {
            var (first, last) = AmbitionReport.Days(At(2027, 1, 16, hour), At(2027, 1, 29, 15), 0);

            Assert.Equal(14, last.DayNumber - first.DayNumber + 1);
        }
    }

    [Fact]
    public void FromStart_SaysSinceEachAmbitionStarted_WhateverTheRange()
    {
        var to = At(2027, 1, 14);

        Assert.Equal("since each ambition started", AmbitionReport.PeriodWords(true, to.AddDays(-14), to, 0));
        Assert.Equal("since each ambition started", AmbitionReport.PeriodWords(true, to, to, 0));
    }

    // ---- The opening, on its own (HA-2913) ----

    private static string Opening(IReadOnlyList<AmbitionReportRowDto> rows, int deliveredInPeriod, bool team, string period = TwoWeeks)
    {
        var totals = AmbitionReport.Totals(rows) with { DeliveredInPeriod = deliveredInPeriod };

        return AmbitionReport.SummaryOpening(rows, totals, period, team);
    }

    [Fact]
    public void TheOpening_IsTheFirstTwoSentences_OfTheParagraph_InBothWordings()
    {
        var rows = TheTicketsRows();
        var summary = Summary(rows, deliveredInPeriod: 11);

        Assert.Equal(
            "3 ambitions are running, 1 is complete and 1 finished in these two weeks. "
            + "21 of 52 capabilities are delivered, 11 of them in these two weeks.",
            Opening(rows, 11, team: false));
        Assert.Equal(
            "3 ambitions are running, 1 is complete and 1 finished in these two weeks. "
            + "21 of 52 capabilities hold, 11 of them in these two weeks.",
            Opening(rows, 11, team: true));

        // The paragraph is built from the same two sentences, so the wire answer is what it was.
        Assert.StartsWith(Opening(rows, 11, team: false) + " ", summary.Client);
        Assert.StartsWith(Opening(rows, 11, team: true) + " ", summary.Team);
    }

    [Fact]
    public void TheOpening_LeavesOutWhatHasNothingToSay()
    {
        // No delivery in the period: no "of them" part. No capabilities: no second sentence.
        var one = new List<AmbitionReportRowDto> { Row("AER-12", "Stock counts", total: 1, holds: 0) };
        var none = new List<AmbitionReportRowDto> { Row("AER-12", "Stock counts", total: 0, holds: 0) };

        Assert.Equal("1 ambition is running. 0 of 1 capability is delivered.", Opening(one, 0, team: false));
        Assert.Equal("1 ambition is running. 0 of 1 capability holds.", Opening(one, 0, team: true));
        Assert.Equal("1 ambition is running.", Opening(none, 0, team: false));
    }

    [Fact]
    public void TheOpening_SaysThePeriodItWasGiven()
    {
        var rows = new List<AmbitionReportRowDto>
        {
            Row("AER-12", "Stock counts", total: 4, holds: 4, finishedOn: new DateOnly(2027, 1, 6)),
        };

        Assert.Equal(
            "1 ambition finished since each ambition started. 4 of 4 capabilities are delivered, 2 of them since each ambition started.",
            Opening(rows, 2, team: false, period: "since each ambition started"));
    }

    // ---- Days as a figure says them (HA-2913) ----

    [Theory]
    [InlineData(2027, 1, 30, 2027, "30 Jan")]
    [InlineData(2027, 1, 5, 2027, "5 Jan")]
    [InlineData(2028, 1, 30, 2027, "30 Jan 2028")]
    [InlineData(2026, 12, 31, 2027, "31 Dec 2026")]
    public void AShortDay_SaysItsYearOnlyWhereItIsNotThisYears(int year, int month, int day, int thisYear, string expected)
    {
        Assert.Equal(expected, AmbitionReport.ShortDay(new DateOnly(year, month, day), new DateOnly(thisYear, 6, 1)));
    }

    [Theory]
    [InlineData("2027-01-30", "2027-01-30", 2027, "30 Jan")]
    [InlineData("2027-01-25", "2027-01-30", 2027, "25 – 30 Jan")]
    [InlineData("2027-04-09", "2027-05-05", 2027, "9 Apr – 5 May")]
    [InlineData("2026-12-28", "2027-01-04", 2026, "28 Dec – 4 Jan 2027")]
    [InlineData("2026-12-28", "2027-01-04", 2027, "28 Dec 2026 – 4 Jan")]
    [InlineData("2027-12-28", "2028-01-04", 2026, "28 Dec 2027 – 4 Jan 2028")]
    [InlineData("2028-01-25", "2028-01-30", 2027, "25 – 30 Jan 2028")]
    // Same month in another year is not the same month.
    [InlineData("2026-01-25", "2027-01-30", 2027, "25 Jan 2026 – 30 Jan")]
    public void AShortRange_SaysOnceWhatBothEndsShare(string first, string last, int thisYear, string expected)
    {
        Assert.Equal(expected, AmbitionReport.ShortRange(DateOnly.Parse(first), DateOnly.Parse(last), new DateOnly(thisYear, 6, 1)));
    }

    [Theory]
    [InlineData("2027-01-02", "2027-01-15", 2027, "2 – 15 January")]
    [InlineData("2027-01-29", "2027-01-29", 2027, "29 January")]
    [InlineData("2027-01-20", "2027-02-02", 2027, "20 January – 2 February")]
    [InlineData("2026-12-28", "2027-01-04", 2027, "28 December 2026 – 4 January")]
    [InlineData("2026-12-28", "2027-01-04", 2026, "28 December – 4 January 2027")]
    [InlineData("2026-12-02", "2026-12-15", 2027, "2 – 15 December 2026")]
    [InlineData("2026-11-30", "2026-12-13", 2027, "30 November – 13 December 2026")]
    [InlineData("2026-12-15", "2026-12-15", 2027, "15 December 2026")]
    public void APeriodsName_FollowsAnEndOnlyWhereTheYearIsNotThisYears(string first, string last, int thisYear, string expected)
    {
        Assert.Equal(expected, AmbitionReport.PeriodName(DateOnly.Parse(first), DateOnly.Parse(last), new DateOnly(thisYear, 6, 1)));
    }
}
