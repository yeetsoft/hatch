using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Cli.Tests;

/// <summary>
/// The one branch every call takes before it is made: a key present is a
/// credential, a key absent is a name - and the 401 that comes back says which
/// of the two happened.
/// </summary>
public sealed class HatchClientTests
{
    private static Settings Settings(string key, int retrySeconds = 90) =>
        new() { Base = "https://hatch.example", Key = key, HeartbeatSeconds = 0, RetrySeconds = retrySeconds };

    /// <summary>
    /// Advances a fake clock far enough, and often enough, for whatever backoff
    /// a call under test is waiting on to resolve - real milliseconds spent
    /// polling so the call's own seconds never have to be.
    /// </summary>
    private static Task DriveAsync(FakeTimeProvider clock, Task sending) =>
        ClockDriver.DriveAsync(clock, sending, TimeSpan.FromSeconds(15));

    /// <summary>
    /// A key is the caller's whole identity, name included: a bearer, and nothing
    /// else naming a runner goes with it.
    /// </summary>
    [Fact]
    public async Task A_key_is_sent_as_a_bearer_and_nothing_else_names_the_caller()
    {
        using var wire = new HeaderWire();
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.True(client.Keyed);
        Assert.Equal("Bearer hatch_ak_test", wire.Authorization);
        Assert.Empty(wire.HatchHeaders);
    }

    [Fact]
    public async Task No_key_sends_no_authorization_and_names_nobody()
    {
        using var wire = new HeaderWire();
        using var client = new HatchClient(Settings(""), wire);

        await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.False(client.Keyed);
        Assert.Null(wire.Authorization);
        Assert.Empty(wire.HatchHeaders);
    }

    [Fact]
    public async Task A_conversation_rides_as_a_header_on_every_call_including_the_quiet_ones()
    {
        var turn = Guid.NewGuid();
        using var wire = new HeaderWire();
        using var client = new HatchClient(Settings("hatch_ak_test"), wire, conversation: turn);

        await client.Send(HttpMethod.Get, "/api/board", null, default);
        Assert.Equal(turn.ToString(), wire.Conversation);
        Assert.Empty(wire.HatchHeaders);

        await client.Quiet().Send(HttpMethod.Get, "/api/board", null, default);
        Assert.Equal(turn.ToString(), wire.Conversation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("conv-7")]
    public async Task A_variable_that_is_unset_or_not_a_guid_sends_no_conversation(string? value)
    {
        using var wire = new HeaderWire();
        using var client = new HatchClient(Settings("hatch_ak_test"), wire, conversation: HatchClient.ConversationFrom(value));

        await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.Null(wire.Conversation);
    }

    [Fact]
    public void A_guid_in_the_variable_is_read_and_trimmed()
    {
        var turn = Guid.NewGuid();
        Assert.Equal(turn, HatchClient.ConversationFrom($" {turn} "));
    }

    /// <summary>
    /// A profile that names an origin and no key, over a per-user file that has
    /// one: the key is not the profile's, so it is not sent.
    /// </summary>
    [Fact]
    public async Task A_profile_origin_with_no_key_sends_no_authorization_and_names_nobody()
    {
        var temp = Directory.CreateTempSubdirectory("hatch-client-").FullName;
        try
        {
            var profile = Path.Combine(temp, "profile.config");
            var user = Path.Combine(temp, "user.config");
            File.WriteAllLines(profile, ["HATCH_BASE=https://hatch.example"]);
            File.WriteAllLines(user, ["HATCH_KEY=hatch_ak_mine"]);

            Assert.True(Hatch.Cli.Settings.TryLoad(
                null, new Dictionary<string, string?>(), out var loaded, out _, user, profile));

            using var wire = new HeaderWire();
            using var client = new HatchClient(loaded, wire);

            await client.Send(HttpMethod.Get, "/api/board", null, default);

            Assert.False(client.Keyed);
            Assert.Null(wire.Authorization);
            Assert.Empty(wire.HatchHeaders);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public async Task A_key_of_only_spaces_is_no_key()
    {
        using var wire = new HeaderWire();
        using var client = new HatchClient(Settings("   "), wire);

        await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.False(client.Keyed);
        Assert.Null(wire.Authorization);
        Assert.Empty(wire.HatchHeaders);
    }

    // ---- the two 401s ----

    /// <summary>
    /// A key that was refused is a key to go and look at: minted, not revoked,
    /// copied whole?
    /// </summary>
    [Fact]
    public async Task A_401_against_a_key_that_was_sent_says_the_key_was_not_accepted()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/board", HttpStatusCode.Unauthorized);
        using var client = new HatchClient(Settings("hatch_ak_wrong"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/board", default));

        Assert.Contains("401 - the key was not accepted", thrown.Message);
    }

    /// <summary>
    /// No credential was sent, so nothing was rejected: this Hatch has its wall
    /// up and wants one. Said plainly, because "the key was not accepted" would
    /// send somebody looking at a key they never set.
    /// </summary>
    [Fact]
    public async Task A_401_against_no_key_at_all_says_the_wall_is_on_and_names_config()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/board", HttpStatusCode.Unauthorized);
        using var client = new HatchClient(Settings(""), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/board", default));

        Assert.Contains("no key was sent and this Hatch has its wall on", thrown.Message);
        Assert.Contains("hatch config", thrown.Message);
        Assert.DoesNotContain("./scripts/hatch.sh", thrown.Message);
        Assert.DoesNotContain("the key was not accepted", thrown.Message);
    }

    /// <summary>
    /// A 403 is the other way round: the key worked, and the route is not one it
    /// may take.
    /// </summary>
    [Fact]
    public async Task A_403_is_the_key_working_and_the_route_being_refused()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/playbooks", HttpStatusCode.Forbidden);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/playbooks", default));

        Assert.Contains("403 - the key is good and this route is not one it may take", thrown.Message);
    }

    /// <summary>
    /// A role-gate code the fixed hint does not cover prints as itself, so a
    /// person short of the role the route asks for is told that, not sent
    /// looking at a key that was never the problem.
    /// </summary>
    [Fact]
    public async Task A_403_role_gate_code_the_hint_does_not_cover_prints_the_code()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/playbooks", HttpStatusCode.Forbidden, "{\"error\":\"not_admin\"}");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/playbooks", default));

        Assert.Equal("hatch: 403 - not_admin", thrown.Message);
    }

