using System.Text.RegularExpressions;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Services.Printing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The progress report as a chat message (HA-2913): every line of it, in both wordings, what gives way
/// when it is too long, and what is left alone. Pure: the read is built by hand, so there is no database
/// and no clock.
/// </summary>
public partial class ReportMessageTests
{
    private const string Url = "https://hatch.example.test/ambitions?view=report&for=client";

    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static readonly ReportMessage.Project Spotlite = new("SPO", "Spotlite");
    private static readonly ReportMessage.Project Alpha = new("ALP", "Alpha");
    private static readonly ReportMessage.Project Beta = new("BET", "Beta");
    private static readonly ReportMessage.Project Gamma = new("GAM", "Gamma");

    private static DateTimeOffset At(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset Start = At(2027, 1, 2, 0);
    private static readonly DateTimeOffset End = new(2027, 1, 15, 23, 59, 59, TimeSpan.Zero);
    private static readonly DateTimeOffset ReadAt = At(2027, 1, 16, 8);

    /// <summary>One ambition. Everything the message reads is a parameter; everything it does not is left at a plain value.</summary>
    private static AmbitionReportRowDto Row(
        string key, string title, int total = 9, int holds = 7, string project = "SPO",
        DateTimeOffset? from = null, DateTimeOffset? to = null, string? reason = null, int? needs = null,
        AmbitionMovedDto? moved = null, string? rowReason = null, DateOnly? finishedOn = null,
        IReadOnlyList<AmbitionLandedEpicDto>? epics = null, IReadOnlyList<AmbitionLandedStoryDto>? stories = null,
        string? note = null)
    {
        var likely = to is { } end ? new AmbitionLikelyDto(from ?? end, end, "both") : null;
        var now = new AmbitionNowDto(total, holds, total - holds, null, 0, likely, reason, needs);
        var progress = new AmbitionProgressDto(
            key, project, title, null, Start, End, now, now, moved, [],
            new AmbitionPeriodDto([], epics ?? [], stories ?? []), [], [], [], [], "", ReadAt,
            note is null ? null : new ProjectNoteDto(note, "Ada", At(2027, 1, 10)));

        return new AmbitionReportRowDto(
            progress, finishedOn, new AmbitionCapabilityCountsDto(total, holds, 0, 0, total - holds),
            new IssueBudgetDto(5000m, 1234.56m, 0, false), "building", rowReason);
    }

    private static AmbitionLandedEpicDto Epic(string key, string title, int day) => new(key, title, At(2027, 1, day), null, [], []);

    private static AmbitionLandedStoryDto Story(string key) => new(key, $"Story {key}", At(2027, 1, 8), "SPO-1", null);

    private static AmbitionReportRead Read(
        IReadOnlyList<AmbitionReportRowDto> rows, int deliveredInPeriod = 0, string covering = AmbitionReportRead.TwoWeeks,
        IReadOnlyList<int>? projectIds = null, DateTimeOffset? start = null, DateTimeOffset? end = null, DateTimeOffset? readAt = null)
    {
        var totals = AmbitionReport.Totals(rows) with { DeliveredInPeriod = deliveredInPeriod };
        var report = new AmbitionReportDto(end ?? End, readAt ?? ReadAt, rows, totals, []);

        return new AmbitionReportRead(report, [], projectIds ?? [1], start ?? Start, end ?? End, covering);
    }

    private static ChatMessageContent Compose(
        AmbitionReportRead read, string writtenFor = "client", string? url = Url, params ReportMessage.Project[] projects) =>
        ReportMessage.Compose(read, projects.Length == 0 ? [Spotlite] : projects, writtenFor, Utc, url);

    // The ticket's own example, with the count it would give.
    private static AmbitionReportRowDto Weave() =>
        Row("SPO-12", "Weave", total: 9, holds: 7, from: At(2027, 1, 25), to: At(2027, 1, 30), moved: new("sooner", -12));

    // ---- Title ----

    [Fact]
    public void TheTitle_NamesTheProject_AndTheDaysOfThePeriod()
    {
        Assert.Equal("Spotlite progress report · 2 – 15 January", Compose(Read([Weave()])).Title);
    }

    [Fact]
    public void SeveralProjects_AreListed_AndNoneChosen_IsEveryProject()
    {
        var read = Read([Weave()], projectIds: [1, 2, 3]);

        Assert.StartsWith("Alpha, Beta and Gamma progress report · ", Compose(read, "client", Url, Alpha, Beta, Gamma).Title);
        Assert.StartsWith("Alpha and Beta progress report · ", Compose(read, "client", Url, Alpha, Beta).Title);

        var unscoped = Read([Weave()], projectIds: []);
        Assert.StartsWith("Every project progress report · ", Compose(unscoped, "client", Url, Alpha, Beta, Gamma).Title);
    }

    [Fact]
    public void WithJustOneProject_ItIsNamed_EvenWhereNoneWasChosen()
    {
        Assert.StartsWith("Alpha progress report · ", Compose(Read([Weave()], projectIds: []), "client", Url, Alpha).Title);
    }

    [Fact]
    public void OneDay_IsThatDayAlone()
    {
        var read = Read([Weave()], start: At(2027, 1, 15, 0), end: new DateTimeOffset(2027, 1, 15, 23, 59, 59, TimeSpan.Zero));

        Assert.Equal("Spotlite progress report · 15 January", Compose(read).Title);
    }

    [Theory]
    // A year follows an end only where it is not this year's (the year of the read).
    [InlineData(2027, 1, 2, 2027, 1, 15, 2027, "2 – 15 January")]
    [InlineData(2027, 1, 20, 2027, 2, 2, 2027, "20 January – 2 February")]
    // Both ends carry one where they differ, unless it is this year's.
    [InlineData(2026, 12, 28, 2027, 1, 4, 2027, "28 December 2026 – 4 January")]
    [InlineData(2026, 12, 28, 2027, 1, 4, 2026, "28 December – 4 January 2027")]
    // A period wholly in another year says it once, on the end.
    [InlineData(2026, 12, 2, 2026, 12, 15, 2027, "2 – 15 December 2026")]
    [InlineData(2026, 11, 30, 2026, 12, 13, 2027, "30 November – 13 December 2026")]
    public void TheYear_FollowsAnEndOnlyWhereItIsNotThisYears(
        int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay, int readYear, string expected)
    {
        var read = Read(
            [Weave()], start: At(fromYear, fromMonth, fromDay, 0), end: new DateTimeOffset(toYear, toMonth, toDay, 23, 59, 59, TimeSpan.Zero),
            readAt: At(readYear, 6, 1));

        Assert.Equal($"Spotlite progress report · {expected}", Compose(read).Title);
    }

    [Fact]
    public void SinceEachAmbitionStarted_IsSaidInThoseWords()
    {
        var read = Read([Weave()], covering: AmbitionReportRead.SinceStart);

        Assert.Equal("Spotlite progress report · since each ambition started", Compose(read).Title);
    }

    [Fact]
    public void TheDays_AreTheZones_NotUtcs()
    {
        // Midnight on the 2nd in a zone ten hours east is 14:00 on the 1st in UTC.
        var zone = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(10), "east", "east");
        var read = Read([Weave()], start: At(2027, 1, 1, 14), end: new DateTimeOffset(2027, 1, 15, 13, 59, 59, TimeSpan.Zero));

        var content = ReportMessage.Compose(read, [Spotlite], "client", zone, Url);

        Assert.Equal("Spotlite progress report · 2 – 15 January", content.Title);
        Assert.Equal(600, ReportMessage.OffsetAt(zone, read.End));
    }

