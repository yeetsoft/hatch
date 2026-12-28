using System.Net;

namespace Hatch.Cli;

/// <summary>
/// What a loop needs of its key: that there is one, and the name it carries.
/// </summary>
/// <remarks>
/// A runner's name is its key's - the server says it, at <c>GET /api/me</c>,
/// and nothing on this side chooses, records or sends another. Kept out of
/// <c>Program.cs</c>, whose top level a test cannot reach.
/// </remarks>
public static class LoopKey
{
    /// <summary>What a keyless loop is told, once, before it takes a lock, a claim or makes a request.</summary>
    public const string Refusal = "hatch: a loop needs a key - run `hatch config` to create one.";

    /// <summary>
    /// Whether this command is a loop that has no key to be one with.
    /// </summary>
    /// <remarks>
    /// <c>-h</c> as the first argument is let through, since usage is not a
    /// run - the same first-argument rule <see cref="Usage.Wanted"/> applies
    /// everywhere else.
    /// </remarks>
    public static bool Refuses(string command, string[] rest, Settings settings) =>
        command is "work" or "go-to-work" or "do-my-work"
        && string.IsNullOrWhiteSpace(settings.Key)
        && !Usage.Wanted(rest);

    /// <summary>How long a loop that is waiting for the board lets pass before it asks again.</summary>
    public static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The key's own name: the empty string with no key, the <c>Name</c> of one
    /// <c>GET /api/me</c> for a key, and null where that read failed or
    /// the caller it described was not a key.
    /// </summary>
    /// <remarks>
    /// With <paramref name="waits"/>, a board that does not answer (no
    /// connection, or a 502, 503 or 504) is asked again every
    /// <see cref="AskAgain"/>, without limit, until it does or
    /// <paramref name="ct"/> ends the wait with an
    /// <see cref="OperationCanceledException"/>. A key the board refuses (401)
    /// is said once through <paramref name="say"/> and ends the read at once,
    /// since waiting would change nothing. Anything else is null, as it is
    /// without <paramref name="waits"/>.
    /// </remarks>
    public static async Task<string?> NameAsync(
        Settings settings, CancellationToken ct, HttpMessageHandler? handler = null,
        TimeProvider? clock = null, Action<string>? say = null, bool waits = false)
    {
        if (string.IsNullOrWhiteSpace(settings.Key)) return "";

        // The client's own silent retry would hide the wait from the person, so a
        // waiting read has it hand back at the first failure and keeps the wait here.
        var asked = waits ? settings with { RetrySeconds = 0 } : settings;
        var announced = false;

        while (true)
        {
            try
            {
                using var client = new HatchClient(asked, handler, clock);
                var me = await new Board(client).MeAsync(ct);
                return me is { Kind: "key" } ? me.Name : null;
            }
            catch (HatchException e) when (waits && IsDown(e.Status))
            {
                if (!announced)
                {
                    announced = true;
                    say?.Invoke(
                        $"hatch: {settings.Base} is not answering - asking again every {(int)AskAgain.TotalSeconds}s until it does");
                }

                await Task.Delay(AskAgain, clock ?? TimeProvider.System, ct);
            }
            catch (HatchException e) when (waits && e.Status == HttpStatusCode.Unauthorized)
            {
                say?.Invoke(e.Message);
                return null;
            }
            catch (HatchException)
            {
                return null;
            }
        }
    }

    /// <summary>No connection, or a gateway that has nothing behind it: a board that is down, not one that refused.</summary>
    private static bool IsDown(HttpStatusCode? status) =>
        status is null or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
}