    /// <summary>
    /// HA-3020: a route of Peck's, asked while Peck is off, says what a browser
    /// is told. <c>hatch api</c> prints a refusal through the same words.
    /// </summary>
    [Fact]
    public async Task A_403_for_Peck_being_off_prints_the_sentence()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/lists", HttpStatusCode.Forbidden, "{\"error\":\"Peck is off; an admin can turn it on in Settings\"}");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<IReadOnlyList<ListDto>>("/api/lists", default));

        Assert.Equal("hatch: 403 - Peck is off; an admin can turn it on in Settings", thrown.Message);
    }

    /// <summary>
    /// The one code that really is a key refusal still gets the fixed
    /// sentence, in place of the code rather than beside it.
    /// </summary>
    [Fact]
    public async Task A_403_key_not_accepted_keeps_the_fixed_sentence()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/playbooks", HttpStatusCode.Forbidden, "{\"error\":\"key_not_accepted\"}");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/playbooks", default));

        Assert.Equal("hatch: 403 - the key is good and this route is not one it may take (CLAUDE.md).", thrown.Message);
    }

    /// <summary>
    /// A plain-sentence refusal - a protected-column move, an owner-only
    /// setting - prints the sentence the API gave, unchanged.
    /// </summary>
    [Fact]
    public async Task A_403_plain_sentence_prints_the_sentence()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/playbooks", HttpStatusCode.Forbidden,
            "only an owner or approver of AER may move work into \"approved\"");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/playbooks", default));

        Assert.Equal(
            "hatch: 403 - only an owner or approver of AER may move work into \"approved\"",
            thrown.Message);
    }

    /// <summary>
    /// An empty body against a Hatch with its wall off still prints a fixed
    /// sentence, and the wording does not blame a key that was never sent.
    /// </summary>
    [Fact]
    public async Task A_403_with_an_empty_body_and_no_key_sent_does_not_blame_a_key()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/playbooks", HttpStatusCode.Forbidden);
        using var client = new HatchClient(Settings(""), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<BoardDto>("/api/playbooks", default));

        Assert.Contains("403 -", thrown.Message);
        Assert.DoesNotContain("the key is good", thrown.Message);
    }

    // ---- HA-116: a minute of Hatch not answering costs nothing ----

    /// <summary>A read may always ask again - nothing is lost by asking twice.</summary>
    [Fact]
    public async Task A_GET_retries_through_two_refused_connections_then_a_503_and_answers()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var wire = new FlakyWire(
            [FlakyWire.Failure.Refused, FlakyWire.Failure.Refused, FlakyWire.Failure.Bad503]);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire, clock);

        var sending = client.Send(HttpMethod.Get, "/api/board", null, default);
        await DriveAsync(clock, sending);
        var answer = await sending;

        Assert.True(answer.Ok);
        Assert.Equal(4, wire.Attempts);
    }

    /// <summary>
    /// A refused connection never reached anything, so a POST may ask again too -
    /// the idempotency rule is about the answer, not the verb's own safety.
    /// </summary>
    [Fact]
    public async Task A_POST_retries_through_a_refused_connection_and_answers()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var wire = new FlakyWire([FlakyWire.Failure.Refused]);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire, clock);

        var sending = client.Send(
            HttpMethod.Post, "/api/issues/AER-1/claim", new ClaimRequest("test:/checkout"), default);
        await DriveAsync(clock, sending);
        var answer = await sending;

        Assert.True(answer.Ok);
        Assert.Equal(2, wire.Attempts);
    }

    /// <summary>
    /// A 504 is a proxy saying the app itself took the request and then went
    /// quiet - it might already have done what was asked, so a POST does not
    /// risk asking again.
    /// </summary>
    [Fact]
    public async Task A_POST_is_not_retried_after_a_504()
    {
        using var wire = new FlakyWire([FlakyWire.Failure.Bad504]);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var answer = await client.Send(
            HttpMethod.Post, "/api/issues/AER-1/claim", new ClaimRequest("test:/checkout"), default);

        Assert.Equal(HttpStatusCode.GatewayTimeout, answer.Status);
        Assert.Equal(1, wire.Attempts);
    }

    /// <summary>
    /// A timeout is ambiguous - the request went out and nobody knows what
    /// happened to it - so it is treated as "may have arrived" and a POST ends
    /// the call rather than risk a second write.
    /// </summary>
    [Fact]
    public async Task A_POST_is_not_retried_after_a_timeout()
    {
        using var wire = new FlakyWire([FlakyWire.Failure.TimedOut]);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var answer = await client.Send(
            HttpMethod.Post, "/api/issues/AER-1/claim", new ClaimRequest("test:/checkout"), default);

        Assert.Null(answer.Status);
        Assert.Equal(1, wire.Attempts);
    }

    /// <summary>A claim reads a 409 as an answer, not a fault - and never retries it.</summary>
    [Fact]
    public async Task A_409_is_a_real_answer_and_is_never_retried()
    {
        using var wire = new Wire();
        wire.Reply("POST", "/api/issues/AER-1/claim", HttpStatusCode.Conflict, "\"busy\"");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var answer = await client.Send(
            HttpMethod.Post, "/api/issues/AER-1/claim", new ClaimRequest("test:/checkout"), default);

        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Single(wire.To("POST", "/api/issues/AER-1/claim"));
    }

    /// <summary>A 500 is a real answer too, whatever the verb.</summary>
    [Fact]
    public async Task A_500_is_never_retried()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/board", HttpStatusCode.InternalServerError, "boom");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var answer = await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.Single(wire.To("GET", "/api/board"));
    }

    /// <summary>
    /// The window is spent in a fixed schedule - 1s, 2s, 4s, 8s, then every 10s -
    /// so a call that never gets an answer gives up once that schedule has spent
    /// the whole window, and says how long it waited.
    /// </summary>
    [Fact]
    public async Task When_the_window_runs_out_the_answer_and_the_refusal_say_how_long_it_waited()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var wire = new FlakyWire(Enumerable.Repeat(FlakyWire.Failure.Refused, 20));
        using var client = new HatchClient(Settings("hatch_ak_test", retrySeconds: 5), wire, clock);

        var sending = client.Send(HttpMethod.Get, "/api/board", null, default);
        await DriveAsync(clock, sending);
        var answer = await sending;

        Assert.False(answer.Ok);
        Assert.Equal(5, answer.WaitedSeconds);

        var reading = client.GetAsync<BoardDto>("/api/board", default);
        var thrown = await Assert.ThrowsAsync<HatchException>(async () =>
        {
            await DriveAsync(clock, reading);
            await reading;
        });

        Assert.Contains("could not reach https://hatch.example for 5s", thrown.Message);
    }

    /// <summary><c>0</c> is a valid window, and means exactly one attempt - not a wait of no time at all.</summary>
    [Fact]
    public async Task Retry_seconds_zero_means_exactly_one_attempt()
    {
        using var wire = new FlakyWire(Enumerable.Repeat(FlakyWire.Failure.Refused, 5));
        using var client = new HatchClient(Settings("hatch_ak_test", retrySeconds: 0), wire);

        var answer = await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.False(answer.Ok);
        Assert.Equal(1, wire.Attempts);
    }

    /// <summary>
    /// Said once, at the first retry, and not again however many follow - a
    /// heartbeat is not weather report, and neither is a call somebody is
    /// waiting on.
    /// </summary>
    [Fact]
    public async Task The_waiting_callback_fires_once_per_call_not_once_per_attempt()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var wire = new FlakyWire(
            [FlakyWire.Failure.Refused, FlakyWire.Failure.Refused, FlakyWire.Failure.Refused]);
        var said = new List<string>();
        using var client = new HatchClient(Settings("hatch_ak_test"), wire, clock, said.Add);

        var sending = client.Send(HttpMethod.Get, "/api/board", null, default);
        await DriveAsync(clock, sending);
        var answer = await sending;

        Assert.True(answer.Ok);
        Assert.Single(said);
        Assert.Contains("hatch.example", said[0], StringComparison.Ordinal);
        Assert.Contains("90s", said[0], StringComparison.Ordinal);
    }

    // ---- The catch-all, and a structured body's own sentence ----

    /// <summary>
    /// The WIP <c>409</c>'s <c>{ error, load, limit }</c> prints as the
    /// sentence alone, not the JSON it arrived as.
    /// </summary>
    [Fact]
    public async Task A_409_carrying_error_load_and_limit_prints_the_sentence_and_not_the_json()
    {
        using var wire = new Wire();
        wire.Reply(
            "POST", "/api/issues/AER-1/move", HttpStatusCode.Conflict,
            """{"error":"the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it","load":2,"limit":2}""");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.PostAsync<IssueDto>(
                "/api/issues/AER-1/move", new IssueMoveRequest(2, null, null), default));

        Assert.Equal("hatch: 409 - the WIP section is full - 2 of 2 stories, bugs, and work tickets are in it", thrown.Message);
    }

    /// <summary>A bare-string 409, as every other refusal in the house still is, prints exactly as before.</summary>
    [Fact]
    public async Task A_bare_string_409_prints_as_before()
    {
        using var wire = new Wire();
        wire.Reply("POST", "/api/issues/AER-1/move", HttpStatusCode.Conflict, "\"AER-1 is in Done now - nothing moved\"");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.PostAsync<IssueDto>(
                "/api/issues/AER-1/move", new IssueMoveRequest(2, null, null), default));

        Assert.Equal("hatch: 409 - \"AER-1 is in Done now - nothing moved\"", thrown.Message);
    }

    /// <summary>
    /// A write's refusal is already handled above the deserialise - what is left
    /// unguarded is a 2xx whose body is not what the caller asked for, the way
    /// <see cref="GetAsync{T}"/> already guards its own read.
    /// </summary>
    [Fact]
    public async Task A_2xx_body_that_is_not_the_write_s_answer_is_a_HatchException_and_not_a_crash()
    {
        using var wire = new Wire();
        wire.Reply("POST", "/api/issues/AER-1/move", HttpStatusCode.OK, "not json at all");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.PostAsync<IssueDto>(
                "/api/issues/AER-1/move", new IssueMoveRequest(2, null, null), default));

        Assert.Contains("IssueDto", thrown.Message);
    }

    /// <summary>
    /// A connection that never happened is a different thing from a refusal, and
    /// every caller treats it as one - the difference matters most to the
    /// heartbeat, where one is a lost lease and the other is a minute of bad
    /// network.
    /// </summary>
    [Fact]
    public async Task An_origin_that_did_not_answer_is_a_null_status_and_not_a_code()
    {
        // RetrySeconds: 0 - this is about what a connection failure maps to,
        // not about the retry loop, which HA-116's own tests above cover.
        using var client = new HatchClient(
            Settings("hatch_ak_test", retrySeconds: 0), new DeadWire());

        var answer = await client.Send(HttpMethod.Get, "/api/board", null, default);

        Assert.Null(answer.Status);
        Assert.False(answer.Ok);
    }

    /// <summary>
    /// The trimmed binary has reflection-based serialization switched off, so
    /// every wire record has to be in the generated table. One that is not says
    /// so by name rather than coming back empty.
    /// </summary>
    [Fact]
    public async Task A_record_nobody_registered_refuses_by_naming_itself()
    {
        using var wire = new Wire();
        wire.Reply("GET", "/api/board", HttpStatusCode.OK, "{}");
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var thrown = await Assert.ThrowsAsync<HatchException>(
            () => client.GetAsync<UnregisteredDto>("/api/board", default));

        Assert.Contains("UnregisteredDto is not registered in HatchJson", thrown.Message);
    }

    /// <summary>
    /// <c>WorkRepositoryDto</c> has no <c>[JsonSerializable]</c> of its own -
    /// it rides inside the already-registered <c>WorkDto</c>, and the
    /// generator produces metadata for everything reachable from a registered
    /// root. Proved by demonstration rather than by adding a registration
    /// nothing would ever call.
    /// </summary>
    [Fact]
    public async Task A_dispatches_repositories_ride_through_the_trimmed_client_with_no_registration_of_their_own()
    {
        using var wire = new Wire();
        wire.Json("GET", "/api/work/AER-1", Fixtures.Work(
            "AER-1",
            repositories: [Fixtures.Repository("https://example.com/o/r", primary: true, matchedRemote: "https://example.com/o/r")]));
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);

        var work = await client.GetAsync<WorkDto>("/api/work/AER-1", default);

        var repo = Assert.Single(work!.Repositories);
        Assert.Equal("https://example.com/o/r", repo.Remote);
        Assert.True(repo.Primary);
        Assert.Equal("https://example.com/o/r", repo.MatchedRemote);
    }

    // ---- HA-2632: the keyed download ----

    /// <summary>The header and the hash come back, and the bytes land on disk.</summary>
    [Fact]
    public async Task A_download_reads_the_revision_header_and_hashes_what_it_wrote()
    {
        var temp = Directory.CreateTempSubdirectory("hatch-download-").FullName;
        try
        {
            var destination = Path.Combine(temp, "hatch.exe");
            var bytes = "a build"u8.ToArray();
            using var wire = new DownloadWire(HttpStatusCode.OK, bytes, revision: new string('b', 40));
            using var client = new HatchClient(Settings("hatch_ak_test"), wire);

            var download = await client.DownloadAsync("/api/runner/download/win-x64", destination, default);

            Assert.True(download.Ok);
            Assert.Equal(new string('b', 40), download.Revision);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), download.Sha256);
            Assert.Equal(bytes.Length, download.Bytes);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    /// <summary>
    /// An absolute URL, a protocol-relative one, a traversal and a route that
    /// is not this one - none of them is a runner download, and none of them
    /// is ever sent, because a key goes out with every request this client
    /// makes.
    /// </summary>
    [Theory]
    [InlineData("https://other.example/api/runner/download/x")]
    [InlineData("//other.example/api/runner/download/x")]
    [InlineData("/api/runner/download/../x")]
    [InlineData("/api/runner/download/..")]
    [InlineData("/api/board")]
    public async Task A_path_outside_the_download_prefix_sends_nothing(string path)
    {
        using var wire = new DownloadWire(HttpStatusCode.OK, "x"u8.ToArray());
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);
        var destination = Path.Combine(Path.GetTempPath(), $"hatch-download-{Guid.NewGuid()}");

        var download = await client.DownloadAsync(path, destination, default);

        Assert.False(download.Ok);
        Assert.Empty(wire.Requested);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public async Task A_404_download_is_a_failure()
    {
        using var wire = new DownloadWire(HttpStatusCode.NotFound);
        using var client = new HatchClient(Settings("hatch_ak_test"), wire);
        var destination = Path.Combine(Path.GetTempPath(), $"hatch-download-{Guid.NewGuid()}");

        var download = await client.DownloadAsync("/api/runner/download/win-x64", destination, default);

        Assert.False(download.Ok);
        Assert.Equal(HttpStatusCode.NotFound, download.Status);
        Assert.False(File.Exists(destination));
    }

    /// <summary>A connection that dies mid-body is a failure, not a crash and not a partial success.</summary>
    [Fact]
    public async Task A_dropped_body_is_a_failure()
    {
        var temp = Directory.CreateTempSubdirectory("hatch-download-").FullName;
        try
        {
            using var wire = new DownloadWire(HttpStatusCode.OK, "a build"u8.ToArray(), dropBody: true);
            using var client = new HatchClient(Settings("hatch_ak_test"), wire);

            var download = await client.DownloadAsync(
                "/api/runner/download/win-x64", Path.Combine(temp, "hatch.exe"), default);

            Assert.False(download.Ok);
            Assert.Null(download.Sha256);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public async Task A_download_sends_the_key()
    {
        var temp = Directory.CreateTempSubdirectory("hatch-download-").FullName;
        try
        {
            using var wire = new DownloadWire(HttpStatusCode.OK, "x"u8.ToArray());
            using var client = new HatchClient(Settings("hatch_ak_test"), wire);

            await client.DownloadAsync("/api/runner/download/win-x64", Path.Combine(temp, "hatch.exe"), default);

            Assert.Equal("Bearer hatch_ak_test", wire.AuthorizationSent);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    private sealed record UnregisteredDto(string Nothing);

    /// <summary>A wire that keeps the headers it was called with, and answers nothing much.</summary>
    private sealed class HeaderWire : HttpMessageHandler
    {
        public string? Authorization { get; private set; }

        /// <summary>Every <c>X-Hatch-</c> header sent - none, now that a call names nobody but its key.</summary>
        public IReadOnlyList<string> HatchHeaders { get; private set; } = [];

        /// <summary>The <c>Hatch-Conversation</c> header sent, or null.</summary>
        public string? Conversation { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Authorization = request.Headers.Authorization?.ToString();
            Conversation = request.Headers.TryGetValues(HatchClient.ConversationHeader, out var turn) ? string.Join(",", turn) : null;
            HatchHeaders = request.Headers
                .Select(header => header.Key)
                .Where(name => name.StartsWith("X-Hatch-", StringComparison.OrdinalIgnoreCase))
                .ToList();

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    /// <summary>An origin that is not there.</summary>
    private sealed class DeadWire : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("connection refused");
    }

    /// <summary>
    /// An origin that fails a scripted number of times, in a scripted way,
    /// before it starts answering normally - what proves the retry loop asks
    /// again, and that it stops asking once it should.
    /// </summary>
    private sealed class FlakyWire : HttpMessageHandler
    {
        public enum Failure { Refused, Bad502, Bad503, Bad504, TimedOut }

        private readonly Queue<Failure> _failures;
        private readonly HttpStatusCode _thenCode;
        private readonly string _thenBody;

        public FlakyWire(IEnumerable<Failure> failures, HttpStatusCode thenCode = HttpStatusCode.OK, string thenBody = "{}")
        {
            _failures = new Queue<Failure>(failures);
            _thenCode = thenCode;
            _thenBody = thenBody;
        }

        /// <summary>Every request made, failures and the final answer both.</summary>
        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Attempts++;

            if (_failures.Count == 0)
                return Task.FromResult(new HttpResponseMessage(_thenCode)
                {
                    Content = new StringContent(_thenBody, Encoding.UTF8, "application/json"),
                });

            return _failures.Dequeue() switch
            {
                Failure.Refused => throw new HttpRequestException(
                    HttpRequestError.ConnectionError, "connection refused"),
                Failure.TimedOut => throw new TaskCanceledException(
                    "the request was canceled due to the configured HttpClient.Timeout"),
                Failure.Bad502 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)),
                Failure.Bad503 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
                Failure.Bad504 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout)),
                var other => throw new NotSupportedException(other.ToString()),
            };
        }
    }

    /// <summary>Answers one download, with the headers and body (or drop) a test asks for.</summary>
    private sealed class DownloadWire(HttpStatusCode status, byte[]? body = null, string? revision = null, bool dropBody = false)
        : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        public string? AuthorizationSent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requested.Add(request.RequestUri!.AbsolutePath);
            AuthorizationSent = request.Headers.Authorization?.ToString();

            var response = new HttpResponseMessage(status);
            if (body is not null)
                response.Content = new StreamContent(dropBody ? new DroppedStream(body) : new MemoryStream(body));
            if (revision is not null)
                response.Headers.TryAddWithoutValidation("Hatch-Revision", revision);

            return Task.FromResult(response);
        }
    }

    /// <summary>Hands back <paramref name="prefix"/> and then fails, as a connection that died mid-body would.</summary>
    private sealed class DroppedStream(byte[] prefix) : Stream
    {
        private int _sent;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_sent >= prefix.Length) throw new IOException("connection dropped");

            var take = Math.Min(count, prefix.Length - _sent);
            Array.Copy(prefix, _sent, buffer, offset, take);
            _sent += take;
            return take;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
