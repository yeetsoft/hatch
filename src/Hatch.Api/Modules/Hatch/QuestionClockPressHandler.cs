using Hatch.Api.Services.Chat;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Stops a question's clock from a press on <em>Stop the clock</em>, then tells the presser why when it
/// did not: one reply, seen by them alone. A stop that worked says so in the message itself.
/// </summary>
/// <remarks>As <see cref="QuestionPressHandler"/>: nothing here logs the press's reply address or the reply.</remarks>
public sealed class QuestionClockPressHandler(
    QuestionPresses presses, IChatProvider provider, ChatLinks links, ILogger<QuestionClockPressHandler> logger) : IChatPressHandler
{
    public async Task HandleAsync(int workspaceId, ChatPress press, CancellationToken ct)
    {
        var outcome = await presses.StopClockAsync(workspaceId, press, ct);

        var reply = QuestionPressReplyContent.Build(links, outcome);
        if (reply is null) return;

        try
        {
            var result = await provider.ReplyAsync(press.ReplyUrl, reply, ct);
            if (result.Outcome != ChatSendOutcome.Sent)
                logger.LogWarning(
                    "A reply to a button press in chat workspace {WorkspaceId} was not sent: {Sentence}", workspaceId, result.Sentence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The type alone: an HTTP exception's message can carry the address.
            logger.LogWarning(
                "A reply to a button press in chat workspace {WorkspaceId} failed: {Kind}", workspaceId, ex.GetType().Name);
        }
    }
}
