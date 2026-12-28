using System.Text.Json;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The readiness page as a chat message (HA-3841): every line of it in both wordings, narrowing, the link,
/// and what gives way when it is too long. Pure: the read is built by hand or read from
/// <c>readinessWords.fixture.json</c>, which the page's own tests read too, so the words cannot drift
/// apart. There is no database and no clock.
/// </summary>
public class ReadinessMessageTests
{
    private const string Url = "https://hatch.example.test/readiness?scope=HA";

    /// <summary>One indent: four no-break spaces.</summary>
    private const string One = "\u00A0\u00A0\u00A0\u00A0";

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 42, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Since = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    private static TimeZoneInfo Zone(int minutes) =>
        TimeZoneInfo.CreateCustomTimeZone("fixture", TimeSpan.FromMinutes(minutes), "fixture", "fixture");

    private static ReadinessDto Read(IReadOnlyList<ReadinessAreaDto> areas, DateTimeOffset? now = null, DateTimeOffset? since = null) =>
        new(now ?? Now, since ?? Since, "given", [], [], [new ReadinessProjectDto(1, "HA", "Hatch", areas)]);

    private static ChatMessageContent Compose(IReadOnlyList<ReadinessAreaDto> areas, string writtenFor = "team", string? url = Url, int offset = 0) =>
        ReadinessMessage.Compose(Read(areas), writtenFor, Zone(offset), url);

    private static ChatMessageContent Compose(ReadinessWordsFixture f, ReadinessWordsFixture.Case c, string writtenFor) =>
        ReadinessMessage.Compose(
            Read(c.Areas, f.Now, c.Since ?? f.Since), writtenFor, Zone(f.OffsetMinutes), "https://hatch.example.test/readiness");

    private static int Length(ChatMessageContent content) => SlackChatProvider.Format(content, int.MaxValue).Length;

    // ---- areas built by hand --------------------------------------------------------------------------------

    private static ReadinessCapabilityDto Cap(
        long id, string name, string stage = "not_started", string? ambition = null, params string[] servedBy) =>
        new(id, name, "", "", 5, "does_not_hold", stage, false, null, null, ambition, null, servedBy.Select(k => new ReadinessServedByDto(k, "")).ToList());

    private static ReadinessGapDto Gap(ReadinessCapabilityDto cap, bool covered) =>
        new(cap.Id, cap.ShortName, cap.Level, cap.State, cap.Stage, covered);

    private static ReadinessGoalDto Goal(int level, params ReadinessGapDto[] gap) =>
        new(level, $"Level {level}", null, false, false, false, gap);

    private static ReadinessAreaDto Area(
        long id, string name, int? level = 5, long? parent = null, ReadinessGoalDto? goal = null,
        IReadOnlyList<ReadinessCapabilityDto>? caps = null, ReadinessStopDto? stops = null,
        int? then = null, DateTimeOffset? movedAt = null) =>
        new(id, 1, parent, name, null, level, level is null ? null : $"Level {level}", level is null ? null : "Beta",
            stops, caps ?? [], then ?? level, movedAt, goal);

