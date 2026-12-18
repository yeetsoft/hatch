namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a reply in a thread that does not mention the app, once a provider has read
/// it. The listener resolves every registered one in a fresh scope.
/// </summary>
public interface IChatMessageHandler
{
    Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct);
}
