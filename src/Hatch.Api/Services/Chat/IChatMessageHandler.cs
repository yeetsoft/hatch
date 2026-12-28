namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a message that does not mention the app, once a provider has read it: a reply
/// in a thread, or a message posted to a channel that files them. The listener resolves every
/// registered one in a fresh scope.
/// </summary>
public interface IChatMessageHandler
{
    Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct);
}
