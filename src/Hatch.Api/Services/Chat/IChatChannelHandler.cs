namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a change to a channel, once a provider has read it. The listener resolves every
/// registered one in a fresh scope.
/// </summary>
public interface IChatChannelHandler
{
    Task HandleAsync(int workspaceId, ChatChannelEvent channel, CancellationToken ct);
}
