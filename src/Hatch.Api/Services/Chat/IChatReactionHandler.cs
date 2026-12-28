namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a reaction added to a message, once a provider has heard
/// it. The listener resolves every registered one in a fresh scope.
/// </summary>
public interface IChatReactionHandler
{
    Task HandleAsync(int workspaceId, ChatReactionAdded reaction, CancellationToken ct);
}