    // ---- Summary ----

    private static List<AmbitionReportRowDto> TwoRunning() =>
    [
        Weave(),
        Row("SPO-13", "The Vault", total: 3, holds: 0, reason: "too-early", needs: 3),
    ];

    [Fact]
    public void TheBody_IsTheParagraphsFirstTwoSentences_ForTheClient()
    {
        var read = Read(TwoRunning(), deliveredInPeriod: 3);

        Assert.Equal("2 ambitions are running. 7 of 12 capabilities are delivered, 3 of them in these two weeks.", Compose(read).Body);
    }

    [Fact]
    public void TheBody_UsesTheBoardsWord_ForTheTeam()
    {
        var read = Read(TwoRunning(), deliveredInPeriod: 3);

        Assert.Equal("2 ambitions are running. 7 of 12 capabilities hold, 3 of them in these two weeks.", Compose(read, "team").Body);
    }

    [Fact]
    public void TheBody_IsExactlyWhatTheSummaryOpensWith_InBothWordings()
    {
        var read = Read(TwoRunning(), deliveredInPeriod: 3);
        var rows = read.Report.Ambitions;
        var summary = AmbitionReport.Summary(rows, read.Report.Totals, "in these two weeks", new DateOnly(2027, 1, 15), 0)!;

        Assert.StartsWith(Compose(read).Body! + " ", summary.Client);
        Assert.StartsWith(Compose(read, "team").Body! + " ", summary.Team);
    }