    [Fact]
    public void ADraft_IsSaidInTheTeamsPost_AndNeverNamedInTheClients()
    {
        var cap = Cap(3, "Reconciliation") with { Level = 9, State = "not_checked", Draft = true };
        var stops = new ReadinessStopDto(9, "Level 9", [new ReadinessBlockerDto(3, "Reconciliation", "not_checked", Draft: true)]);
        ReadinessAreaDto[] areas = [Area(1, "Billing", level: 4, caps: [cap], stops: stops)];

        var team = Compose(areas, "team");
        var client = Compose(areas, "client");

        Assert.Contains(team.Lines, line => line.EndsWith("To TRL 9: Reconciliation is a draft.", StringComparison.Ordinal));
        var said = string.Join('\n', [client.Title, client.Body, .. client.Lines]);
        Assert.DoesNotContain("draft", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Reconciliation", said);
    }

    [Fact]
    public void AStopAfterAGap_NamesTheLevelItStopsAt_AsGiven()
    {
        var draft = Cap(3, "Reconciliation") with { Level = 9, State = "not_checked" };
        var area = Area(1, "Billing", 4, caps: [draft], stops: new ReadinessStopDto(9, "Level 9", [new ReadinessBlockerDto(3, "Reconciliation", "not_checked")]));

        Assert.Contains(One + "To TRL 9: Reconciliation has not been checked.", Compose([area]).Lines!);
    }

    // ---- a project with a ladder ----------------------------------------------------------------------------

    private static ChatMessageContent Laddered(string writtenFor)
    {
        var cap = Cap(7, "Retries");
        var areas = new[]
        {
            Area(1, "Posts", 3, goal: new ReadinessGoalDto(5, "Featured", null, false, false, false, [Gap(cap, covered: false)]),
                    caps: [cap], stops: new ReadinessStopDto(4, "Listed", [new ReadinessBlockerDto(7, "Retries", "not_checked")]))
                with { LevelName = "Shipped", StageName = "Ideas" },
            Area(2, "Feed", 4, then: 3, movedAt: Now.AddDays(-2)) with { LevelName = "Listed", StageName = "Prototype" },
            Area(3, "Search", 3, goal: new ReadinessGoalDto(5, "Featured", null, false, false, true, [])) with { LevelName = "Shipped" },
            Area(4, "Tags", 3, goal: new ReadinessGoalDto(5, "Featured", null, false, false, false, []),
                    caps: [cap]) with { LevelName = "Shipped" },
        };
        var read = Read(areas);

        return ReadinessMessage.Compose(
            read with { Projects = [read.Projects[0] with { Ladder = new ReadinessLadderDto(1, [], []) }] }, writtenFor, Zone(0), Url);
    }

    [Theory]
    [InlineData("team")]
    [InlineData("client")]
    public void ALadderedProject_SaysLevelWhereOthersSayTrl_AndNamesEachRowsLevel(string writtenFor)
    {
        var content = Laddered(writtenFor);
        var lines = content.Lines!;

        Assert.StartsWith("4 areas on the 1 to 9 scale · median Level 3 · 3 goals · 1 moved up since ", content.Body);
        Assert.Contains("▰▰▰▱▱▱▱▱▱ Posts · Level 3 Shipped · Ideas · goal 5", lines);
        Assert.Contains("▰▰▰▰▱▱▱▱▱ Feed · Level 4 Listed · Prototype · ▲ from 3", lines);
        // With no stage name sent, the house stage stands.
        Assert.Contains("▰▰▰▱▱▱▱▱▱ Search · Level 3 Shipped · Beta · goal 5", lines);
        Assert.Contains("Posts to Level 5: 1 capability in the gap, 0 with work behind them", lines);
        Assert.Contains("Search to Level 5: Nothing is written at Level 5 or above. A goal cannot be met until something is.", lines);
        Assert.Contains("Tags to Level 5: No capability between Level 3 and 5 is waiting to hold.", lines);
        Assert.Contains("Feed rose from 3 to 4 on 20 Dec", lines);
        Assert.DoesNotContain("TRL", content.Body + string.Join("\n", lines));
        // Level names go on the rows alone.
        Assert.DoesNotContain(lines, l => l.Contains("Featured", StringComparison.Ordinal));

        if (writtenFor == "team")
        {
            Assert.Contains(One + "To Level 4: Retries has not been checked.", lines);
            Assert.Contains(One + "Nothing is written yet.", lines);
        }
    }

    [Fact]
    public void ALadderedSentence_SaysLevelAboveWhatIsWritten()
    {
        var read = Read([Area(1, "Posts", 3, caps: [Cap(7, "Retries")])]);
        var content = ReadinessMessage.Compose(
            read with { Projects = [read.Projects[0] with { Ladder = new ReadinessLadderDto(1, [], []) }] }, "team", Zone(0), Url);

        Assert.Contains(One + "Nothing is written above Level 3.", content.Lines!);
    }

    // ---- the words, read from the file the page's tests read ------------------------------------------------

    public static TheoryData<string, string> Wordings() => new() { { "team", "team" }, { "client", "client" } };

    [Theory]
    [MemberData(nameof(Wordings))]
    public void TheLead_IsTheLeadLineWithoutTheReadWords(string writtenFor, string _)
    {
        var f = ReadinessWordsFixture.Load();

        foreach (var c in f.Cases)
        {
            var content = Compose(f, c, writtenFor);

            Assert.Equal(c.Lead.Count == 0 ? null : string.Join(" · ", c.Lead), content.Body);
        }
    }

    [Fact]
    public void TheTeamsSentences_AreUnderTheirAreas_IndentedMoreThanThem_AndTheClientHasNone()
    {
        var f = ReadinessWordsFixture.Load();

        foreach (var c in f.Cases)
        {
            var team = Compose(f, c, "team").Lines;
            var client = Compose(f, c, "client").Lines;

            // Every area's line is the one that starts with its bar; its sentence, where it has one, follows it.
            var lines = c.Areas.Select(a => (Area: a, Indent: a.ParentId is null ? "" : One)).ToList();
            var at = 0;
            foreach (var (area, indent) in lines)
            {
                Assert.StartsWith(indent + (area.Level is null ? area.Name : ReadinessMessage.Bar(area.Level.Value) + " " + area.Name), team[at]);
                at++;

                if (c.Sentences[area.Id] is { } sentence)
                {
                    Assert.Equal(indent + One + sentence, team[at]);
                    at++;
                }
                else
                {
                    Assert.Null(area.Level);
                }
            }

            foreach (var sentence in c.Sentences.Values.OfType<string>())
                Assert.DoesNotContain(client, line => line.Contains(sentence));
        }
    }

    [Fact]
    public void AGoalsDayAndStandingAreOnTheAreasLine_AsThePageSaysThem()
    {
        var f = ReadinessWordsFixture.Load();

        foreach (var c in f.Cases)
        {
            foreach (var wording in new[] { "team", "client" })
            {
                var lines = Compose(f, c, wording).Lines;

                foreach (var area in c.Areas.Where(a => a.Goal is not null))
                {
                    var line = lines.Single(l => l.Contains(" " + area.Name + " · TRL "));
                    var goal = area.Goal!;

                    var expected = $" · goal {goal.Level}" + (c.GoalDays.TryGetValue(area.Id, out var day) ? $" by {day}" : "")
                        + (c.StateWords[area.Id] is { } words ? $" · {words}" : "");

                    Assert.Contains(expected, line);
                    Assert.False(c.GoalDays.ContainsKey(area.Id) != (goal.By is not null));
                }
            }
        }
    }

    [Fact]
    public void AGoalLine_SaysTheGapsAndTheUnwrittenInThePagesWords()
    {
        var f = ReadinessWordsFixture.Load();

        foreach (var c in f.Cases)
        {
            var lines = Compose(f, c, "client").Lines;

            foreach (var area in c.Areas.Where(a => a.Goal is { Met: false, Gap.Count: 0 }))
            {
                var goal = area.Goal!;
                var expected = goal.NothingWritten ? c.NothingWritten[area.Id] : c.GapSentences[area.Id];
                var named = area.ParentId is { } p ? $"{c.Areas.Single(a => a.Id == p).Name} › {area.Name}" : area.Name;

                Assert.Contains($"{named} to TRL {goal.Level}: {expected}", lines);
            }
        }
    }

    [Fact]
    public void WhatMoved_IsTheMovedLines_AfterTheHeadAndInTheOrderGiven()
    {
        var f = ReadinessWordsFixture.Load();

        foreach (var c in f.Cases.Where(c => c.Moved.Count > 0))
        {
            var lines = Compose(f, c, "team").Lines;
            var head = lines.ToList().FindIndex(l => l.StartsWith("Moved since ", StringComparison.Ordinal));

            Assert.Equal(c.Moved, lines.Skip(head + 1));
        }
    }

    // ---- every line of one message --------------------------------------------------------------------------

    private static ReadinessWordsFixture.Case Everything() => ReadinessWordsFixture.Load().Cases[0];

    [Fact]
    public void TheTeamsMessage_IsEveryLineOfIt()
    {
        var f = ReadinessWordsFixture.Load();
        var content = Compose(f, Everything(), "team");

        Assert.Equal("Hatch readiness · 22 December", content.Title);
        Assert.Equal(
            "10 areas on the 1 to 9 TRL scale · median TRL 5.5 · 6 goals, 1 past its date · 3 moved up and 1 fell since 7 Dec", content.Body);
        Assert.Equal(
            [
                "Alerts",
                One + "▰▰▰▰▱▱▱▱▱ Email alerts · TRL 4 · Prototype · ▲ from 3",
                One + One + "To TRL 5: Rate limits stopped holding on 5 Sept; Digest mail waits on a person.",
                "▰▰▰▰▰▰▰▱▱ Partner API · TRL 7 · Live · goal 8 by 15 Jan · ▲ from 5",
                One + "To TRL 8: Webhooks is planned, and 3 more. On the board as AER-160.",
                "▰▰▰▰▰▰▱▱▱ Billing · TRL 6 · Beta · goal 7 by 5 Sept · past its date · ▼ from 8",
                One + "To TRL 7: Invoices could not be told; Refunds is a draft.",
                "▰▰▰▰▰▰▰▰▰ Stations · TRL 9 · Live · goal 9 by 1 Dec · met",
                One + "Nothing is left to prove.",
                "▰▰▰▱▱▱▱▱▱ Forecast model · TRL 3 · Concept · goal 5",
                One + "Nothing is written above TRL 3.",
                "▱▱▱▱▱▱▱▱▱ Archive · TRL 0 · Concept · goal 9 by 3 Feb",
                One + "Nothing is written yet.",
                "▰▰▰▰▰▱▱▱▱ Reports · TRL 5 · Prototype · goal 6",
                One + "To TRL 6: Exports does not hold yet.",
                "▰▰▰▰▰▰▱▱▱ Search · TRL 6 · Beta",
                One + "To TRL 7: Indexing is in review; Ranking does not hold yet.",
                "▰▰▱▱▱▱▱▱▱ Mobile · TRL 2 · Concept · ▲ from 1",
                One + "To TRL 3: Offline mode is being built; Push alerts waits on a person.",
                "▰▰▰▰▰▰▰▰▱ Docs · TRL 8 · Live",
                One + "To TRL 9: Runbooks does not hold yet.",
                "Partner API to TRL 8: 4 capabilities in the gap, 3 with work behind them (AER-160, AER-171, AER-172, AER-161)",
                "Billing to TRL 7: 2 capabilities in the gap, 0 with work behind them",
                "Stations to TRL 9: met",
                "Forecast model to TRL 5: Nothing is written at TRL 5 or above. A goal cannot be met until something is.",
                "Archive to TRL 9: Nothing is written at TRL 9. A goal cannot be met until something is.",
                "Reports to TRL 6: No capability between TRL 5 and 6 is waiting to hold.",
                "Moved since 7 December",
                "Alerts › Email alerts rose from 3 to 4 on 10 Dec",
                "Partner API rose from 5 to 7 on 20 Dec",
                "Billing fell from 8 to 6 on 18 Dec",
                "Mobile rose from 1 to 2 on 21 Dec",
            ],
            content.Lines);
    }

    [Fact]
    public void TheClientsMessage_HasNoSentences_AndNoKeys()
    {
        var f = ReadinessWordsFixture.Load();
        var content = Compose(f, Everything(), "client");

        Assert.Equal(
            [
                "Alerts",
                One + "▰▰▰▰▱▱▱▱▱ Email alerts · TRL 4 · Prototype · ▲ from 3",
                "▰▰▰▰▰▰▰▱▱ Partner API · TRL 7 · Live · goal 8 by 15 Jan · ▲ from 5",
                "▰▰▰▰▰▰▱▱▱ Billing · TRL 6 · Beta · goal 7 by 5 Sept · past its date · ▼ from 8",
                "▰▰▰▰▰▰▰▰▰ Stations · TRL 9 · Live · goal 9 by 1 Dec · met",
                "▰▰▰▱▱▱▱▱▱ Forecast model · TRL 3 · Concept · goal 5",
                "▱▱▱▱▱▱▱▱▱ Archive · TRL 0 · Concept · goal 9 by 3 Feb",
                "▰▰▰▰▰▱▱▱▱ Reports · TRL 5 · Prototype · goal 6",
                "▰▰▰▰▰▰▱▱▱ Search · TRL 6 · Beta",
                "▰▰▱▱▱▱▱▱▱ Mobile · TRL 2 · Concept · ▲ from 1",
                "▰▰▰▰▰▰▰▰▱ Docs · TRL 8 · Live",
                "Partner API to TRL 8: 4 capabilities in the gap, 3 with work behind them",
                "Billing to TRL 7: 2 capabilities in the gap, 0 with work behind them",
                "Stations to TRL 9: met",
                "Forecast model to TRL 5: Nothing is written at TRL 5 or above. A goal cannot be met until something is.",
                "Archive to TRL 9: Nothing is written at TRL 9. A goal cannot be met until something is.",
                "Reports to TRL 6: No capability between TRL 5 and 6 is waiting to hold.",
                "Moved since 7 December",
                "Alerts › Email alerts rose from 3 to 4 on 10 Dec",
                "Partner API rose from 5 to 7 on 20 Dec",
                "Billing fell from 8 to 6 on 18 Dec",
                "Mobile rose from 1 to 2 on 21 Dec",
            ],
            content.Lines);

        Assert.DoesNotContain("AER-", string.Join('\n', [content.Title, content.Body, .. content.Lines]));
    }

    [Fact]
    public void ANothingMoved_IsOneLine_AndAHeadingAloneHasNoLead()
    {
        var f = ReadinessWordsFixture.Load();
        var content = Compose(f, f.Cases[2], "team");

        Assert.Null(content.Body);
        Assert.Equal(["Platform", One + "Edge", "No area moved since 7 December"], content.Lines);
    }

    [Fact]
    public void ASeptemberGoalDay_IsSept_AndASeptemberMoveIsSep()
    {
        var f = ReadinessWordsFixture.Load();
        var content = Compose(f, f.Cases[1], "client");

        Assert.Contains("goal 5 by 5 Sept · past its date", content.Lines[0]);
        Assert.Equal("Ingest rose from 2 to 3 on 5 Sep", content.Lines[^1]);
        Assert.EndsWith("since 30 Aug", content.Body);
    }

    // ---- the day, the year and the offset -------------------------------------------------------------------

    [Fact]
    public void TheDays_AreTheReadersOwn_FromTheOneOffset()
    {
        // 20:30 UTC on the 22nd is the 23rd ten hours east, so the title and the move say so.
        var late = new DateTimeOffset(2026, 12, 22, 20, 30, 0, TimeSpan.Zero);
        var moved = Area(1, "Billing", 6, then: 8, movedAt: new DateTimeOffset(2026, 12, 22, 15, 0, 0, TimeSpan.Zero));

        var content = ReadinessMessage.Compose(Read([moved], late, Since), "client", Zone(600), Url);

        Assert.Equal("Hatch readiness · 23 December", content.Title);
        Assert.Equal("Billing fell from 8 to 6 on 23 Dec", content.Lines[^1]);

        content = ReadinessMessage.Compose(Read([moved], late, Since), "client", Zone(0), Url);

        Assert.Equal("Hatch readiness · 22 December", content.Title);
        Assert.Equal("Billing fell from 8 to 6 on 22 Dec", content.Lines[^1]);
    }

    [Fact]
    public void TheYear_IsSaidOnlyWhereItIsNotTheReadsOwn()
    {
        var moved = Area(1, "Billing", 6, then: 8, movedAt: new DateTimeOffset(2025, 12, 30, 12, 0, 0, TimeSpan.Zero));

        var content = ReadinessMessage.Compose(
            Read([moved], Now, new DateTimeOffset(2025, 12, 15, 0, 0, 0, TimeSpan.Zero)), "client", Zone(0), Url);

        Assert.EndsWith("since 15 Dec 2025", content.Body);
        Assert.Equal(["▰▰▰▰▰▰▱▱▱ Billing · TRL 6 · Beta · ▼ from 8", "Moved since 15 December 2025", "Billing fell from 8 to 6 on 30 Dec 2025"], content.Lines);
    }

    // ---- narrowing ------------------------------------------------------------------------------------------

    [Fact]
    public void Narrow_DropsAnAreaAndEveryAreaUnderIt_AndKeepsAHeadingLeftEmpty()
    {
        var project = new ReadinessProjectDto(1, "HA", "Hatch", [
            Area(1, "Alerts", null), Area(2, "Email", parent: 1), Area(3, "Chat", parent: 1), Area(4, "Billing"), Area(5, "Search", 3)]);

        Assert.Equal([1L, 2, 3, 5], ReadinessMessage.Narrow(project, [4]).Areas.Select(a => a.Id));
        Assert.Equal([1L, 4, 5], ReadinessMessage.Narrow(project, [2, 3]).Areas.Select(a => a.Id));
        Assert.Equal([4L, 5], ReadinessMessage.Narrow(project, [1]).Areas.Select(a => a.Id));
        Assert.Equal([1L], ReadinessMessage.Narrow(project, [2, 3, 4, 5]).Areas.Select(a => a.Id));
        Assert.Same(project, ReadinessMessage.Narrow(project, []));
        Assert.Equal(5, ReadinessMessage.Narrow(project, [99]).Areas.Count);
    }

    [Fact]
    public void HasSomething_IsAnyAreaWithALevel()
    {
        Assert.True(ReadinessMessage.HasSomething(new ReadinessProjectDto(1, "HA", "Hatch", [Area(1, "Alerts", null), Area(2, "Email", 0, parent: 1)])));
        Assert.False(ReadinessMessage.HasSomething(new ReadinessProjectDto(1, "HA", "Hatch", [Area(1, "Alerts", null)])));
        Assert.False(ReadinessMessage.HasSomething(new ReadinessProjectDto(1, "HA", "Hatch", [])));
    }

    [Fact]
    public void ARead_OfNotOneProject_IsRefused()
    {
        var none = new ReadinessDto(Now, Since, "given", [], [], []);

        Assert.Throws<ArgumentException>(() => ReadinessMessage.Compose(none, "team", Zone(0), Url));
    }

    // ---- the link -------------------------------------------------------------------------------------------

    [Fact]
    public void TheLink_IsALinkAndAPrimaryButton_Or_WithNoAddress_Neither()
    {
        var with = Compose([Area(1, "Billing")]);

        Assert.Equal([new ChatLink("Open Readiness", Url)], with.Links);
        Assert.Equal([new ChatAction("hatch.readiness.open", "Open Readiness", Primary: true, Url: Url)], with.Actions);

        var without = Compose([Area(1, "Billing")], url: null);

        Assert.Empty(without.Links);
        Assert.Null(without.Actions);
    }

    // ---- a goal's line --------------------------------------------------------------------------------------

    [Fact]
    public void AGoalsLine_SaysOneCapabilityInTheSingular_AndWhatHasWorkBehindIt()
    {
        var one = Cap(1, "Webhooks", "building", "AER-1", "AER-2");
        var two = Cap(2, "Retries");
        var area = Area(1, "Partner API", 5, goal: Goal(6, Gap(one, true)), caps: [one, two]);
        var several = Area(2, "Billing", 5, goal: Goal(6, Gap(one, true), Gap(two, false)), caps: [one, two]);

        Assert.Equal(
            ["Partner API to TRL 6: 1 capability in the gap, 1 with work behind it (AER-1, AER-2)", "Billing to TRL 6: 2 capabilities in the gap, 1 with work behind it (AER-1, AER-2)"],
            Compose([area, several]).Lines.Where(l => l.Contains(" to TRL ")));
    }

    [Fact]
    public void TheKeysBehindAGoal_AreEachOnce_ServedByOnlyPastNotStarted_AndCountedPastSix()
    {
        var driven = Cap(1, "A", "not_started", "AER-1", "AER-90");
        var served = Cap(2, "B", "planned", "AER-2", "AER-3", "AER-4");
        var more = Cap(3, "C", "in_review", "AER-1", "AER-5", "AER-6", "AER-7", "AER-8");
        var loose = Cap(4, "D", "building", null);
        var uncovered = Cap(5, "E", "building", "AER-99", "AER-98");
        var caps = new[] { driven, served, more, loose, uncovered };

        var area = Area(1, "Partner API", 5, goal: Goal(6, Gap(driven, true), Gap(served, true), Gap(more, true), Gap(loose, true), Gap(uncovered, false)), caps: caps);

        Assert.Equal(
            "Partner API to TRL 6: 5 capabilities in the gap, 4 with work behind them (AER-1, AER-2, AER-3, AER-4, AER-5, AER-6, … and 2 more)",
            Compose([area]).Lines.Single(l => l.Contains(" to TRL ")));

        // A goal's gap row with no capability on the area is left out rather than guessed at.
        var orphan = Area(1, "Partner API", 5, goal: Goal(6, Gap(driven, true)), caps: []);

        Assert.Equal("Partner API to TRL 6: 1 capability in the gap, 1 with work behind it", Compose([orphan]).Lines.Single(l => l.Contains(" to TRL ")));
    }

    [Fact]
    public void ANoGapGoal_ThatIsMet_SaysMet_AndNinesGoalHasNoOrAbove()
    {
        var met = Area(1, "Stations", 9, goal: Goal(9) with { Met = true });
        var unwritten = Area(2, "Archive", 0, goal: Goal(9) with { NothingWritten = true });

        var lines = Compose([met, unwritten], "client").Lines;

        Assert.Contains("Stations to TRL 9: met", lines);
        Assert.Contains("Archive to TRL 9: Nothing is written at TRL 9. A goal cannot be met until something is.", lines);
    }

    [Fact]
    public void AGoalWithNoDay_SaysNoBy_AndAChildsGoalIsNamedWithItsParent()
    {
        var parent = Area(1, "Alerts", null);
        var child = Area(2, "Email", 4, parent: 1, goal: Goal(6));

        var lines = Compose([parent, child], "client").Lines;

        Assert.Equal(One + "▰▰▰▰▱▱▱▱▱ Email · TRL 4 · Beta · goal 6", lines[1]);
        Assert.Contains("Alerts › Email to TRL 6: No capability between TRL 4 and 6 is waiting to hold.", lines);
    }

    [Fact]
    public void ATopOfTheScaleBar_IsFull_AndALevelNothingIsEmpty()
    {
        Assert.Equal("▰▰▰▰▰▰▰▰▰", ReadinessMessage.Bar(9));
        Assert.Equal("▱▱▱▱▱▱▱▱▱", ReadinessMessage.Bar(0));
        Assert.Equal("▰▰▰▱▱▱▱▱▱", ReadinessMessage.Bar(3));
    }

    [Theory]
    [InlineData(1, "Jan")]
    [InlineData(8, "Aug")]
    [InlineData(9, "Sept")]
    [InlineData(10, "Oct")]
    [InlineData(12, "Dec")]
    public void ThePagesDay_WritesSeptemberAsSept_AndTheRestInThree(int month, string word)
    {
        Assert.Equal($"5 {word}", ReadinessMessage.PageDay(new DateOnly(2026, month, 5)));
    }

    // ---- too long -------------------------------------------------------------------------------------------

    private static ReadinessAreaDto Lengthy(int id, bool goal, bool moved, bool sentence, long? parent = null)
    {
        var blocker = Cap(id, $"A capability of a fair length number {id}", "planned");

        return Area(
            id, $"An area with a fairly long name number {id}", 5, parent,
            goal ? Goal(8, Gap(blocker, true)) : null,
            [blocker],
            sentence ? new ReadinessStopDto(6, "Level 6", [new ReadinessBlockerDto(blocker.Id, blocker.ShortName, "does_not_hold")]) : null,
            moved ? 3 : 5, moved ? Now.AddDays(-2) : null);
    }

    [Fact]
    public void WhatFits_IsLeftWhole()
    {
        var content = Compose(Enumerable.Range(1, 5).Select(i => Lengthy(i, true, true, true)).ToList());

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.Equal(5, content.Lines.Count(l => l.Contains("To TRL 6:")));
        Assert.DoesNotContain(content.Lines, l => l.StartsWith("and ", StringComparison.Ordinal));
    }

    [Fact]
    public void FirstTheTeamsSentencesGiveWay_FromTheLast_AndEveryAreaStays()
    {
        var areas = Enumerable.Range(1, 22).Select(i => Lengthy(i, false, false, true)).ToList();

        Assert.True(Length(Compose(areas, "client")) <= SlackChatProvider.MaxBlockTextLength);

        var content = Compose(areas);
        var sentences = content.Lines.Count(l => l.Contains("To TRL 6:"));

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.Equal(22, content.Lines.Count(l => l.Contains(" TRL 5 ")));
        Assert.InRange(sentences, 1, 21);

        // The sentences kept are the first ones, each right under its own area; the rest of the areas follow bare.
        for (var i = 0; i < 22; i++)
        {
            var at = i < sentences ? i * 2 : sentences + i;

            Assert.Contains($"area with a fairly long name number {i + 1} ", content.Lines[at]);
            if (i < sentences) Assert.Contains("To TRL 6:", content.Lines[at + 1]);
        }
    }

    [Fact]
    public void ThenTheAreaLinesGiveWay_AndSayHowManyAreLeft_NeverLeavingAHeadingLast()
    {
        var areas = new List<ReadinessAreaDto>();
        for (var i = 0; i < 12; i++)
        {
            areas.Add(Area(i * 10, $"Heading number {i}", null));
            for (var j = 1; j <= 5; j++) areas.Add(Lengthy(i * 10 + j, false, false, false, parent: i * 10));
        }

        var content = Compose(areas, "client");
        var shown = content.Lines.Count(l => l.Contains(" · TRL 5 · "));
        var tail = content.Lines.Single(l => l.StartsWith("and ", StringComparison.Ordinal));

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.InRange(shown, 1, 59);
        Assert.Equal($"and {60 - shown} more areas", tail);
        Assert.Contains(" · TRL 5 · ", content.Lines[content.Lines.ToList().IndexOf(tail) - 1]);
        Assert.Equal("No area moved since 7 December", content.Lines[^1]);
    }

    [Fact]
    public void AHeading_IsNotLeftLast_WhereTheCutFallsRightAfterIt()
    {
        // Each cut is tried: whatever is shown, the line before "and N more areas" is an area, never a heading.
        for (var count = 25; count <= 45; count++)
        {
            var areas = new List<ReadinessAreaDto>();
            for (var i = 0; i < count; i++)
            {
                areas.Add(Area(i * 10, $"A heading with a rather long name to take room, number {i}", null));
                areas.Add(Lengthy(i * 10 + 1, false, false, false, parent: i * 10));
            }

            var lines = Compose(areas, "client").Lines.ToList();
            var tail = lines.FindIndex(l => l.StartsWith("and ", StringComparison.Ordinal));

            Assert.True(tail > 0);
            Assert.Contains(" · TRL 5 · ", lines[tail - 1]);
            Assert.Equal($"and {count - lines.Take(tail).Count(l => l.Contains(" · TRL 5 · "))} more areas", lines[tail]);
        }
    }

    [Fact]
    public void WithNoAreaLineLeft_ItSaysHowManyThereAreInAll_ThenTheGoalsGiveWay()
    {
        var areas = Enumerable.Range(1, 40).Select(i => Lengthy(i, true, false, false)).ToList();

        var content = Compose(areas, "client");
        var goals = content.Lines.Count(l => l.Contains(" to TRL 8: "));

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.Contains("40 areas in all", content.Lines);
        Assert.DoesNotContain(content.Lines, l => l.Contains(" · TRL 5 · "));
        Assert.InRange(goals, 1, 39);
        Assert.Contains($"and {40 - goals} more goals", content.Lines);
        Assert.Equal("No area moved since 7 December", content.Lines[^1]);
    }

    [Fact]
    public void OnlyLastOfAll_TheMovedLinesGiveWay_AndTheHeadAndTheLeadStay()
    {
        var areas = Enumerable.Range(1, 90).Select(i => Lengthy(i, false, true, false)).ToList();

        var content = Compose(areas, "client");
        var moved = content.Lines.Count(l => l.Contains(" rose from 3 to 5 on "));

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.Contains("90 areas in all", content.Lines);
        Assert.InRange(moved, 1, 89);
        Assert.Contains($"and {90 - moved} more moved", content.Lines);
        Assert.Contains("Moved since 7 December", content.Lines);
        Assert.StartsWith("90 areas on the 1 to 9 TRL scale", content.Body);
        Assert.Equal(Url, content.Links.Single().Url);
    }

    [Fact]
    public void ABigTeamsMessage_StillFits_AndKeepsTheTitleTheLeadTheHeadAndTheLink()
    {
        var areas = Enumerable.Range(1, 400).Select(i => Lengthy(i, true, true, true)).ToList();

        var content = Compose(areas);

        Assert.True(Length(content) <= SlackChatProvider.MaxBlockTextLength);
        Assert.Equal("Hatch readiness · 22 December", content.Title);
        Assert.StartsWith("400 areas on the 1 to 9 TRL scale · median TRL 5", content.Body);
        Assert.Contains("400 areas in all", content.Lines);
        Assert.Contains("400 goals in all", content.Lines);
        Assert.Contains("Moved since 7 December", content.Lines);
        Assert.Single(content.Links);
        Assert.DoesNotContain(content.Lines, l => l.Contains("To TRL 6:"));
    }
}

/// <summary>
/// What <c>readinessWords.fixture.json</c> holds: the areas as <c>GET /api/readiness</c> answers them and the
/// words the page says for them. The page's four test files read the same file.
/// </summary>
internal sealed class ReadinessWordsFixture
{
    public const string Path = "src/Hatch.Web/apps/hatch/src/lib/readinessWords.fixture.json";

