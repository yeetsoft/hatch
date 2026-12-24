using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// What a loop needs of its key: that there is one to refuse without, and the
/// name <c>GET /api/me</c> reads off it.
/// </summary>
public sealed class LoopKeyTests
{
    private static Settings Keyed(string key = "hatch_ak_test") =>
        new() { Base = "https://hatch.example", Key = key, HeartbeatSeconds = 0, RetrySeconds = 0 };

    // ---- Refuses ----

    [Theory]
    [InlineData("work", new[] { "AER-1" })]
    [InlineData("work", new[] { "AER-1", "-i" })]
    [InlineData("work", new[] { "AER-1", "--interactive" })]
    [InlineData("go-to-work", new string[0])]
    [InlineData("go-to-work", new[] { "--runners", "2" })]
    [InlineData("do-my-work", new string[0])]
    [InlineData("do-my-work", new[] { "--runners", "2" })]
    public void A_loop_without_a_key_is_refused(string command, string[] rest)
    {
        Assert.True(LoopKey.Refuses(command, rest, Keyed(key: "")));
    }

    [Theory]
    [InlineData("work")]
    [InlineData("go-to-work")]
    [InlineData("do-my-work")]
    public void A_key_of_only_spaces_is_no_key(string command)
    {
        Assert.True(LoopKey.Refuses(command, [], Keyed(key: "   ")));
    }

    [Theory]
    [InlineData("work", new[] { "AER-1" })]
    [InlineData("go-to-work", new[] { "--runners", "2" })]
    [InlineData("do-my-work", new string[0])]
    public void A_loop_with_a_key_is_not_refused(string command, string[] rest)
    {
        Assert.False(LoopKey.Refuses(command, rest, Keyed()));
    }

    [Theory]
    [InlineData("work")]
    [InlineData("go-to-work")]
    [InlineData("do-my-work")]
    public void Usage_is_still_printed_without_a_key(string command)
    {
        Assert.False(LoopKey.Refuses(command, ["-h"], Keyed(key: "")));
        Assert.False(LoopKey.Refuses(command, ["--help"], Keyed(key: "")));
    }

    [Theory]
    [InlineData("board")]
    [InlineData("show")]
    [InlineData("queue")]
    [InlineData("next")]
    [InlineData("runners")]
    [InlineData("recuse")]
    [InlineData("standby")]
    public void Nothing_but_a_loop_is_refused_without_a_key(string command)
    {
        Assert.False(LoopKey.Refuses(command, ["AER-1"], Keyed(key: "")));
    }

    [Fact]
    public void The_refusal_is_one_sentence_naming_hatch_config()
    {
        Assert.Contains("`hatch config`", LoopKey.Refusal);
        Assert.DoesNotContain('\n', LoopKey.Refusal);
    }

    // ---- NameAsync ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Without_a_key_there_is_no_name_to_read_and_nothing_is_asked(string key)
    {
        using var wire = new Wire();

        Assert.Equal("", await LoopKey.NameAsync(Keyed(key), default, wire));
        Assert.Empty(wire.Calls);
    }

    [Fact]
    public async Task With_a_key_the_name_is_the_one_me_answers()
    {
        using var wire = new Wire();
        wire.Json("GET", "/api/me", new MeDto("key", "Riker", null, true, false, false));

        Assert.Equal("Riker", await LoopKey.NameAsync(Keyed(), default, wire));
        Assert.Single(wire.To("GET", "/api/me"));
        Assert.Single(wire.Calls);
    }

    [Fact]
    public async Task A_caller_that_is_not_a_key_has_no_name_to_run_as()
    {
        using var wire = new Wire();
        wire.Json("GET", "/api/me", new MeDto("local", "Somebody", null, true, false, false));

        Assert.Null(await LoopKey.NameAsync(Keyed(), default, wire));
    }

    [Fact]
    public async Task A_failed_read_has_no_name_either()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/me", HttpStatusCode.InternalServerError);