    [Fact]
    public void AnyWordingButTeam_ReadsAsTheClients()
    {
        var read = Read(TwoRunning(), deliveredInPeriod: 3);

        Assert.Equal(Compose(read).Body, Compose(read, "someone else").Body);
        Assert.Equal(Compose(read).Lines, Compose(read, "").Lines);
    }

    // ---- One line per ambition ----

    [Fact]
    public void AnAmbitionsLine_IsTheBar_TheTitle_TheCount_TheRange_AndHowFarItMoved()
    {
        var content = Compose(Read([Weave()]));

        Assert.Equal("▰▰▰▰▰▰▰▰▱▱ Weave · 7 of 9 · likely 25 – 30 Jan · 12 days sooner", content.Lines[0]);
    }

    [Theory]
    [InlineData(7, 9, 8)] // 7.78
    [InlineData(0, 9, 0)]
    [InlineData(0, 0, 0)] // no capabilities
    [InlineData(9, 9, 10)]
    [InlineData(1, 2, 5)]
    [InlineData(1, 4, 3)] // 2.5, half up
    [InlineData(1, 20, 1)] // 0.5, half up
    [InlineData(1, 3, 3)]
    [InlineData(2, 3, 7)] // 6.67
    [InlineData(1, 100, 1)] // 0.1, but one is delivered
    [InlineData(99, 100, 9)] // 9.9, but not all are
    [InlineData(19, 20, 10 - 1)] // 9.5 rounds to ten; not all are
    public void TheBar_IsTenCharacters_FilledByTheShareDelivered_RoundedHalfUp(int holds, int total, int filled)
    {
        var bar = ReportMessage.Bar(holds, total);

        Assert.Equal(10, bar.Length);
        Assert.Equal(new string('▰', filled) + new string('▱', 10 - filled), bar);
    }

