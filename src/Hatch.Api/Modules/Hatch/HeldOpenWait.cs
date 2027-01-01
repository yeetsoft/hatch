using System.Diagnostics;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The wait of every action that holds its request open on purpose (<see cref="HeldOpenAttribute"/>): it
/// looks, and where the look does not settle the answer it sleeps and looks again, until the wait runs out.
/// </summary>
/// <remarks>
/// <para><b>It holds the only catch for a caller that goes away.</b> The request's token is cancelled at
/// whatever the wait is doing at that moment: sleeping, or sending a look's statement. Both come back as an
/// <see cref="OperationCanceledException"/>, a bare one or the driver's own with the database's error
/// inside it, and both are answered here with <c>gone</c>. An action that wrote its own loop caught the
/// sleep's and threw the statement's (HA-4278), so none writes one: a test reads the controllers and fails
/// for an action marked held open that does not wait through here.</para>
///
/// <para>Only the wait is covered. What an action checks ahead of it throws on a cancelled request, as any
/// other route does.</para>
/// </remarks>
internal static class HeldOpenWait
{
    /// <summary>
    /// Looks until a look is final or <paramref name="wait"/> seconds have passed, and returns the last
    /// look's answer, or <paramref name="gone"/> where the caller went away first.
    /// </summary>
    /// <param name="wait">The seconds the caller asked for, held to <see cref="Limit"/>.</param>
    /// <param name="every">How long to sleep between two looks.</param>
    /// <param name="gone">The answer for a caller that went away.</param>
    /// <param name="watch">
    /// Called before each look for a task that ends the sleep after it early, as <see cref="RunnerWake.Watch"/>
    /// gives. Null, or a null task, sleeps it out.
    /// </param>
    /// <param name="look">One look: whether it settles the answer, and the answer as it stands.</param>
    /// <param name="ct">The request's token.</param>
    public static async Task<T> UntilAsync<T>(
        int wait, TimeSpan every, T gone, Func<Task?>? watch, Func<Task<(bool Final, T Answer)>> look, CancellationToken ct)
    {
        var waited = Stopwatch.StartNew();
        var limit = Limit(wait);

        try
        {
            while (true)
            {
                // Taken before the look, so a change made during it ends the sleep at once and is not missed.
                var watched = watch?.Invoke();
                var (final, answer) = await look();

                var left = limit - waited.Elapsed;
                if (final || left <= TimeSpan.Zero) return answer;

                await PauseAsync(watched, left < every ? left : every, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return gone;
        }
    }

    /// <summary>
    /// How long a wait of <paramref name="wait"/> seconds may hold its request: none under zero, and at most
    /// <see cref="ConversationsController.MaxWaitSeconds"/> whatever was asked.
    /// </summary>
    internal static TimeSpan Limit(int wait) =>
        TimeSpan.FromSeconds(Math.Clamp(wait, 0, ConversationsController.MaxWaitSeconds));

    /// <summary>
    /// Sleeps <paramref name="span"/>, or until <paramref name="watched"/> completes (none where null),
    /// whichever is first. Throws <see cref="OperationCanceledException"/> once <paramref name="ct"/> is cancelled.
    /// </summary>
    private static async Task PauseAsync(Task? watched, TimeSpan span, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Task.Delay(span, stop.Token);
        await Task.WhenAny(watched ?? timer, timer);
        stop.Cancel();
        ct.ThrowIfCancellationRequested();
    }
}
