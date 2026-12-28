using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="PartWatch.JudgeAsync"/>: the one place that says whether the board's
/// part has stopped, rule by rule, the first that holds winning.
/// </summary>
public class PartWatchTests
{
    private static readonly DateTimeOffset Now = AttentionControllerTests.Now;

    // ---- Rule 1: off is not stopped ----

    [Fact]
    public async Task WithNoPartRow_ThePartIsOff_AndNotStopped()
    {
        var b = await Board.NewAsync(withPart: false);
        b.H.Time.Advance(TimeSpan.FromHours(5));

        Assert.Equal(new PartStateDto(false, false, null, null, null), await b.JudgeAsync());
    }

    [Fact]
    public async Task WithNoRunnerNamed_ThePartIsOff_AndNotStopped_HoweverLongSinceItLooked()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now.AddDays(-1));
        await b.PartAsync(p => p.ApiKeyId = null);
        b.H.Time.Advance(TimeSpan.FromHours(5));

        var state = await b.JudgeAsync();

        Assert.False(state.On);
        Assert.False(state.Stopped);
        Assert.Null(state.Why);
    }

    // ---- Rule 2: the runner is gone ----

    [Fact]
    public async Task ARevokedRunner_StopsThePart_BeforeAnythingElseIsAsked()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now);
        Assert.False((await b.JudgeAsync()).Stopped);

        Assert.True(await b.H.Keys.RevokeApiKeyAsync(b.Runner.Id, default));

        var state = await b.JudgeAsync();
        Assert.Equal((true, true, "its runner is gone"), (state.On, state.Stopped, state.Why));
    }

    [Fact]
    public async Task ARunnerWhoseKeyIsNoLongerThere_StopsThePart()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now);
        await b.PartAsync(p => p.ApiKeyId = Guid.NewGuid());

        Assert.Equal("its runner is gone", (await b.JudgeAsync()).Why);
    }

    // ---- Rule 3: the job has stopped looking ----

    [Fact]
    public async Task ALook_TwoMinutesFiftyNineOld_IsNotStopped_AndThreeMinutesOneIs()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now);

        b.H.Time.Advance(TimeSpan.FromSeconds(179));
        Assert.False((await b.JudgeAsync()).Stopped);

        b.H.Time.Advance(TimeSpan.FromSeconds(2));
        var state = await b.JudgeAsync();
        Assert.True(state.Stopped);
        Assert.Equal("the job has not looked for 3 minutes", state.Why);
        Assert.Equal(Now, state.LastLookAt);
    }

    [Fact]
    public async Task ALookThatMadeAPass_IsALook()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now.AddHours(-1));
        b.H.Time.Advance(TimeSpan.FromMinutes(10));
        await b.PassAsync(Now.AddMinutes(9), ended: true);

        var state = await b.JudgeAsync();

        Assert.False(state.Stopped);
        Assert.Equal(Now.AddMinutes(9), state.LastLookAt);
        Assert.Equal(Now.AddMinutes(9), state.LastPassAt);
    }

    [Fact]
    public async Task APartJustSwitchedOn_IsGivenItsMinutes_ThoughItsLastLookIsOld()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now);
        b.H.Time.Advance(TimeSpan.FromHours(1));
        await b.PartAsync(p => p.OnSince = b.H.Time.GetUtcNow());

        b.H.Time.Advance(TimeSpan.FromSeconds(179));
        Assert.False((await b.JudgeAsync()).Stopped);

        b.H.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.True((await b.JudgeAsync()).Stopped);
    }

    [Fact]
    public async Task AServerJustStarted_IsGivenItsMinutes_ThoughTheLastLookIsOld()
    {
        var b = await Board.NewAsync();
        await b.LookedAsync(Now);
        b.H.Time.Advance(TimeSpan.FromHours(1));
        var started = new GooseWatch(b.H.Time);

        b.H.Time.Advance(TimeSpan.FromSeconds(179));
        Assert.False((await b.JudgeAsync(started)).Stopped);

        b.H.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.True((await b.JudgeAsync(started)).Stopped);
    }

    // ---- Rule 4: a pass has been due and no runner finished one ----

    [Fact]
    public async Task APartWithARecentLook_AndAnOldLastPass_IsNotStopped()
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now.AddDays(-2), ended: true);
        b.H.Time.Advance(TimeSpan.FromDays(2));
        await b.LookedAsync(b.H.Time.GetUtcNow());

        var state = await b.JudgeAsync();

        Assert.False(state.Stopped);
        Assert.Null(state.Why);
        Assert.Equal(Now.AddDays(-2), state.LastPassAt);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public async Task ALostPass_StopsThePart_OnceItIsThirtyMinutesOld_WithNoneFinishedSince(int minutes, bool stopped)
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now, lost: true);
        b.H.Time.Advance(TimeSpan.FromMinutes(minutes));
        await b.LookedAsync(b.H.Time.GetUtcNow());

        var state = await b.JudgeAsync();

        Assert.Equal(stopped, state.Stopped);
        Assert.Equal(
            stopped ? "no runner has finished a pass in 30 minutes - it may be too old or cannot take one" : null,
            state.Why);
    }

    [Fact]
    public async Task AnOpenPass_ThirtyMinutesOld_StopsThePart_Too()
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now);
        b.H.Time.Advance(TimeSpan.FromMinutes(30));
        await b.LookedAsync(b.H.Time.GetUtcNow());

        Assert.True((await b.JudgeAsync()).Stopped);
    }

    [Theory]
    [InlineData(EfHatchPartPass.Done)]
    [InlineData(EfHatchPartPass.Refused)]
    [InlineData(EfHatchPartPass.Failed)]
    public async Task APassAFinishedPassFollows_DoesNotStopThePart(string outcome)
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now.AddMinutes(-40), lost: true);
        await b.PassAsync(Now.AddMinutes(-20), outcome: outcome);
        await b.LookedAsync(Now);

        Assert.False((await b.JudgeAsync()).Stopped);
    }

    [Fact]
    public async Task AFinishedPass_BeforeALostOne_DoesNotClearIt()
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now.AddMinutes(-60), outcome: EfHatchPartPass.Done);
        await b.PassAsync(Now.AddMinutes(-40), lost: true);
        await b.LookedAsync(Now);

        Assert.True((await b.JudgeAsync()).Stopped);
    }

    [Fact]
    public async Task ALostPass_FromBeforeTheRunnerWasChanged_IsNotTheNewRunnersToAnswerFor()
    {
        var b = await Board.NewAsync();
        await b.PassAsync(Now.AddMinutes(-40), lost: true);
        await b.PartAsync(p => p.OnSince = Now.AddMinutes(-10));
        await b.LookedAsync(Now);

        Assert.False((await b.JudgeAsync()).Stopped);

        // One the new runner was made for, and has not taken, does count.
        await b.PassAsync(Now.AddMinutes(-9), lost: true);
        b.H.Time.Advance(TimeSpan.FromMinutes(21));
        await b.LookedAsync(b.H.Time.GetUtcNow());
        Assert.True((await b.JudgeAsync()).Stopped);
    }

    // ---- the harness ----

    private sealed class Board
    {
        public required AttentionControllerTests.Harness H { get; init; }
        public required EfApiKey Runner { get; init; }
        private long partId;

        public static async Task<Board> NewAsync(bool withPart = true)
        {
            var h = await AttentionControllerTests.NewAsync();
            var runner = await h.AddKeyAsync("part-runner");
            var board = new Board { H = h, Runner = runner };
            if (withPart)
            {
                var part = new EfHatchPart
                {
                    Name = EfHatchPart.Board, ApiKeyId = runner.Id, GlanceModel = "small", LookModel = "large",
                };
                h.Db.Parts.Add(part);
                await h.Db.SaveChangesAsync();
                board.partId = part.Id;
            }

            return board;
        }

        public Task<PartStateDto> JudgeAsync(GooseWatch? watch = null) =>
            PartWatch.JudgeAsync(H.Db, H.Keys, watch ?? H.Watch, H.Time.GetUtcNow(), default);

        public async Task PartAsync(Action<EfHatchPart> with)
        {
            with(await H.Db.Parts.SingleAsync());
            await H.Db.SaveChangesAsync();
        }

        public async Task LookedAsync(DateTimeOffset at)
        {
            H.Db.PartLooks.Add(new EfHatchPartLook { PartId = partId, FirstAt = at, LastAt = at, Looks = 1 });
            await H.Db.SaveChangesAsync();
        }

        /// <summary>A pass made at <paramref name="at"/>: open, or ended <paramref name="outcome"/>, or lost.</summary>
        public async Task PassAsync(DateTimeOffset at, bool ended = false, bool lost = false, string? outcome = null)
        {
            outcome ??= lost ? EfHatchPartPass.Lost : ended ? EfHatchPartPass.Done : null;
            H.Db.PartPasses.Add(new EfHatchPartPass
            {
                PartId = partId, CreatedAt = at, Head = "head\n", GlanceText = "head\ntext  \n\n", NotebookBefore = "[]",
                EndedAt = outcome is null ? null : at.AddMinutes(1), Outcome = outcome,
            });
            await H.Db.SaveChangesAsync();
        }
    }
}