    [Theory]
    [InlineData("sooner", -1, "1 day sooner")]
    [InlineData("sooner", -12, "12 days sooner")]
    [InlineData("later", 10, "10 days later")]
    [InlineData("later", 1, "1 day later")]
    [InlineData("steady", 0, "steady")]
    [InlineData("first", 0, "first forecast")]
    public void HowFarItMoved_IsTheChipsWords_InLowerCase(string kind, int days, string expected)
    {
        var row = Row("SPO-12", "Weave", from: At(2027, 1, 25), to: At(2027, 1, 30), moved: new(kind, days));

        Assert.EndsWith($" · likely 25 – 30 Jan · {expected}", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void NoMove_ReadsAsTheFirstForecast()
    {
        var row = Row("SPO-12", "Weave", from: At(2027, 1, 25), to: At(2027, 1, 30), moved: null);

        Assert.EndsWith(" · first forecast", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void TheReason_FollowsAfterAComma()
    {
        var reason = AmbitionReport.Reason([new(new DateOnly(2027, 1, 8), 2, 0)], "in these two weeks", new DateOnly(2027, 1, 15));
        var row = Row("SPO-14", "Invoices", total: 12, holds: 2, from: At(2027, 3, 1), to: At(2027, 3, 1), moved: new("later", 10), rowReason: reason);

        Assert.Equal(
            "▰▰▱▱▱▱▱▱▱▱ Invoices · 2 of 12 · likely 1 Mar · 10 days later, 2 capabilities were added on 8 January",
            Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void ARange_SaysTheYear_WhereItIsNotThisYears()
    {
        var row = Row("SPO-12", "Weave", from: At(2027, 12, 28), to: At(2028, 1, 4), moved: new("steady", 0));

        Assert.Contains(" · likely 28 Dec 2027 – 4 Jan 2028 · ", Compose(Read([row], readAt: At(2026, 6, 1))).Lines[0]);
        Assert.Contains(" · likely 28 Dec – 4 Jan 2028 · ", Compose(Read([row], readAt: At(2027, 6, 1))).Lines[0]);
    }

    [Fact]
    public void ARangeOnOneDay_IsThatDay()
    {
        var row = Row("SPO-12", "Weave", from: At(2027, 1, 30), to: At(2027, 1, 30), moved: new("steady", 0));

        Assert.Contains(" · likely 30 Jan · ", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void NoRange_SaysItIsTooEarly_AndWhatItNeeds()
    {
        var row = Row("SPO-13", "The Vault", total: 6, holds: 1, reason: "too-early", needs: 3);

        Assert.Equal("▰▰▱▱▱▱▱▱▱▱ The Vault · 1 of 6 · too early to say · needs 3 delivered", Compose(Read([row])).Lines[0]);
        Assert.Equal("▰▰▱▱▱▱▱▱▱▱ The Vault (SPO-13) · 1 of 6 · too early to say · needs 3 to hold", Compose(Read([row]), "team").Lines[0]);
    }

    [Fact]
    public void NoRange_AndNothingNeeded_IsJustTooEarly()
    {
        var row = Row("SPO-13", "The Vault", total: 6, holds: 1, reason: "no-pace");

        Assert.Equal("▰▰▱▱▱▱▱▱▱▱ The Vault · 1 of 6 · too early to say", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void EveryCapabilityIn_IsComplete()
    {
        var row = Row("SPO-15", "Payments", total: 6, holds: 6, reason: "complete");

        Assert.Equal("▰▰▰▰▰▰▰▰▰▰ Payments · 6 of 6 · complete", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void AClosedAmbition_SaysWhenItFinished()
    {
        var row = Row("SPO-16", "Labels", total: 8, holds: 8, reason: "complete", finishedOn: new DateOnly(2027, 1, 12));

        Assert.Equal("▰▰▰▰▰▰▰▰▰▰ Labels · 8 of 8 · finished 12 Jan", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void AnAmbitionFinishedInAnotherYear_SaysIt()
    {
        var row = Row("SPO-16", "Labels", total: 8, holds: 8, finishedOn: new DateOnly(2026, 12, 30));

        Assert.EndsWith(" · finished 30 Dec 2026", Compose(Read([row])).Lines[0]);
    }

    [Fact]
    public void ForTheTeam_TheKeyFollowsTheTitleInBrackets()
    {
        Assert.StartsWith("▰▰▰▰▰▰▰▰▱▱ Weave (SPO-12) · 7 of 9 · ", Compose(Read([Weave()]), "team").Lines[0]);
    }

    [Fact]
    public void TheLines_FollowTheReadsOrder()
    {
        var read = Read([Row("SPO-2", "Second"), Row("SPO-1", "First"), Row("SPO-3", "Third")]);

        Assert.Equal(["Second", "First", "Third"], Compose(read).Lines.Take(3).Select(l => l.Split(' ')[1]));
    }

    // ---- Landed ----

    private static AmbitionReportRowDto WithLanded() => Row(
        "SPO-13", "The Vault", total: 3, holds: 0, reason: "too-early", needs: 3,
        epics: [Epic("SPO-101", "The chat never sees a vault value", 12), Epic("SPO-100", "Older", 5)],
        stories: [Story("SPO-201"), Story("SPO-202")]);

    [Fact]
    public void WhatLanded_IsEpicsNewestFirst_ThenTheCountOfStories()
    {
        var weave = Row("SPO-12", "Weave", epics: [Epic("SPO-90", "Middle one", 8)], stories: [Story("SPO-203")]);
        var content = Compose(Read([weave, WithLanded()]));

        var landed = content.Lines.SkipWhile(l => !l.StartsWith("Landed", StringComparison.Ordinal)).ToList();

        Assert.Equal(
            [
                "Landed in these two weeks",
                "• The chat never sees a vault value (The Vault)",
                "• Middle one (Weave)",
                "• Older (The Vault)",
                "And 3 stories inside them and inside epics still in flight.",
            ],
            landed);
    }

    [Fact]
    public void TwoEpicsClosedTogether_AreOrderedByKey()
    {
        var row = Row("SPO-12", "Weave", epics: [Epic("SPO-9", "B", 8), Epic("SPO-10", "A", 8), Epic("SPO-11", "C", 9)]);

        Assert.Equal(
            ["• C (Weave)", "• A (Weave)", "• B (Weave)"],
            Compose(Read([row])).Lines.Where(l => l.StartsWith("• ", StringComparison.Ordinal)));
    }

    [Fact]
    public void StoriesWithNoEpic_AreSaidOnTheirOwn()
    {
        var row = Row("SPO-12", "Weave", stories: Enumerable.Range(1, 13).Select(n => Story($"SPO-{n}")).ToList());

        var lines = Compose(Read([row])).Lines;

        Assert.Equal(["Landed in these two weeks", "13 stories landed inside epics still in flight."], lines.Skip(1));
    }

    [Fact]
    public void OneStory_AndOneEpic_ReadRight()
    {
        var row = Row("SPO-12", "Weave", epics: [Epic("SPO-9", "Only", 8)], stories: [Story("SPO-1")]);

        Assert.Equal("And 1 story inside them and inside epics still in flight.", Compose(Read([row])).Lines[^1]);

        var alone = Row("SPO-12", "Weave", stories: [Story("SPO-1")]);
        Assert.Equal("1 story landed inside epics still in flight.", Compose(Read([alone])).Lines[^1]);
    }

    [Fact]
    public void EpicsAndNoStories_HaveNoStoryLine()
    {
        var row = Row("SPO-12", "Weave", epics: [Epic("SPO-9", "Only", 8)]);

        var lines = Compose(Read([row])).Lines;

        Assert.Equal("• Only (Weave)", lines[^1]);
        Assert.DoesNotContain(lines, l => l.Contains("stor", StringComparison.Ordinal));
    }

    [Fact]
    public void WithNeitherEpicsNorStories_TheSectionIsAbsent()
    {
        var lines = Compose(Read([Weave()])).Lines;

        Assert.Single(lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("Landed", StringComparison.Ordinal));
    }

    [Fact]
    public void SinceEachAmbitionStarted_TheSectionSaysSo()
    {
        var read = Read([WithLanded()], covering: AmbitionReportRead.SinceStart);

        Assert.Contains("Landed since each ambition started", Compose(read).Lines);
    }

    // ---- Notes ----

    [Fact]
    public void ANote_IsOneLine_FromTheTeam()
    {
        var read = Read([Row("SPO-12", "Weave", note: "Freeze starts on the 20th.")]);

        Assert.Equal("A note from the team: Freeze starts on the 20th.", Compose(read).Lines[^1]);
    }

    [Fact]
    public void SeveralRowsOfOneProject_GiveItsNoteOnce()
    {
        var read = Read([Row("SPO-12", "Weave", note: "Once."), Row("SPO-13", "Vault", note: "Once.")]);

        Assert.Single(Compose(read).Lines, l => l.StartsWith("A note", StringComparison.Ordinal));
    }

    [Fact]
    public void WithSeveralProjects_EachNoteSaysWhichProject_InTheOrderOfTheProjects()
    {
        var read = Read(
            [Row("GAM-1", "Third", project: "GAM", note: "g"), Row("ALP-1", "First", project: "ALP", note: "a"), Row("BET-1", "Second", project: "BET")],
            projectIds: [1, 2, 3]);

        var notes = Compose(read, "client", Url, Alpha, Beta, Gamma).Lines.Where(l => l.StartsWith("A note", StringComparison.Ordinal));

        Assert.Equal(["A note from the team on Alpha: a", "A note from the team on Gamma: g"], notes);
    }

    [Fact]
    public void ABlankNote_IsNoNote()
    {
        Assert.DoesNotContain(Compose(Read([Row("SPO-12", "Weave", note: "  ")])).Lines, l => l.StartsWith("A note", StringComparison.Ordinal));
    }

    // ---- The link and the button ----

    [Fact]
    public void WithAnAddress_ThereIsALink_AndAPrimaryButtonToTheSame()
    {
        var content = Compose(Read([Weave()]));

        Assert.Equal(new ChatLink("Open the report", Url), Assert.Single(content.Links));
        Assert.Equal(new ChatAction("hatch.report.open", "Open the report", Primary: true, Url: Url), Assert.Single(content.Actions!));
    }

    [Fact]
    public void WithNoAddress_ThereIsNeither()
    {
        var content = Compose(Read([Weave()]), "client", null);

        Assert.Empty(content.Links);
        Assert.Null(content.Actions);
    }

    // ---- Nothing to say ----

    [Fact]
    public void WithNoRows_ThereIsATitleAndTheLinkAndNothingElse()
    {
        var content = Compose(Read([]));

        Assert.Equal("Spotlite progress report · 2 – 15 January", content.Title);
        Assert.Null(content.Body);
        Assert.Empty(content.Lines);
        Assert.Single(content.Links);
    }

    // ---- What is not in it ----

    [GeneratedRegex(@"\b[A-Z]{2,}-\d+\b")]
    private static partial Regex AnIssueKey();

    private static AmbitionReportRead Everything() => Read(
        [
            WithLanded(),
            Weave(),
            Row("SPO-16", "Labels", total: 8, holds: 8, finishedOn: new DateOnly(2027, 1, 12), note: "A note."),
            Row("SPO-17", "Odd", total: 4, holds: 1, reason: "too-early", needs: 2),
        ],
        deliveredInPeriod: 5);

    [Fact]
    public void ForTheClient_NoIssueKeyAppearsAnywhere_AndNoMoney()
    {
        var text = SlackChatProvider.Format(Compose(Everything()), int.MaxValue);

        Assert.DoesNotMatch(AnIssueKey(), text);
        Assert.DoesNotContain("$", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1234", text, StringComparison.Ordinal);
        Assert.DoesNotContain("5000", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ForTheTeam_NoMoneyEither()
    {
        var text = SlackChatProvider.Format(Compose(Everything(), "team"), int.MaxValue);

        Assert.DoesNotContain("$", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1234", text, StringComparison.Ordinal);
        Assert.DoesNotContain("5000", text, StringComparison.Ordinal);
        Assert.Contains("Weave (SPO-12)", text, StringComparison.Ordinal);
    }

    // ---- Too long ----

    /// <summary>
    /// <paramref name="ambitions"/> long ambitions, each with <paramref name="epicsOf"/> epics, and the
    /// first one with the stories and the note: more than a block can hold.
    /// </summary>
    private static AmbitionReportRead Huge(int ambitions, Func<int, int> epicsOf, int stories = 13, string? note = "Plain note.")
    {
        var rows = Enumerable.Range(1, ambitions)
            .Select(n => Row(
                $"SPO-{n}", $"Ambition number {n} with a fairly long title", total: 12, holds: n % 12,
                from: At(2027, 1, 25), to: At(2027, 2, 1 + n % 20), moved: new("sooner", -n),
                epics: Enumerable.Range(1, epicsOf(n)).Select(e => Epic($"SPO-{n}{e:00}", $"Epic {e} of ambition {n} that says quite a lot", 1 + (n + e) % 14)).ToList(),
                stories: n == 1 ? Enumerable.Range(1, stories).Select(s => Story($"SPO-9{s}")).ToList() : [],
                note: n == 1 ? note : null))
            .ToList();

        return Read(rows, deliveredInPeriod: 9);
    }

    private static bool IsAmbitionLine(string line) =>
        line.StartsWith("▰", StringComparison.Ordinal) || line.StartsWith("▱", StringComparison.Ordinal);

    [Fact]
    public void FortyAmbitionsAndSixtyEpics_FitTheBound_AndKeepTheFiveThingsThatNeverDrop()
    {
        // 40 ambitions and 60 epics: twenty of the ambitions carry two, and twenty carry one.
        var read = Huge(ambitions: 40, epicsOf: n => n <= 20 ? 2 : 1);
        Assert.Equal(60, read.Report.Ambitions.Sum(r => r.Progress.Period.Epics.Count));

        var content = Compose(read, "team");
        var text = SlackChatProvider.Format(content, int.MaxValue);

        Assert.True(text.Length <= SlackChatProvider.MaxBlockTextLength, $"{text.Length} characters");

        // The title, the summary, the count of stories, the note and the link.
        Assert.StartsWith("*Spotlite progress report · 2 – 15 January*", text);
        Assert.StartsWith("40 ambitions are running. ", content.Body);
        Assert.Contains("And 13 stories inside them and inside epics still in flight.", content.Lines);
        Assert.Contains("A note from the team: Plain note.", content.Lines);
        Assert.Equal(new ChatLink("Open the report", Url), Assert.Single(content.Links));
        Assert.EndsWith("<" + Url + "|Open the report>", text);

        // What gave way says so: every epic line, and then some of the ambitions.
        Assert.DoesNotContain(content.Lines, l => l.StartsWith("• ", StringComparison.Ordinal));
        Assert.Contains("60 epics landed", content.Lines);
        var shown = content.Lines.Count(IsAmbitionLine);
        Assert.InRange(shown, 1, 39);
        Assert.Contains($"and {40 - shown} more ambitions", content.Lines);
    }

    [Fact]
    public void EpicLines_DropFromTheLast_BeforeAnAmbitionLineDoes()
    {
        var read = Huge(ambitions: 6, epicsOf: _ => 10);

        var content = Compose(read);
        var text = SlackChatProvider.Format(content, int.MaxValue);

        Assert.True(text.Length <= SlackChatProvider.MaxBlockTextLength, $"{text.Length} characters");
        Assert.Equal(6, content.Lines.Count(IsAmbitionLine));
        Assert.DoesNotContain(content.Lines, l => l.StartsWith("and ", StringComparison.Ordinal) && l.EndsWith("ambitions", StringComparison.Ordinal));

        var all = read.Report.Ambitions
            .SelectMany(r => r.Progress.Period.Epics.Select(e => (Epic: e, Ambition: r.Progress.Title)))
            .OrderByDescending(x => x.Epic.ClosedAt)
            .ThenBy(x => x.Epic.Key, StringComparer.Ordinal)
            .Select(x => $"• {x.Epic.Title} ({x.Ambition})")
            .ToList();
        var shown = content.Lines.Where(l => l.StartsWith("• ", StringComparison.Ordinal)).ToList();

        // The newest stay, in order, and the rest are counted.
        Assert.InRange(shown.Count, 1, 59);
        Assert.Equal(all.Take(shown.Count), shown);
        Assert.Contains($"and {60 - shown.Count} more epics", content.Lines);

        // One more would not have fitted.
        var one = new ChatMessageContent(
            content.Title, content.Body,
            [.. content.Lines.Where(l => !l.StartsWith("and ", StringComparison.Ordinal)), all[shown.Count], $"and {59 - shown.Count} more epics"],
            content.Links, content.Actions);
        Assert.True(SlackChatProvider.Format(one, int.MaxValue).Length > SlackChatProvider.MaxBlockTextLength);
    }

    [Fact]
    public void AmbitionLines_DropFromTheLast_OnceTheEpicsAreAllGone()
    {
        var read = Huge(ambitions: 40, epicsOf: _ => 0);

        var content = Compose(read);
        var text = SlackChatProvider.Format(content, int.MaxValue);

        Assert.True(text.Length <= SlackChatProvider.MaxBlockTextLength, $"{text.Length} characters");
        var shown = content.Lines.Count(IsAmbitionLine);
        Assert.InRange(shown, 1, 39);
        Assert.Contains($"and {40 - shown} more ambitions", content.Lines);
        // The first ones stay, in order.
        Assert.Contains("Ambition number 1 with", content.Lines[0]);
        Assert.Contains($"Ambition number {shown} with", content.Lines[shown - 1]);
        // Stories with no epic are still counted.
        Assert.Contains("13 stories landed inside epics still in flight.", content.Lines);
    }

    [Fact]
    public void OneAmbitionLeftOut_ReadsRight()
    {
        // Find the size at which exactly one is left out.
        var content = Enumerable.Range(1, 60)
            .Select(n => Compose(Huge(ambitions: n, epicsOf: _ => 0, stories: 0, note: null)))
            .First(c => c.Lines.Any(l => l.StartsWith("and ", StringComparison.Ordinal)));

        Assert.Contains("and 1 more ambition", content.Lines);
    }

    [Fact]
    public void AMessageThatFits_IsNotCut()
    {
        var content = Compose(Everything());

        Assert.DoesNotContain(content.Lines, l => l.StartsWith("and ", StringComparison.Ordinal));
        Assert.Equal(9, content.Lines.Count); // 4 ambitions, the heading, 2 epics, the stories line and the note
    }

    // ---- Slack syntax is the provider's ----

    [Fact]
    public void NothingFromATitleOrANote_IsTouched_ForTheProviderToEscape()
    {
        const string nasty = "<@U1> & <!channel>";
        var row = Row(
            "SPO-12", $"Weave {nasty}", from: At(2027, 1, 25), to: At(2027, 1, 30), moved: new("sooner", -12),
            epics: [Epic("SPO-9", $"Epic {nasty}", 8)], note: $"Note {nasty}");
        var project = new ReportMessage.Project("SPO", $"Spot {nasty}");

        var content = ReportMessage.Compose(Read([row]), [project], "team", Utc, Url);

        Assert.Equal($"Spot {nasty} progress report · 2 – 15 January", content.Title);
        Assert.Contains($"Weave {nasty} (SPO-12)", content.Lines[0], StringComparison.Ordinal);
        Assert.Contains($"• Epic {nasty} (Weave {nasty})", content.Lines);
        Assert.Contains($"A note from the team: Note {nasty}", content.Lines);

        // The provider is what escapes, and it does.
        var text = SlackChatProvider.Format(content, int.MaxValue);
        Assert.DoesNotContain("<@U1>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<!channel>", text, StringComparison.Ordinal);
        Assert.Contains("&lt;@U1&gt; &amp; &lt;!channel&gt;", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoLineHoldsMarkup_OfItsOwn()
    {
        var content = Compose(Everything(), "team");

        foreach (var line in content.Lines.Append(content.Title).Append(content.Body!))
        {
            Assert.DoesNotContain('<', line);
            Assert.DoesNotContain('>', line);
            Assert.DoesNotContain('*', line);
            Assert.DoesNotContain('_', line);
            Assert.DoesNotContain('`', line);
            Assert.DoesNotContain('&', line);
        }
    }

    // ---- The notification text ----

    [Fact]
    public void TheText_HoldsEveryLine_AndEachBarIsFollowedByItsCount()
    {
        var content = Compose(Everything(), "team");

        var text = SlackChatProvider.Format(content);
        var lines = text.Split('\n');

        Assert.Equal(content.Lines.Count + 3, lines.Length); // the title, the body and the link line
        foreach (var line in content.Lines) Assert.Contains(line, text, StringComparison.Ordinal);
        Assert.Contains(content.Body!, text, StringComparison.Ordinal);

        foreach (var line in lines.Where(l => l.StartsWith("▰", StringComparison.Ordinal) || l.StartsWith("▱", StringComparison.Ordinal)))
            Assert.Matches(@"^[▰▱]{10} .+ · \d+ of \d+( · |$)", line);
    }

    [Fact]
    public void TheBlocksSection_HoldsTheSameText_AsTheNotification()
    {
        var content = Compose(Everything());

        Assert.Equal(SlackChatProvider.Format(content), SlackChatProvider.Format(content, SlackChatProvider.MaxBlockTextLength));
    }
}
