namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a message that mentions the app, once a provider has read
/// it. The listener resolves every registered one in a fresh scope.
/// </summary>
public interface IChatMentionHandler
{
    Task HandleAsync(int workspaceId, ChatMention mention, CancellationToken ct);
}
