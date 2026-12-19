using System.Net;

namespace Hatch.Cli.Tests;

/// <summary><c>hatch takeover</c>: what the agent in a conversation says about its runner's machine (HA-3605).</summary>
public sealed class TakeoverCommandTests
{
    private static Cli InConversation(CliHarness h, Guid conversation) => h.Cli with { Conversation = conversation };

    [Fact]
    public async Task Offer_posts_the_offer_for_its_own_conversation()
    {
        using var h = new CliHarness();
        var conversation = Guid.NewGuid();
        h.Wire.Reply("POST", $"/api/conversations/{conversation}/takeover/offer", HttpStatusCode.NoContent);

        Assert.Equal(0, await new TakeoverCommand(InConversation(h, conversation)).RunAsync(["offer"], default));

        Assert.Single(h.Wire.To("POST", $"/api/conversations/{conversation}/takeover/offer"));
        Assert.Equal("offered to take over", h.Said);
    }

    [Fact]
    public async Task Give_back_deletes_the_takeover_of_its_own_conversation()
    {
        using var h = new CliHarness();
        var conversation = Guid.NewGuid();
        h.Wire.Reply("DELETE", $"/api/conversations/{conversation}/takeover", HttpStatusCode.NoContent);

        Assert.Equal(0, await new TakeoverCommand(InConversation(h, conversation)).RunAsync(["give-back"], default));

        Assert.Single(h.Wire.To("DELETE", $"/api/conversations/{conversation}/takeover"));
        Assert.Equal("given back", h.Said);
    }

    [Theory]
    [InlineData("offer")]
    [InlineData("give-back")]
    public async Task Outside_a_conversation_both_are_refused_and_send_nothing(string verb)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new TakeoverCommand(h.Cli).RunAsync([verb], default));

        Assert.Empty(h.Wire.Calls);
        Assert.Contains(Cli.ConversationVariable, h.Complained);
    }

    [Fact]
    public async Task A_refusal_from_the_board_is_said_as_it_was_and_exits_one()
    {
        using var h = new CliHarness();
        var conversation = Guid.NewGuid();
        h.Wire.Reply("POST", $"/api/conversations/{conversation}/takeover/offer", HttpStatusCode.Conflict, "\"no turn is running\"");

        Assert.Equal(1, await new TakeoverCommand(InConversation(h, conversation)).RunAsync(["offer"], default));

        Assert.Contains("no turn is running", h.Complained);
        Assert.Equal("", h.Said);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("")]
    public async Task There_is_no_start_verb_and_anything_else_is_refused_with_the_usage(string verb)
    {
        using var h = new CliHarness();
        string[] args = verb.Length == 0 ? [] : [verb];

        Assert.Equal(1, await new TakeoverCommand(InConversation(h, Guid.NewGuid())).RunAsync(args, default));

        Assert.Empty(h.Wire.Calls);
        Assert.Contains("usage: hatch takeover offer", h.Complained);
    }

    [Fact]
    public async Task Help_prints_the_usage_without_a_conversation()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new TakeoverCommand(h.Cli).RunAsync(["--help"], default));

        Assert.Contains("usage: hatch takeover offer", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}

/// <summary>The board's takeover calls as a loop makes them, and the file a conversation says its tickets in.</summary>
public sealed class ConversationsTakeoverTests
{
    [Fact]
    public async Task A_takeover_is_asked_for_by_where_and_what_was_last_seen()
    {
        using var h = new Harness();
        var takeover = new RunnerTakeoverDto(Guid.NewGuid(), Guid.NewGuid(), "asked", "after");
        h.Wire.Json("GET", "/api/conversation-turns/takeover", takeover);

        var (heard, answer) = await new Conversations(h.Client).TakeoverAsync("test:/a b", "x:y:z", 20, default);

        Assert.True(heard);
        Assert.Equal(takeover, answer);
        var call = Assert.Single(h.Wire.To("GET", "/api/conversation-turns/takeover"));
        Assert.Contains("where=test%3A%2Fa%20b", call.Query, StringComparison.Ordinal);
        Assert.Contains("seen=x%3Ay%3Az", call.Query, StringComparison.Ordinal);
        Assert.Contains("wait=20", call.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_takeover_is_heard_as_none_and_weather_is_not_heard_at_all()
    {
        using var h = new Harness();
        h.Wire.Reply("GET", "/api/conversation-turns/takeover", HttpStatusCode.NoContent);
        Assert.Equal((true, (RunnerTakeoverDto?)null), await new Conversations(h.Client).TakeoverAsync("w", "", 0, default));

        h.Wire.Replace("GET", "/api/conversation-turns/takeover", HttpStatusCode.NotFound);
        Assert.Equal((false, (RunnerTakeoverDto?)null), await new Conversations(h.Client).TakeoverAsync("w", "", 0, default));
    }

    [Fact]
    public void The_seen_mark_is_the_id_the_state_and_the_moment_and_empty_for_none()
    {
        var id = Guid.NewGuid();

        Assert.Equal($"{id}:held:now", Conversations.Mark(new RunnerTakeoverDto(id, Guid.NewGuid(), "held", "now")));
        Assert.Equal("", Conversations.Mark(null));
    }

    [Fact]
    public async Task Standing_and_returned_post_where_and_the_report_and_never_throw()
    {
        using var h = new Harness();
        var id = Guid.NewGuid();
        h.Wire.Reply("POST", $"/api/conversation-turns/takeover/{id}/standing", HttpStatusCode.NoContent);
        h.Wire.Reply("POST", $"/api/conversation-turns/takeover/{id}/returned", HttpStatusCode.NoContent);
        var conversations = new Conversations(h.Client);

        Assert.True(await conversations.StandingAsync(id, "w", default));
        Assert.True(await conversations.ReturnedAsync(id, "w", "a: stashed", default));

        Assert.Equal("w", Assert.Single(h.Wire.To("POST", $"/api/conversation-turns/takeover/{id}/standing")).Read<ConversationTakeoverStandingRequest>().Where);
        var returned = Assert.Single(h.Wire.To("POST", $"/api/conversation-turns/takeover/{id}/returned")).Read<ConversationTakeoverReturnedRequest>();
        Assert.Equal(("w", "a: stashed"), (returned.Where, returned.Report));

        // A board that answers 409 or is gone says false and moves on.
        h.Wire.Replace("POST", $"/api/conversation-turns/takeover/{id}/standing", HttpStatusCode.Conflict, "\"the takeover is ending\"");
        Assert.False(await conversations.StandingAsync(id, "w", default));
    }

    [Fact]
    public void The_tickets_file_keeps_each_key_once_in_the_order_it_was_said()
    {
        var temp = Directory.CreateTempSubdirectory("hatch-tickets-").FullName;
        var conversation = Guid.NewGuid();
        try
        {
            Assert.Empty(ConversationTickets.Read(ConversationTickets.Folder(temp, conversation)));

            ConversationTickets.Add(temp, conversation, "AER-2");
            ConversationTickets.Add(temp, conversation, "AER-1");
            ConversationTickets.Add(temp, conversation, "AER-2");

            Assert.Equal(["AER-2", "AER-1"], ConversationTickets.Read(ConversationTickets.Folder(temp, conversation)));
            Assert.StartsWith(Path.Combine(temp, "conversations", conversation.ToString()), ConversationTickets.Folder(temp, conversation));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
