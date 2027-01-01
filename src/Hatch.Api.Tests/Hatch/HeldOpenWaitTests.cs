using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The wait every held-open route goes through (HA-4278), with no database. No case races a clock: a look
/// here answers at once, so the wait is asleep by the time the call returns, and what ends the sleep is the
/// test's own cancellation or signal.
/// </summary>
public class HeldOpenWaitTests
{
    private const string Gone = "gone";

    /// <summary>Longer than any wait may be, so a sleep of it ends only because something ended it.</summary>
    private static readonly TimeSpan Never = TimeSpan.FromSeconds(30);

    /// <summary>The bound on an answer that should come at once: far under <see cref="Never"/>, far over a slow machine's stall.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task AFinalFirstLook_AnswersAfterOneLook()
    {
        var looks = 0;

        var answer = await HeldOpenWait.UntilAsync(
            20, Never, Gone, null, () => Task.FromResult((true, $"look {++looks}")), CancellationToken.None);

        Assert.Equal(("look 1", 1), (answer, looks));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task AWaitOfNothing_AnswersItsOneLook_ThoughItIsNotFinal(int wait)
    {
        var looks = 0;

        var answer = await HeldOpenWait.UntilAsync(
            wait, Never, Gone, null, () => Task.FromResult((false, $"look {++looks}")), CancellationToken.None);

        Assert.Equal(("look 1", 1), (answer, looks));
    }

    [Fact]
    public async Task AWaitThatRunsOut_AnswersWhatItsLastLookFound()
    {
        var looks = 0;

        var answer = await HeldOpenWait.UntilAsync(
            1, Never, Gone, null, () => Task.FromResult((false, $"look {++looks}")), CancellationToken.None);

        // One look before the second of waiting and one after. A timer that fires a moment early adds a look, so not exactly two.
        Assert.True(looks >= 2, $"{looks} looks");
        Assert.Equal($"look {looks}", answer);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(ConversationsController.MaxWaitSeconds, ConversationsController.MaxWaitSeconds)]
    [InlineData(9999, ConversationsController.MaxWaitSeconds)]
    [InlineData(int.MaxValue, ConversationsController.MaxWaitSeconds)]
    public void AWait_IsHeldBetweenNothingAndTheCap(int asked, int held) =>
        Assert.Equal(TimeSpan.FromSeconds(held), HeldOpenWait.Limit(asked));

    // ---- a caller that goes away ----

    /// <summary>
    /// The cancellation lands on a look's statement. It comes back bare, or as the driver's own with the
    /// database's error inside it, or as a cancelled task's.
    /// </summary>
    [Theory]
    [InlineData("bare")]
    [InlineData("the driver's")]
    [InlineData("a task's")]
    public async Task ALookThatThrowsBecauseTheCallerWentAway_AnswersGone(string shape)
    {
        using var caller = new CancellationTokenSource();
        var looks = 0;

        var answer = await HeldOpenWait.UntilAsync(
            20, Never, Gone, null,
            async () =>
            {
                looks++;
                await caller.CancelAsync();
                throw shape switch
                {
                    "bare" => new OperationCanceledException(caller.Token),
                    "the driver's" => new OperationCanceledException("Query was cancelled", new InvalidOperationException("57014")),
                    _ => new TaskCanceledException(),
                };
            },
            caller.Token).WaitAsync(Patience);

        Assert.Equal((Gone, 1), (answer, looks));
    }

    [Fact]
    public async Task ACallerThatGoesAwayWhileTheWaitSleeps_AnswersGone()
    {
        using var caller = new CancellationTokenSource();
        var looks = 0;

        var wait = HeldOpenWait.UntilAsync(
            20, Never, Gone, null, () => Task.FromResult((false, $"look {++looks}")), caller.Token);
        Assert.False(wait.IsCompleted, "the wait answered a look that was not final");

        await caller.CancelAsync();

        Assert.Equal((Gone, 1), (await wait.WaitAsync(Patience), looks));
    }

    [Fact]
    public async Task ACallerThatGoesAwayBetweenALookAndItsSleep_AnswersGone()
    {
        using var caller = new CancellationTokenSource();

        var answer = await HeldOpenWait.UntilAsync(
            20, Never, Gone, null,
            () =>
            {
                // The look itself was answered, so nothing has thrown when the sleep begins.
                caller.Cancel();
                return Task.FromResult((false, "look"));
            },
            caller.Token).WaitAsync(Patience);

        Assert.Equal(Gone, answer);
    }

    [Fact]
    public async Task ACancellationTheCallerDidNotCause_IsThrownOn_AndSoIsAnyOtherFailure()
    {
        using var caller = new CancellationTokenSource();
        using var other = new CancellationTokenSource();
        await other.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => HeldOpenWait.UntilAsync(
            20, Never, Gone, null, () => ThrowsAsync(new OperationCanceledException(other.Token)), caller.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => HeldOpenWait.UntilAsync(
            20, Never, Gone, null, () => ThrowsAsync(new InvalidOperationException("boom")), caller.Token));

        // Once the caller has gone, what is not a cancellation is still not answered quietly.
        await caller.CancelAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => HeldOpenWait.UntilAsync(
            20, Never, Gone, null, () => ThrowsAsync(new InvalidOperationException("boom")), caller.Token));
    }

    // ---- the watch ----

    [Fact]
    public async Task AWatchThatCompletesDuringALook_BringsTheNextLookAtOnce()
    {
        var watches = new List<TaskCompletionSource>();
        var looks = 0;

        var answer = await HeldOpenWait.UntilAsync(
            20, Never, Gone,
            () =>
            {
                watches.Add(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
                return watches[^1].Task;
            },
            () =>
            {
                // The change lands while the first look reads. Its watch was taken before it, or there is none to complete.
                if (++looks == 1) watches[^1].SetResult();
                return Task.FromResult((looks == 2, $"look {looks}"));
            },
            CancellationToken.None).WaitAsync(Patience);

        Assert.Equal(("look 2", 2, 2), (answer, looks, watches.Count));
    }

    [Fact]
    public async Task AWatchThatCompletesWhileTheWaitSleeps_WakesIt()
    {
        var watch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var looks = 0;

        var wait = HeldOpenWait.UntilAsync(
            20, Never, Gone, () => watch.Task, () => Task.FromResult((++looks == 2, $"look {looks}")), CancellationToken.None);
        Assert.False(wait.IsCompleted, "the wait answered a look that was not final");

        watch.SetResult();

        Assert.Equal(("look 2", 2), (await wait.WaitAsync(Patience), looks));
    }

    private static async Task<(bool Final, string Answer)> ThrowsAsync(Exception failure)
    {
        await Task.Yield();
        throw failure;
    }
}
