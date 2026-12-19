namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// The messages Hatch has replied to with ticket cards, kept for <see cref="Window"/> and at most
/// <see cref="Capacity"/>, the oldest dropped first. It is what makes a message get its cards once: an
/// event heard twice gets one reply, and a link event for a message already replied to draws nothing.
/// Held in memory only, so a restart forgets it; a message is kept after a failed post, so there is one
/// try and no retry.
/// </summary>
public sealed class ChatLinkCardsReplied(TimeProvider time)
{
    /// <summary>How long a message is remembered.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>The most messages remembered at once.</summary>
    public const int Capacity = 1000;

    private readonly object gate = new();
    private readonly Dictionary<(int Workspace, string Channel, string Message), DateTimeOffset> seen = [];
    private readonly Queue<(int Workspace, string Channel, string Message)> order = new();

    /// <summary>Remembers the message. False when it is already remembered and not yet expired.</summary>
    public bool TryAdd(int workspaceId, string channelId, string messageId)
    {
        var id = (workspaceId, channelId, messageId);
        lock (gate)
        {
            // Time only moves forward, so what has expired is at the front: after this each id is queued once.
            Trim(time.GetUtcNow());
            if (seen.ContainsKey(id)) return false;

            seen[id] = time.GetUtcNow();
            order.Enqueue(id);
            while (seen.Count > Capacity) seen.Remove(order.Dequeue());
            return true;
        }
    }

    /// <summary>Whether the message is remembered and not yet expired.</summary>
    public bool Contains(int workspaceId, string channelId, string messageId)
    {
        lock (gate)
            return seen.TryGetValue((workspaceId, channelId, messageId), out var at) && time.GetUtcNow() - at < Window;
    }

    /// <summary>Forgets what has expired, oldest first.</summary>
    private void Trim(DateTimeOffset now)
    {
        while (order.Count > 0 && now - seen[order.Peek()] >= Window) seen.Remove(order.Dequeue());
    }
}
