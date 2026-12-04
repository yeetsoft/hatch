namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// What the bug filed from a failing trunk build asks of whoever works it:
/// find the cause, show the evidence, fix that cause - and say so out loud
/// where all that is out of reach and only a stopgap is.
/// </summary>
/// <remarks>
/// One string, so the filing route and its test read the same words. It holds
/// nothing about any one installation: the ticket key to run
/// <c>hatch stopgap</c> against is the bug's own, left for the reader.
/// </remarks>
internal static class TrunkBugBrief
{
    /// <summary>The ask. The bug has no key until it is filed, so the stopgap command says <c>&lt;this key&gt;</c>.</summary>
    public static readonly string Ask = string.Join("\n\n",
    [
        "## What this asks for",
        "Find out why the build fails, not just how to make it pass. The work is done when it delivers all three:",
        "- **The cause.** Name what actually broke, in a sentence a reviewer can check.\n" +
        "- **The evidence.** Show it: a log line, a before-and-after timing, or a profile. A guess is not evidence.\n" +
        "- **A fix for that cause.** The change removes the cause, and the build then passes for the reason named.",
        "## Stopgaps",
        "A stopgap is a fix that only raises a limit or timeout, adds a retry or rerun, or skips or quarantines a test. " +
        "It hides the failure and leaves the cause where it was. A plan may use one only alongside a filed issue for the cause, " +
        "at the same priority as this one.",
        "A plan that uses a stopgap then runs " +
        "`hatch stopgap <this key> \"why\" --cause <cause key>`, " +
        "after which a person approves it.",
    ]);
}
