namespace Hatch.Api.Services.Chat;

/// <summary>
/// What is done with a slash command, once a provider has read it. The listener resolves every
/// registered one in a fresh scope.
/// </summary>
public interface IChatCommandHandler
{
    Task HandleAsync(int workspaceId, ChatCommand command, CancellationToken ct);
}
