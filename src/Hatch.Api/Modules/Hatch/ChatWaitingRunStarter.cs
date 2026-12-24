using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Starts and stops a run from a direct message, and offers back a reply in its thread: the one handler that acts on
/// the routes <see cref="ChatConversationRouter"/> gives a message that only says how long the person has, "stop", and
/// any other reply in an open run's thread.
/// </summary>
/// <remarks>
/// Every message handler runs for every message, in the order they are registered, and each asks the router
/// afresh. This one is registered after <see cref="ChatConversationFiler"/> and <see cref="ChatDirectMessageFiler"/>,
/// which both stand aside for these two routes, and last of them: "stop" ends the run, and a filer that decided after
/// it would find no run to stand aside for.
/// </remarks>
public sealed class ChatWaitingRunStarter(ChatConversationRouter router, ChatWaitingRun run, ChatWaitingRunReply reply) : IChatMessageHandler
{
    public async Task HandleAsync(int workspaceId, ChatMessagePosted message, CancellationToken ct)
    {
        var decision = await router.DecideAsync(workspaceId, message, ct);

        switch (decision.Route)
        {
            case ChatConversationRoute.Run:
                await run.StartAsync(workspaceId, decision, message, ct);
                break;
            case ChatConversationRoute.RunStop:
                await run.StopAsync(workspaceId, decision, ct);
                break;
            case ChatConversationRoute.RunNext:
                await run.NextAsync(workspaceId, decision, message, ct);
                break;
            case ChatConversationRoute.RunReply:
                await reply.OfferAsync(workspaceId, decision, message, ct);
                break;
        }
    }
}
