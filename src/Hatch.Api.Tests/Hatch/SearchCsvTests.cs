using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="SearchCsv"/>: a pure writer over resolved hits, no database and no server.
/// </summary>
public class SearchCsvTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 17, 9, 30, 0, TimeSpan.Zero);

    private static SearchCsv.Row Row(
        string title = "a thing", string assignee = "", DateTimeOffset? closed = null,
        DateTimeOffset? ready = null, DateTimeOffset? due = null, string matched = "", string? parent = null) =>
        new("HA-1", "task", title, "To Do", "HA", At, closed, matched, parent, assignee, "normal", ready, due, At.AddHours(1));

    /// <summary>The one row's line, without its line end.</summary>
    private static string Line(SearchCsv.Row row)
    {
        var csv = SearchCsv.Write([row]);
        var records = csv.Split("\r\n");
        Assert.Equal(3, records.Length);
        Assert.Equal("", records[2]);
        return records[1];
    }

    [Fact]
    public void WithNoRows_IsTheHeaderAlone_AndNoByteOrderMark()
    {
        var csv = SearchCsv.Write([]);

        Assert.Equal("key,type,title,status,project,created,closed,matched,parentKey,assignee,priority,ready,due,updated\r\n", csv);
        Assert.NotEqual('﻿', csv[0]);
    }

    [Fact]
    public void ARow_ReadsEveryColumnInOrder_AndEndsWithCrlf()
    {
        var row = Row(
            title: "the title", assignee: "Ada", closed: At.AddDays(1), ready: At.AddDays(2), due: At.AddDays(3),
            matched: "title previous-title", parent: "HA-9");

        Assert.Equal(
            "HA-1,task,the title,To Do,HA,2026-12-17T09:30:00Z,2026-12-18T09:30:00Z,title previous-title,HA-9,Ada,normal," +
            "2026-12-19T09:30:00Z,2026-12-20T09:30:00Z,2026-12-17T10:30:00Z",
            Line(row));
        Assert.EndsWith("\r\n", SearchCsv.Write([row]));
    }

    [Fact]
    public void ADateThatIsNotThere_IsEmpty_ButCreatedAndUpdatedAreAlwaysWritten()
    {
        Assert.Equal(
            "HA-1,task,a thing,To Do,HA,2026-12-17T09:30:00Z,,,,,normal,,,2026-12-17T10:30:00Z",
            Line(Row()));
    }

    [Fact]
    public void AnInstant_IsWrittenInUtc_WhateverItsOffset()
    {
        var row = Row(due: new DateTimeOffset(2026, 12, 17, 4, 30, 0, TimeSpan.FromHours(-5)));

        Assert.Contains(",2026-12-17T09:30:00Z,2026-12-17T10:30:00Z", Line(row));
    }

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("two\r\nlines", "\"two\r\nlines\"")]
    [InlineData("plain", "plain")]
    public void ATitle_IsQuotedOnlyWhereRfc4180SaysSo(string title, string written)
    {
        var csv = SearchCsv.Write([Row(title: title)]);

        Assert.StartsWith("HA-1,task," + written + ",To Do,", csv.Split("\r\n", 2)[1]);
    }

    [Theory]
    [InlineData('=')]
    [InlineData('+')]
    [InlineData('-')]
    [InlineData('@')]
    public void ATitleOrAnAssignee_BeginningLikeAFormula_GetsALeadingApostrophe(char first)
    {
        var text = first + "SUM(A1)";
        var line = Line(Row(title: text, assignee: text));

        Assert.StartsWith("HA-1,task,'" + text + ",To Do,", line);
        Assert.Contains(",'" + text + ",normal,", line);
    }

    [Fact]
    public void AGuardedTitleWithAComma_IsGuardedAndThenQuoted()
    {
        Assert.StartsWith("HA-1,task,\"'=a,b\",", Line(Row(title: "=a,b")));
    }

    [Fact]
    public void OnlyTheTitleAndTheAssignee_AreGuarded()
    {
        var line = Line(Row(matched: "title", parent: "HA-2"));

        Assert.DoesNotContain("'", line);
        Assert.Equal("a thing", line.Split(',')[2]);
    }

    [Fact]
    public void AnEmptyAssignee_AndAMiddleHyphen_AreLeftAlone()
    {
        Assert.Equal("HA-1,task,a-b,To Do,HA,2026-12-17T09:30:00Z,,,,,normal,,,2026-12-17T10:30:00Z", Line(Row(title: "a-b")));
    }
}