    public DateTimeOffset Now { get; set; }
    public int OffsetMinutes { get; set; }
    public DateTimeOffset Since { get; set; }
    public List<Case> Cases { get; set; } = [];

    public sealed class Case
    {
        public string Name { get; set; } = "";
        public DateTimeOffset? Since { get; set; }
        public List<ReadinessAreaDto> Areas { get; set; } = [];
        public List<string> Lead { get; set; } = [];
        public Dictionary<long, string?> Sentences { get; set; } = [];
        public Dictionary<long, string> GoalDays { get; set; } = [];
        public Dictionary<long, string?> StateWords { get; set; } = [];
        public Dictionary<long, string> GapSentences { get; set; } = [];
        public Dictionary<long, string> NothingWritten { get; set; } = [];
        public List<string> Moved { get; set; } = [];
    }

    /// <summary>Found by walking up from the test's folder, so it needs no copy beside the build.</summary>
    public static ReadinessWordsFixture Load()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = System.IO.Path.Combine(directory.FullName, Path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return JsonSerializer.Deserialize<ReadinessWordsFixture>(File.ReadAllText(candidate), JsonSerializerOptions.Web)!;
        }

        throw new FileNotFoundException($"Could not find {Path} above {AppContext.BaseDirectory}.");
    }
}
