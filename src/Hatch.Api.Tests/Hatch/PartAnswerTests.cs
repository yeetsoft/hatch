using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>What a pass's answer must look like to be read at all. Pure: no board and no database.</summary>
public class PartAnswerTests
{
    private const string Empty = """{"notebook":[],"say":[],"propose":[],"read":[]}""";

    [Fact]
    public void FourEmptyArrays_AreAGoodAnswer()
    {
        var (answer, refusal) = PartAnswer.Parse(Empty);

        Assert.Null(refusal);
        Assert.Empty(answer!.Notebook);
        Assert.Empty(answer.Say);
        Assert.Empty(answer.Propose);
        Assert.Empty(answer.Read);
    }

    [Theory]
    [InlineData("```\n", "\n```")]
    [InlineData("```json\n", "\n```")]
    [InlineData("  \n```json\r\n", "\r\n```\n  ")]
    public void OneSurroundingCodeFence_IsStripped(string before, string after)
    {
        var (answer, refusal) = PartAnswer.Parse(before + Empty + after);

        Assert.Null(refusal);
        Assert.NotNull(answer);
    }

    [Fact]
    public void WhatItHolds_IsRead_AndACloseNeedsOnlyItsOpAndId()
    {
        var (answer, refusal) = PartAnswer.Parse("""
            {"notebook":[{"op":"open","ticket":"HA-1","thing":null,"watching":"w","expects":"e","lookAt":"2026-12-25T10:00:00+02:00"},
                         {"op":"close","id":2}],
             "say":[{"ticket":null,"text":"one"},{"text":"two"}],
             "propose":[{"kind":"set-human-work","ticket":"HA-1","reason":"r"}],
             "read":["HA-1","A2B-30"]}
            """);

        Assert.Null(refusal);
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero), answer!.Notebook[0].LookAt);
        Assert.Equal(("close", 2L), (answer.Notebook[1].Op, answer.Notebook[1].Id));
        Assert.Equal([new PartSay("one"), new PartSay("two")], answer.Say);
        Assert.Equal(new PartProposal("set-human-work", "HA-1", "r"), Assert.Single(answer.Propose));
        Assert.Equal(["HA-1", "A2B-30"], answer.Read);
    }

    [Theory]
    [InlineData("")]
    [InlineData("I have nothing to say.")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":[]} and more""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[]}""")]
    [InlineData("""{"notebook":[],"say":null,"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[null],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[null],"say":[],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":[null]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":[],"note":"x"}""")]
    [InlineData("""{"notebook":[{"op":"close","id":1,"why":"x"}],"say":[],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[{"id":1}],"say":[],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[{"ticket":"HA-1"}],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[{"text":"  "}],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[{"text":"a\u0000b"}],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[{"kind":"","ticket":"HA-1","reason":"r"}],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[{"kind":"k","ticket":" ","reason":"r"}],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[{"kind":"k","ticket":"HA-1"}],"read":[]}""")]
    [InlineData("""{"notebook":[{"op":"update","id":1,"watching":"a\u0000"}],"say":[],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[{"text":"\ud800"}],"propose":[],"read":[]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":["ha-1"]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":["HA-1\n"]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":["HA-0"]}""")]
    [InlineData("""{"notebook":[],"say":[],"propose":[],"read":["the\" from=\"me-1"]}""")]
    public void AnythingElse_IsRefusedWithASentence(string text)
    {
        var (answer, refusal) = PartAnswer.Parse(text);

        Assert.Null(answer);
        Assert.NotEmpty(refusal!);
    }

    [Fact]
    public void AKindsArguments_AreRead_AndCheckedByTheKind()
    {
        var (answer, refusal) = PartAnswer.Parse(With("propose", """{"kind":"reorder-card","ticket":"HA-1","reason":"r","with":{"place":"top"}}"""));

        Assert.Null(refusal);
        Assert.Equal("top", Assert.Single(answer!.Propose).With!.Value.GetProperty("place").GetString());
        Assert.Null(PartAnswer.Parse(With("propose", """{"kind":"set-human-work","ticket":"HA-1","reason":"r","with":{}}""")).Refusal);
        Assert.Null(PartAnswer.Parse(With("propose", """{"kind":"start-ambition","ticket":"HA-1","reason":"r","with":null}""")).Refusal);
    }

    [Theory]
    [InlineData("reorder-card", null)]
    [InlineData("reorder-card", "{}")]
    [InlineData("reorder-card", """{"place":"first"}""")]
    [InlineData("reorder-card", """{"place":1}""")]
    [InlineData("reorder-card", """{"place":"top","level":"do"}""")]
    [InlineData("reorder-card", """{"place":"top","place":"up"}""")]
    [InlineData("reorder-card", "\"top\"")]
    [InlineData("set-human-work", """{"level":"do"}""")]
    [InlineData("start-ambition", """{"budget":100}""")]
    [InlineData("start-ambition", "[]")]
    public void ArgumentsTheKindDoesNotTake_RefuseTheAnswerWhole(string kind, string? with)
    {
        var argument = with is null ? "" : $",\"with\":{with}";

        var (answer, refusal) = PartAnswer.Parse(With("propose", $$"""{"kind":"{{kind}}","ticket":"HA-1","reason":"r"{{argument}}}"""));

        Assert.Null(answer);
        Assert.StartsWith($"propose.with: {kind} takes ", refusal);
    }

    [Fact]
    public void APropertyThereIsNot_SuchAsALevel_StillRefusesTheAnswerWhole()
    {
        var (answer, refusal) = PartAnswer.Parse(With("propose", """{"kind":"set-human-work","ticket":"HA-1","reason":"r","level":"do"}"""));

        Assert.Null(answer);
        Assert.Contains("level", refusal);
    }

    [Theory]
    [InlineData("say", """{"text":"t"}""")]
    [InlineData("propose", """{"kind":"set-human-work","ticket":"HA-1","reason":"r"}""")]
    [InlineData("read", "\"HA-1\"")]
    public void TenAreTaken_AndAnEleventhRefusesTheAnswer(string array, string item)
    {
        Assert.Null(PartAnswer.Parse(With(array, string.Join(",", Enumerable.Repeat(item, 10)))).Refusal);
        Assert.Contains("at most 10", PartAnswer.Parse(With(array, string.Join(",", Enumerable.Repeat(item, 11)))).Refusal);
    }

    [Fact]
    public void AText_IsAtMostAThousandCharacters()
    {
        Assert.Null(PartAnswer.Parse(With("say", $$"""{"text":"{{new string('x', 1000)}}"}""")).Refusal);
        Assert.Contains("1000", PartAnswer.Parse(With("say", $$"""{"text":"{{new string('x', 1001)}}"}""")).Refusal);
        Assert.Contains("1000", PartAnswer.Parse(
            With("propose", $$"""{"kind":"set-human-work","ticket":"HA-1","reason":"{{new string('x', 1001)}}"}""")).Refusal);
    }

    // ---- what a proposal is about ----

    [Theory]
    [InlineData("set-human-work", "HA-1")]
    [InlineData("set-project-priority", "project:HA", ""","with":{"level":"paused"}""")]
    [InlineData("lift-runner-pause", "runner:Alpha:12")]
    [InlineData("lift-runner-pause", "runner:a:b:3")]
    [InlineData("file-bug", "finding:42")]
    [InlineData("file-bug", "finding:42", ""","with":{"projectKey":"HA"}""")]
    public void ASubject_InTheFormItsKindTakes_IsAccepted(string kind, string subject, string with = "")
    {
        var (answer, refusal) = PartAnswer.Parse(With(
            "propose", $$"""{"kind":"{{kind}}","ticket":"{{subject}}","reason":"r" """.TrimEnd() + with + "}"));

        Assert.Null(refusal);
        Assert.Equal(subject, Assert.Single(answer!.Propose).Ticket);
    }

    [Theory]
    [InlineData("set-human-work", "project:HA")]
    [InlineData("set-human-work", "finding:1")]
    [InlineData("set-human-work", "not a key")]
    [InlineData("set-project-priority", "HA-1")]
    [InlineData("set-project-priority", "project:")]
    [InlineData("set-project-priority", "project:ha")]
    [InlineData("set-project-priority", "project:TOOLONGKEY")]
    [InlineData("lift-runner-pause", "runner:Alpha")]
    [InlineData("lift-runner-pause", "runner::3")]
    [InlineData("lift-runner-pause", "runner:Alpha:x")]
    [InlineData("lift-runner-pause", "runner:Alpha:0")]
    [InlineData("lift-runner-pause", "runner:Alpha:99999999999")]
    [InlineData("lift-runner-pause", "runner: Alpha:3")]
    [InlineData("file-bug", "finding:")]
    [InlineData("file-bug", "finding:-1")]
    [InlineData("file-bug", "finding:1.5")]
    [InlineData("file-bug", "HA-1")]
    public void ASubject_InTheWrongForm_RefusesTheAnswerWhole(string kind, string subject)
    {
        var (answer, refusal) = PartAnswer.Parse(With("propose", $$$"""{"kind":"{{{kind}}}","ticket":"{{{subject}}}","reason":"r","with":{"level":"paused"}}"""));

        Assert.Null(answer);
        Assert.StartsWith("propose.ticket: ", refusal);
        Assert.Contains(kind, refusal);
    }

    [Theory]
    [InlineData("""{"projectKey":"ha"}""", true)]
    [InlineData("""{"projectKey":""}""", false)]
    [InlineData("""{"projectKey":"HA","level":"x"}""", false)]
    [InlineData("""{"projectKey":5}""", false)]
    [InlineData("""{"level":"paused"}""", false)]
    public void AFilesBugsWith_IsNoneOrTheProjectItIsFiledIn(string with, bool accepted)
    {
        var (answer, refusal) = PartAnswer.Parse(With("propose", """{"kind":"file-bug","ticket":"finding:1","reason":"r","with":""" + with + "}"));

        Assert.Equal(accepted, refusal is null);
        if (!accepted) Assert.StartsWith("propose.with: ", refusal);
    }

    private static string With(string array, string items) => Empty.Replace($"\"{array}\":[]", $"\"{array}\":[{items}]");
}
