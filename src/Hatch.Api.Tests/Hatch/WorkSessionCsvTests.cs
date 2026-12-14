using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="WorkSessionCsv"/> (HA-3290): a pure writer over work sessions, no database and no server.
/// </summary>
public class WorkSessionCsvTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);
    private static readonly string Cut = ((char)0x2026).ToString();

    private static EfHatchWorkSession Session(
        DateTimeOffset? start = null, TimeSpan? length = null, string? purpose = null, bool running = false, Guid? id = null,
        params (string Text, string Kind)[] entries)
    {
        var from = start ?? At;
        var session = new EfHatchWorkSession
        {
            Id = id ?? Guid.NewGuid(), PersonId = Guid.NewGuid(), StartedAt = from,
            EndedAt = running ? null : from + (length ?? TimeSpan.FromHours(1)), Purpose = purpose,
        };
        var at = from;
        foreach (var (text, kind) in entries)
            session.Entries.Add(new EfHatchWorkSessionEntry
            {
                Id = Guid.NewGuid(), WorkSessionId = session.Id, Kind = kind, At = at = at.AddMinutes(1), Text = text,
            });
        return session;
    }

    private static EfHatchWorkSession Noted(params string[] notes) =>
        Session(entries: notes.Select(n => (n, "note")).ToArray());

    /// <summary>The raw file, so a quoted field is read as written.</summary>
    private static string Csv(params EfHatchWorkSession[] sessions) => WorkSessionCsv.Write(sessions, "none", 0);

    /// <summary>The Purpose column of the one row, as written.</summary>
    private static string Purpose(EfHatchWorkSession session)
    {
        var csv = Csv(session);
        const string prefix = "Date,Time,Hours,Purpose\r\n2026-11-03,09:00,1,";
        Assert.StartsWith(prefix, csv);
        Assert.EndsWith("\r\n", csv);
        return csv[prefix.Length..^2];
    }

    [Fact]
    public void WithNoSessions_IsTheHeaderAlone_AndNoByteOrderMark()
    {
        var csv = Csv();

        Assert.Equal("Date,Time,Hours,Purpose\r\n", csv);
        Assert.Equal(["Date", "Time", "Hours", "Purpose"], WorkSessionCsv.Header);
    }

    [Fact]
    public void ARow_ReadsDateAndTimeAtTheOffset()
    {
        var late = Session(new DateTimeOffset(2026, 11, 3, 23, 30, 0, TimeSpan.Zero), purpose: "late");

        Assert.Equal("Date,Time,Hours,Purpose\r\n2026-11-04,01:30,1,late\r\n", WorkSessionCsv.Write([late], "none", 120));
        Assert.Equal("Date,Time,Hours,Purpose\r\n2026-11-03,23:30,1,late\r\n", WorkSessionCsv.Write([late], "none", 0));
        Assert.Equal("Date,Time,Hours,Purpose\r\n2026-11-03,18:30,1,late\r\n", WorkSessionCsv.Write([late], "none", -300));
    }

    [Theory]
    [InlineData(150, "2.5")]
    [InlineData(120, "2")]
    [InlineData(5, "0.08")]
    public void Hours_AreWrittenToTwoPlaces_WithNoTrailingZeros(int minutes, string expected)
    {
        var csv = Csv(Session(length: TimeSpan.FromMinutes(minutes)));

        Assert.Equal($"Date,Time,Hours,Purpose\r\n2026-11-03,09:00,{expected},\r\n", csv);
    }

    [Theory]
    [InlineData("none", "0.62")]
    [InlineData("quarter", "0.5")]
    [InlineData("half", "0.5")]
    public void Hours_FollowThePersonsRoundingStep(string step, string expected)
    {
        var csv = WorkSessionCsv.Write([Session(length: TimeSpan.FromMinutes(37))], step, 0);

        Assert.Equal($"Date,Time,Hours,Purpose\r\n2026-11-03,09:00,{expected},\r\n", csv);
    }

    [Fact]
    public void Rows_AreOldestFirst_WhateverTheOrderGiven_ThenById()
    {
        var a = Session(At.AddDays(2), purpose: "c");
        var b = Session(At, purpose: "a", id: new Guid("00000000-0000-0000-0000-000000000001"));
        var c = Session(At, purpose: "b", id: new Guid("00000000-0000-0000-0000-000000000002"));

        var lines = Csv(a, c, b).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(["a", "b", "c"], lines.Skip(1).Select(l => l[^1..]));
    }

    [Fact]
    public void ARunningSession_IsNotInTheFile()
    {
        var csv = Csv(Session(running: true, purpose: "still going"), Session(purpose: "done"));

        Assert.DoesNotContain("still going", csv);
        Assert.Equal("Date,Time,Hours,Purpose\r\n2026-11-03,09:00,1,done\r\n", csv);
    }

    [Fact]
    public void ASessionsOwnPurpose_WinsOverItsNotes()
    {
        var s = Session(purpose: "  the plan  ", entries: [("a note", "note")]);

        Assert.Equal("  the plan  ", WorkSessionCsv.PurposeOf(s));
        Assert.Equal("  the plan  ", Purpose(s));
    }

    [Fact]
    public void ABlankPurpose_FallsThroughToTheNotes()
    {
        Assert.Equal("a note", WorkSessionCsv.PurposeOf(Session(purpose: "   ", entries: [("a note", "note")])));
    }

    [Theory]
    [InlineData("# Heading", "Heading")]
    [InlineData("###### Deep", "Deep")]
    [InlineData("- bullet", "bullet")]
    [InlineData("* star", "star")]
    [InlineData("+ plus", "plus")]
    [InlineData("1. numbered", "numbered")]
    [InlineData("2) numbered", "numbered")]
    [InlineData("  - indented", "indented")]
    [InlineData("- # once only", "# once only")]
    [InlineData("#nospace", "#nospace")]
    public void ANotesFirstLine_LosesOneLeadingMark(string note, string expected)
    {
        Assert.Equal(expected, WorkSessionCsv.PurposeOf(Noted(note)));
    }

    [Fact]
    public void OnlyTheFirstLineOfANote_IsUsed()
    {
        Assert.Equal("first", WorkSessionCsv.PurposeOf(Noted("first\nsecond\r\nthird")));
        Assert.Equal("first", WorkSessionCsv.PurposeOf(Noted("first\rsecond")));
    }

    [Fact]
    public void ANoteWhoseFirstLineIsBlank_TakesTheNextLine()
    {
        Assert.Equal("second", WorkSessionCsv.PurposeOf(Noted("\n   \r\nsecond\nthird")));
    }

    [Fact]
    public void ABlankNote_IsSkipped()
    {
        Assert.Equal("kept", WorkSessionCsv.PurposeOf(Noted("   ", "", "\n \r\n", "kept")));
    }

    [Fact]
    public void TwoNotes_AreJoinedWithASemicolon_InTimeOrder()
    {
        var s = Session(entries: [("one", "note"), ("two", "note")]);
        // Hand the entries in the wrong order: the notes are read by time, then id.
        var reversed = Session();
        foreach (var e in s.Entries.Reverse()) reversed.Entries.Add(e);

        Assert.Equal("one; two", WorkSessionCsv.PurposeOf(reversed));
    }

    [Fact]
    public void ATodoLine_AddsNothing()
    {
        var s = Session(entries: [("a note", "note"), ("buy milk HA-9", "todo_made"), ("done HA-8", "todo_done")]);

        Assert.Equal("a note", WorkSessionCsv.PurposeOf(s));
        Assert.Equal("", WorkSessionCsv.PurposeOf(Session(entries: [("only todo", "todo_made")])));
    }

    [Fact]
    public void AKeyTheLinesDoNotHold_IsAppended_AfterADash()
    {
        // The key is on the second line of the note, which the purpose does not read.
        Assert.Equal("fixed the bug - HA-12", WorkSessionCsv.PurposeOf(Noted("fixed the bug\nsee HA-12")));
    }

    [Fact]
    public void AKeyTheLinesAlreadyHold_IsNotAppended()
    {
        Assert.Equal("fixed HA-12", WorkSessionCsv.PurposeOf(Noted("fixed HA-12\nalso HA-12")));
    }

    [Fact]
    public void ALowercaseKey_BecomesUppercase()
    {
        Assert.Equal("fixed the bug - HA-12", WorkSessionCsv.PurposeOf(Noted("fixed the bug\nsee ha-12")));
    }

    [Fact]
    public void AKeyNamedTwice_AppearsOnce_AndSeveralAreJoinedWithACommaSpace()
    {
        var s = Noted("work\nHA-12 and HA-13", "more\nHA-12 again");

        Assert.Equal("work; more - HA-12, HA-13", WorkSessionCsv.PurposeOf(s));
        Assert.Equal("\"work; more - HA-12, HA-13\"", Purpose(s));
    }

    [Fact]
    public void ALongPurpose_IsCutAt300_WithTheEllipsis()
    {
        var purpose = WorkSessionCsv.PurposeOf(Session(purpose: new string('a', 400)));

        Assert.Equal(300, purpose.Length);
        Assert.Equal(new string('a', 299) + Cut, purpose);
        Assert.Equal(0x2026, purpose[^1]);
    }

    [Fact]
    public void APurposeOf300_IsLeftAlone()
    {
        Assert.Equal(new string('a', 300), WorkSessionCsv.PurposeOf(Session(purpose: new string('a', 300))));
    }

    [Fact]
    public void TheCut_NeverSplitsASurrogatePair()
    {
        // The pair's high half is character 299, the last one kept: it goes, with its low half.
        var text = new string('a', 298) + "\U0001F600" + new string('b', 50);

        var purpose = WorkSessionCsv.PurposeOf(Noted(text));

        Assert.Equal(new string('a', 298) + Cut, purpose);
        Assert.False(char.IsHighSurrogate(purpose[^2]));
    }

    [Fact]
    public void NoPurposeAndNoNotes_LeavesTheFieldEmpty()
    {
        Assert.Equal("", WorkSessionCsv.PurposeOf(Session()));
        Assert.Equal("Date,Time,Hours,Purpose\r\n2026-11-03,09:00,1,\r\n", Csv(Session()));
    }

    [Fact]
    public void ACommaAQuoteAndANewline_AreQuoted_LikeTheConsumptionCsv()
    {
        Assert.Equal("\"fix \"\"the\"\" bug, quickly\"", Purpose(Session(purpose: "fix \"the\" bug, quickly")));
        Assert.Equal("\"two\nlines\"", Purpose(Session(purpose: "two\nlines")));
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@x", "'@x")]
    [InlineData("a=b", "a=b")]
    public void AFormulaLookingPurpose_GetsAnApostrophe_ButOnlyAtTheFront(string purpose, string expected)
    {
        Assert.Equal(expected, WorkSessionCsv.PurposeOf(Session(purpose: purpose)));
        Assert.Equal(expected, Purpose(Session(purpose: purpose)));
    }

    [Fact]
    public void TheFormulaGuard_RunsAfterTheCut_SoTheFieldCanBe301Long()
    {
        var purpose = WorkSessionCsv.PurposeOf(Session(purpose: "=" + new string('a', 400)));

        Assert.Equal(301, purpose.Length);
        Assert.StartsWith("'=", purpose);
    }

    [Fact]
    public void EveryRecord_EndsCrLf()
    {
        var csv = Csv(Session(), Session(At.AddDays(1), purpose: "x"));

        Assert.EndsWith("\r\n", csv);
        Assert.Equal(3, csv.Split("\r\n").Length - 1);
        Assert.DoesNotContain("\n", csv.Replace("\r\n", ""));
    }
}
