namespace Hatch.Cli;

/// <summary>
/// Everything a conversational command needs, which is less than an increment
/// needs.
/// </summary>
/// <remarks>
/// <see cref="Runtime"/> carries a checkout, a session runner, a workspace and a
/// clock, because <c>work</c> and <c>go-to-work</c> spawn an agent in a tree.
/// The other fifteen commands make one request and say a sentence about the
/// answer: they have no tree, and requiring one is exactly the thing AERIE-934
/// is about undoing. So they take this instead, and <c>hatch board</c> works in
/// a directory that has never been a repository.
/// </remarks>
/// <param name="RunnerName">
/// What a keyless call named itself, which <c>config --show</c> prints so that
/// somebody can see what a wall-off Hatch will record.
/// </param>
public sealed record Cli(
    Board Board,
    Terminal Say,
    Input In,
    Settings Settings,
    string RunnerName)
{
    /// <summary>The clock, so a test can put a ready date on either side of today.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// The checkouts this process is standing in, if any - empty everywhere
    /// there is no tree, which is most places these fifteen commands run.
    /// Declared on the reads that fold on it, so a queue read from inside a
    /// checkout sees the same fold a spawned loop would.
    /// </summary>
    public IReadOnlyList<CheckoutEntry> Checkouts { get; init; } = [];

    /// <summary>
    /// Whether this runner clones what the board binds - <see
    /// cref="Settings.Workspace"/> set, so a person's own <c>queue</c> or
    /// <c>next</c> sees the same unfolded board a loop serving it would.
    /// </summary>
    public bool Clones { get; init; }

    /// <summary>The environment variable a loop sets on every session it spawns, naming the issue the session is for.</summary>
    public const string SessionIssueVariable = "HATCH_SESSION_ISSUE";

    /// <summary>The environment variable a conversation turn is spawned with, naming the conversation it belongs to.</summary>
    public const string ConversationVariable = "HATCH_CONVERSATION";

    /// <summary>
    /// The issue key of the loop session this process runs inside, or null in a
    /// person's own shell. <c>start</c> marks a ticket local only when this is
    /// null: a session's runner already holds the claim. Read from the
    /// environment only, never from a settings file.
    /// </summary>
    public string? SessionIssue { get; init; }

    /// <summary>
    /// The conversation whose turn this process runs inside, or null in anyone's own shell. Read from the
    /// environment only (<see cref="ConversationVariable"/>), never from a settings file.
    /// </summary>
    public Guid? Conversation { get; init; }

    /// <summary>Where a conversation's own folder is made: <see cref="Path.GetTempPath"/>, which the loop spawned this process under.</summary>
    public string TempDirectory { get; init; } = Path.GetTempPath();

    /// <summary>What this runner advertises: detected once at start, merged with what it declares.</summary>
    public IReadOnlyList<string> Has { get; init; } = [];

    /// <summary>
    /// The forge a command asks about a pull request, given a path and the repository's canonical identity -
    /// the same shape as <c>Runtime.Forge</c>. The real <c>gh</c> unless a test says otherwise.
    /// </summary>
    public Func<string, string?, IForge> Forge { get; init; } = (path, canonical) => new GhForge(path, canonical);

    public DateTimeOffset Now => Clock.GetLocalNow();

    public int OffsetMinutes => Board.OffsetMinutes(Now);

    /// <summary>
    /// Where a question is read and answered in a browser. Hatch's own origin,
    /// where "/" is the board - so a question printed here is a link somebody
    /// can follow, which is the whole point of putting it on the ticket instead
    /// of leaving it in a scrollback.
    /// </summary>
    public string IssueUrl(string key) => $"{Board.Client.Origin}/issues/{key}";
}