        Assert.Null(await LoopKey.NameAsync(Keyed(), default, wire));
    }

    // ---- NameAsync, waiting for the board ----

    private static readonly MeDto AKey = new("key", "Riker", null, true, false, false);

    /// <summary>Runs the read on a fake clock, moving it on each time the read is waiting.</summary>
    private static async Task<string?> ReadWaiting(
        Wire wire, FakeTimeProvider clock, List<string> said, int outages)
    {
        var read = LoopKey.NameAsync(Keyed(), default, wire, clock, said.Add, waits: true);
        for (var i = 0; i < outages && !read.IsCompleted; i++)
        {
            // Let the read reach its delay before the clock moves.
            for (var spin = 0; spin < 200 && wire.Calls.Count <= i; spin++) await Task.Delay(5);
            await Task.Delay(20);
            clock.Advance(LoopKey.AskAgain);
        }

        return await read.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_board_answering_502_is_asked_again_until_it_answers()
    {
        using var wire = new Wire();
        wire.Once("GET", "/api/me", HttpStatusCode.BadGateway);
        wire.Json("GET", "/api/me", AKey);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var said = new List<string>();

        Assert.Equal("Riker", await ReadWaiting(wire, clock, said, outages: 1));

        Assert.Equal(2, wire.To("GET", "/api/me").Count);
        var line = Assert.Single(said);
        Assert.Contains("not answering", line);
        Assert.Contains("asking again", line);
        Assert.DoesNotContain("key", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_board_that_is_down_for_several_asks_is_announced_once()
    {
        using var wire = new Wire();
        wire.Once("GET", "/api/me", HttpStatusCode.ServiceUnavailable);
        wire.Once("GET", "/api/me", HttpStatusCode.GatewayTimeout);
        wire.Once("GET", "/api/me", HttpStatusCode.BadGateway);
        wire.Json("GET", "/api/me", AKey);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var said = new List<string>();

        Assert.Equal("Riker", await ReadWaiting(wire, clock, said, outages: 3));

        Assert.Equal(4, wire.To("GET", "/api/me").Count);
        Assert.Single(said);
    }

    [Fact]
    public async Task A_board_with_no_connection_is_asked_again_until_it_answers()
    {
        using var wire = new Wire();
        wire.Json("GET", "/api/me", AKey);
        var refused = new RefusesOnce(wire);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var said = new List<string>();

        var read = LoopKey.NameAsync(Keyed(), default, refused, clock, said.Add, waits: true);
        for (var spin = 0; spin < 200 && refused.Tries < 1; spin++) await Task.Delay(5);
        await Task.Delay(20);
        clock.Advance(LoopKey.AskAgain);

        Assert.Equal("Riker", await read.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(2, refused.Tries);
        var line = Assert.Single(said);
        Assert.Contains("not answering", line);
        Assert.DoesNotContain("key", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_key_the_board_refuses_ends_the_read_at_once()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/me", HttpStatusCode.Unauthorized);
        var said = new List<string>();

        Assert.Null(await LoopKey.NameAsync(
            Keyed(), default, wire, new FakeTimeProvider(DateTimeOffset.UtcNow), said.Add, waits: true));

        Assert.Single(wire.To("GET", "/api/me"));
        Assert.Contains("not accepted", Assert.Single(said));
    }

    [Fact]
    public async Task A_cancel_while_the_board_is_down_ends_the_wait()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/me", HttpStatusCode.BadGateway);
        using var cancel = new CancellationTokenSource();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var said = new List<string>();

        var read = LoopKey.NameAsync(Keyed(), cancel.Token, wire, clock, said.Add, waits: true);
        for (var spin = 0; spin < 200 && said.Count == 0; spin++) await Task.Delay(5);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Without_waits_a_board_that_is_down_has_no_name_and_is_asked_once()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/me", HttpStatusCode.BadGateway);
        var said = new List<string>();

        Assert.Null(await LoopKey.NameAsync(Keyed(), default, wire, say: said.Add));

        Assert.Single(wire.To("GET", "/api/me"));
        Assert.Empty(said);
    }

    /// <summary>Fails the first call as a dropped connection, then hands on to the real stub.</summary>
    private sealed class RefusesOnce(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Tries { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (++Tries == 1)
                throw new HttpRequestException(HttpRequestError.ConnectionError, "connection refused");

            return base.SendAsync(request, ct);
        }
    }
}
