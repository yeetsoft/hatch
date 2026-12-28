namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with links to tickets pasted into a message, once a provider has read them. The listener
/// resolves every registered one in a fresh scope.
/// </summary>
public interface IChatLinkHandler
{
    Task HandleAsync(int workspaceId, ChatLinkShared linked, CancellationToken ct);
}
