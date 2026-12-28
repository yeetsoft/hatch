namespace Hatch.Cli;

/// <summary>
/// <c>takeover</c>: what the agent in a conversation says about its runner's machine (HA-3605).
/// <c>offer</c> tells the person the work needs code and asks them to take the machine over;
/// <c>give-back</c> hands it back to the loop. Both are a conversation's own - run anywhere else
/// they are refused, since neither has a conversation to speak for. There is no <c>start</c>: taking over
/// is the person's press, never an agent's.
/// </summary>
public sealed class TakeoverCommand(Cli cli)
{
    public static readonly string[] TakeoverUsage =
    [
        "usage: hatch takeover offer",
        "       hatch takeover give-back",
        "",
        "  offer      Offers the person, in this conversation, to take over the runner's machine. Say it where",
        "             a fix needs code; never claim a change in a turn that only reads.",
        "  give-back  Gives the machine back to the runner's loop, which puts every checkout back on the",
        "             trunk. Only when the person says so.",
        "",
        $"  Both need {Cli.ConversationVariable}, which the agent in a conversation has and a shell has not.",
    ];

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (Usage.Wanted(args)) return Usage.Print(cli.Say, TakeoverUsage);
        if (args.Length != 1 || args[0] is not ("offer" or "give-back"))
            return Usage.Refuse(cli.Say, "takeover takes offer or give-back", TakeoverUsage);

        if (cli.Conversation is not { } conversation)
        {
            cli.Say.Complain($"hatch: takeover is for the agent in a conversation - {Cli.ConversationVariable} is not set here");
            return 1;
        }

        var offer = args[0] == "offer";
        var path = $"/api/conversations/{conversation}/takeover";
        var answer = offer
            ? await cli.Board.Client.Send(HttpMethod.Post, $"{path}/offer", null, ct)
            : await cli.Board.Client.Send(HttpMethod.Delete, path, null, ct);

        if (!answer.Ok)
        {
            cli.Say.Complain($"hatch: takeover {args[0]} - {answer.Sentence}");
            return 1;
        }

        cli.Say.Line(offer ? "offered to take over" : "given back");
        return 0;
    }
}
