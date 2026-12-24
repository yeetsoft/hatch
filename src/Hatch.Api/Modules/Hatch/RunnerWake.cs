using System.Collections.Concurrent;

namespace Hatch.Api.Modules.Hatch;

/// <summary>What a runner's waiting request is waiting on.</summary>
public enum RunnerWaitKind
{
    /// <summary>A turn was queued: wakes <c>conversation-turns/next</c>.</summary>
    Turns,

    /// <summary>A takeover changed: wakes <c>conversation-turns/takeover</c>.</summary>
    Takeover,

    /// <summary>A part's pass is waiting to be taken: wakes <c>parts/passes/next</c>.</summary>
    Passes,
}

/// <summary>
/// Wakes a runner's long polls at once when this copy of the API changes what they wait on. A wait
/// still looks on a timer (<see cref="ConversationsController.RunnerPoll"/>), so a change made through another copy, or one
/// that forgot to signal, is seen at the next look and never lost.
/// </summary>
/// <remarks>
/// <para>A wait calls <see cref="Watch"/> <em>before</em> each look. A signal that lands during the
/// look has already completed the task it holds, so it is not missed. <see cref="Raise"/> is called
/// only after the write it announces has committed.</para>
///
/// <para>One small object per key and kind, kept for the life of the process.</para>
/// </remarks>
public sealed class RunnerWake
{
    private readonly ConcurrentDictionary<(Guid Key, RunnerWaitKind Kind), TaskCompletionSource> sources = new();

    /// <summary>A task that completes when this key's <paramref name="kind"/> is next raised.</summary>
    public Task Watch(Guid apiKeyId, RunnerWaitKind kind) => sources.GetOrAdd((apiKeyId, kind), _ => Fresh()).Task;

    /// <summary>Wakes every wait now holding a task from <see cref="Watch"/> for this key and kind.</summary>
    public void Raise(Guid apiKeyId, RunnerWaitKind kind)
    {
        var key = (apiKeyId, kind);
        while (true)
        {
            // Swapped only if nobody swapped first, so a task handed out by Watch is always the one completed.
            var old = sources.GetOrAdd(key, _ => Fresh());
            if (!sources.TryUpdate(key, Fresh(), old)) continue;

            old.TrySetResult();
            return;
        }
    }

    /// <summary>
    /// Waits for <paramref name="watched"/> (none where null), or <paramref name="left"/> capped at
    /// <see cref="ConversationsController.RunnerPoll"/>, whichever is first. Throws <see cref="OperationCanceledException"/> once
    /// <paramref name="ct"/> is cancelled.
    /// </summary>
    internal static async Task PauseAsync(Task? watched, TimeSpan left, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Task.Delay(left < ConversationsController.RunnerPoll ? left : ConversationsController.RunnerPoll, stop.Token);
        await Task.WhenAny(watched ?? timer, timer);
        stop.Cancel();
        ct.ThrowIfCancellationRequested();
    }

    private static TaskCompletionSource Fresh() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
