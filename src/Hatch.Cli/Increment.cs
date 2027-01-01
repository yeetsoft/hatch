using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Hatch.Cli;

/// <summary>
/// The runner failure an increment ended on, as a release names it: one of
/// <c>RunnerFailureKinds</c>, and what the tool said, one line.
/// </summary>
public sealed record ReleaseFailure(string Kind, string Why);

/// <summary>
/// What one increment came to - read by the loop after it ends, so that a night
/// can say what happened without asking the board a second time.
/// </summary>
public sealed class IncrementReport
{
    /// <summary>The issue the increment was spent on.</summary>
    public required string Key { get; init; }

    /// <summary>The column it started in.</summary>
    public required string From { get; init; }

    /// <summary>The column the playbook was moving it to.</summary>
    public required string To { get; init; }

    /// <summary>The column it is in now, which is the only report that counts.</summary>
    public string Ended { get; set; } = "";

    /// <summary>Whether those last two differ.</summary>
    public bool Moved { get; set; }

    /// <summary>
    /// The board's own read, taken in the same call as <see cref="Ended"/>, of
    /// whether the ticket is sitting in the review column right now - not
    /// <see cref="To"/>, which is the target computed before the session ran
    /// and can be stale by the time it is over.
    /// </summary>
    public bool EndedInReview { get; set; }

    /// <summary>The board says it ended where it started: an increment that did nothing.</summary>
    public bool Stalled { get; set; }

    /// <summary>
    /// The key of the issue whose question this increment was dispatched to
    /// answer, or null on every other increment. An answering session moves
    /// nothing, whether it answered or declined, so the column cannot say it
    /// worked.
    /// </summary>
    public string? AnsweringKey { get; init; }

    /// <summary>
    /// The id of the change this increment was dispatched to work out, or null
    /// on every other increment. A change session moves nothing, so the column
    /// cannot say it worked: the outcomes it recorded do.
    /// </summary>
    public long? ChangeId { get; init; }

    /// <summary>How many epics the dispatch named, each of which wants an outcome. Zero where there is no change.</summary>
    public int ChangeEpics { get; init; }

    /// <summary>Every epic the dispatch named has an outcome recorded for the change.</summary>
    public bool ChangeWorkedOut { get; set; }

    /// <summary>
    /// A design session recorded <c>hatch designed</c>: the board holds a design
    /// time the issue did not have when the session began. It moves nothing, so
    /// the column cannot say it worked - this does.
    /// </summary>
    public bool Designed { get; set; }

    /// <summary>
    /// This increment was dispatched to split a ticket a person marked (<see cref="WorkKinds.Split"/>). It has no
    /// branch and moves nothing, so the column cannot say it worked: a split, or a decline, does.
    /// </summary>
    public bool MarkedToSplit { get; init; }

    /// <summary>
    /// A split session recorded <c>hatch split --not-alone</c>: the board holds a new <c>split_declined</c> event
    /// in this runner's name. The ticket stays where it was, so the column cannot say it worked - this does.
    /// </summary>
    public bool Declined { get; set; }

    /// <summary>The epics the dispatch named that still have no outcome for the change, once the session was over.</summary>
    public IReadOnlyList<string> ChangeMissing { get; set; } = [];

    /// <summary>
    /// The repo copy of the playbook file had moved, or gone missing, since this
    /// dispatch was judged - caught just before the spawn, in time to refuse it
    /// rather than run a session against a stale brief. Not a stall: the ticket
    /// is let go the same way a tree that cannot be reset ends cleanly today,
    /// and <see cref="Stalled"/> and <see cref="LetGo"/> are never touched.
    /// </summary>
    public bool PlaybookStale { get; set; }

    /// <summary>
    /// This increment's own verdict on a stall: the first in a row, let go of
    /// quietly rather than flagged. Not to be confused with the dispatch's own
    /// <c>WorkDto.LetGo</c> - an <c>int</c>, the count of consecutive releases
    /// already spent before this one started - which this bool is the answer
    /// to: zero coming in, one going out.
    /// </summary>
    public bool LetGo { get; set; }

    /// <summary>
    /// What the claim is released with: <see cref="ClaimOutcomes.Worked"/> for
    /// anything that changed something on the ticket's behalf - moved it,
    /// resolved its conflict, pushed a build fix, or had the session ask its
    /// own question - <see cref="ClaimOutcomes.Recused"/> for a session that ran
    /// <c>hatch recuse</c> and left the ticket where it found it, and
    /// <see cref="ClaimOutcomes.Dropped"/> for a stall, flagged or let go
    /// alike, and <see cref="ClaimOutcomes.Unservable"/> for a session the
    /// account refused for its model, and <see cref="ClaimOutcomes.Unstarted"/> for a
    /// session whose agent never started, and <see cref="ClaimOutcomes.UsageLimited"/> for a
    /// session that ran out of usage and moved nothing. Left null for a lost lease, an
    /// interrupted increment, and a board read that failed: none of those is
    /// this increment's verdict to give, because none of them ran to one.
    /// A pass cut short after recording verdicts is the same: its verdicts
    /// stay on the ambition, but it is not released worked.
    /// </summary>
    public string? ReleaseOutcome { get; set; }

    /// <summary>
    /// The runner failure this increment ended on, sent with the release so the board can
    /// write it on the ticket: a signed-out or never-started agent, a ticket let go for want
    /// of a signer, or a pull request this increment left waiting. Null for everything else.
    /// </summary>
    public ReleaseFailure? ReleaseFailure { get; set; }

    /// <summary>
    /// What the closing banner says about the pinned SDK this increment installed, or tried to.
    /// Null where it installed nothing.
    /// </summary>
    public string? InstallLine { get; set; }

    /// <summary>
    /// The runner could not sign a commit and the project allows only signed
    /// ones, so it spawned nothing and let the ticket go. Not a run: the tally
    /// lists it apart and it never counts toward the failures that end a night.
    /// </summary>
    public bool CannotSign { get; set; }

    /// <summary>What git said when it could not sign, for <see cref="CannotSign"/>'s comment; empty where git is simply not set to sign.</summary>
    public string SigningWhy { get; set; } = "";

    /// <summary>
    /// One of <see cref="ClaimLostReasons"/>, carried onto <see cref="ReleaseOutcome"/> -
    /// <see cref="ClaimLostReasons.Quiet"/> for a quiet stop, <see cref="ClaimLostReasons.RunTime"/>
    /// for a run-time stop, dropped or flagged alike, and null for every other release this
    /// increment can give.
    /// </summary>
    public string? ReleaseReason { get; set; }

    /// <summary>
    /// The runner stopped the session itself, a beat before the server's own
    /// heartbeat refusal would have, or the heartbeat answered quiet first. Not
    /// <see cref="LostLease"/>: this runner's lease is still good, and the ticket
    /// is still this runner's to write a stall comment on - the stall guard below
    /// counts it exactly like any other stall, through the same <c>LetGo</c>/flag
    /// ladder.
    /// </summary>
    public bool QuietStopped { get; set; }

    /// <summary>How long the claim had gone without a word when it stopped, for <see cref="QuietWhy"/>.</summary>
    public TimeSpan? QuietAfter { get; set; }

    /// <summary>The quiet window itself, for the same sentence.</summary>
    public TimeSpan? QuietLimit { get; set; }

    /// <summary>
    /// The sentence a quiet stop is reported in - the stall comment, the
    /// <c>FlagStallAsync</c> body, and <see cref="Outcome"/> all read it rather
    /// than composing their own.
    /// </summary>
    public string QuietWhy =>
        QuietLimit is { } limit
            ? $"stopped after {Format.Duration((long)(QuietAfter ?? TimeSpan.Zero).TotalSeconds)} without a word; the quiet limit is {(long)limit.TotalSeconds}s"
            : $"stopped after {Format.Duration((long)(QuietAfter ?? TimeSpan.Zero).TotalSeconds)} without a word";

    /// <summary>
    /// The runner stopped the session itself at the playbook's run-time cap,
    /// a beat before the server's own heartbeat refusal would have, or the
    /// heartbeat answered run-time first. Not <see cref="LostLease"/>, for the
    /// same reason <see cref="QuietStopped"/> is not - the stall guard below
    /// counts it exactly like any other stall, through the same <c>LetGo</c>/flag
    /// ladder.
    /// </summary>
    public bool RunTimeStopped { get; set; }

    /// <summary>How long the claim had run from its take when it stopped, for <see cref="RunTimeWhy"/>.</summary>
    public TimeSpan? RunAfter { get; set; }

    /// <summary>The playbook's run limit itself, for the same sentence.</summary>
    public TimeSpan? RunLimit { get; set; }

    /// <summary>
    /// The sentence a run-time stop is reported in - the stall comment, the
    /// <c>FlagStallAsync</c> body, and <see cref="Outcome"/> all read it rather
    /// than composing their own.
    /// </summary>
    public string RunTimeWhy =>
        $"stopped after {Format.Duration((long)(RunAfter ?? TimeSpan.Zero).TotalSeconds)}; this playbook's run limit is {(long)(RunLimit ?? TimeSpan.Zero).TotalSeconds}s";

    /// <summary>
    /// A conflict increment, and origin's branch merges with the trunk now. Not a
    /// stall, and not a move either: the ticket stays in review and that is the
    /// right place for it.
    /// </summary>
    public bool Resolved { get; set; }

    /// <summary>The trunk a conflict increment was about, for the words it is reported in.</summary>
    public string? ConflictTrunk { get; set; }

    /// <summary>The files a conflict increment left conflicting, when it did.</summary>
    public IReadOnlyList<string> StillConflicting { get; set; } = [];

    /// <summary>
    /// A build increment pushed a new tip to the branch. Not a stall, and not a
    /// move either: the ticket stays in review, and the build on the new tip is
    /// judged later, by the board.
    /// </summary>
    public bool FixPushed { get; set; }

    /// <summary>The checks a build increment left failing on the tip it was sent to, when it did.</summary>
    public IReadOnlyList<string> StillFailing { get; set; } = [];

    /// <summary>The branch and the sha a build increment was sent to, for the words it is reported in.</summary>
    public string? BuildBranch { get; set; }
    public string? BuildSha { get; set; }

    /// <summary>
    /// Why a check increment failed through the <c>LetGo</c> path: the tree
    /// changed, or the session ended with no verdict to apply. Null for a
    /// check increment that passed or moved on a first fail, and for every
    /// increment that is not a check at all.
    /// </summary>
    public string? CheckReason { get; set; }

    /// <summary>
    /// The session ended because its Claude account ran out of usage - when it
    /// expects to reset, or null when this was an ordinary increment.
    /// </summary>
    public DateTimeOffset? UsageLimitResetAt { get; set; }

    /// <summary>Whether <see cref="UsageLimitResetAt"/> came from what the session said, or is the one-hour backstop.</summary>
    public bool UsageLimitResetKnown { get; set; } = true;

    /// <summary>Whether the reset the session named had already passed, so <see cref="UsageLimitResetAt"/> is a short retry rather than the named time.</summary>
    public bool UsageLimitPassed { get; set; }

    /// <summary>"session" or "weekly" - which window the limit named in <see cref="UsageLimitResetAt"/> belongs to.</summary>
    public string? UsageLimitWindow { get; set; }

    /// <summary>The agent whose usage ran out, for <see cref="Outcome"/> to name instead of assuming Claude.</summary>
    public string? AgentDisplayName { get; set; }

    /// <summary>Whether this increment ended on a usage limit rather than an ordinary result.</summary>
    public bool UsageLimited => UsageLimitResetAt is not null;

    /// <summary>
    /// The session ended because the model it was spawned with was refused -
    /// not a usage limit, and not a stall: nothing about the ticket went
    /// wrong, this runner just cannot serve it with that model.
    /// </summary>
    public bool Unservable { get; set; }

    /// <summary>The alias or pinned id the session was spawned with, which the refusal is about.</summary>
    public string? UnservableModel { get; set; }

    /// <summary>When the refusal is expected to lift, or null for the end of the run.</summary>
    public DateTimeOffset? UnservableUntil { get; set; }

    /// <summary>
    /// The session's agent never started - no stream event before the process
    /// ended - and nothing else accounts for it: not a usage limit, a model
    /// refusal, a lost lease, a put-down ticket, a stop or a skip. The ticket
    /// was left untouched, so it is neither a stall nor a let-go.
    /// </summary>
    public bool Unstarted { get; set; }

    /// <summary>
    /// The session ended because its agent is signed out of its account - an
    /// expired OAuth session, a rejected key, a prompt to log in again - read
    /// from the same text <see cref="Unstarted"/>'s sentence is, but recognised
    /// whether or not the agent ever started a stream. Not a stall and not a
    /// let-go: the ticket goes back untouched, and the runner pauses at once
    /// rather than waiting for a second run.
    /// </summary>
    public bool AuthFailed { get; set; }

    /// <summary>The sentence <see cref="AuthFailed"/> was recognised from.</summary>
    public string? AuthFailedLine { get; set; }

    /// <summary>The cumulative tokens the session had spent when its playbook's budget was crossed.</summary>
    public long? ClampedAtTokens { get; set; }

    /// <summary>The requests the session had made when its playbook's budget was crossed.</summary>
    public int? ClampedAtRequests { get; set; }

    /// <summary>Whether the session was told, mid-run, to wrap up because it crossed its budget.</summary>
    public bool Clamped => ClampedAtTokens is not null;

    /// <summary>The cumulative tokens the session had spent when its hard limit was crossed.</summary>
    public long? HardLimitedAtTokens { get; set; }

    /// <summary>The requests the session had made when its hard limit was crossed.</summary>
    public int? HardLimitedAtRequests { get; set; }

    /// <summary>Whether the session was stopped outright for crossing its hard limit.</summary>
    public bool HardLimited => HardLimitedAtTokens is not null;

    /// <summary>What was done about that, in the words the tally says it in.</summary>
    public string? Flag { get; set; }

    /// <summary>What <c>claude --resume</c> takes.</summary>
    public string? SessionId { get; set; }

    /// <summary>Dollars, out of the result event.</summary>
    public decimal? Cost { get; set; }

    /// <summary>
    /// A session that reported tokens and no price. A run that died before any
    /// result has neither, and stays "not reported".
    /// </summary>
    public bool Unpriced => Cost is null && TotalTokens is not null;

    /// <summary>What the CLI exited with.</summary>
    public int ExitCode { get; set; }

    /// <summary>Whether the agent got as far as its first stream event. See <see cref="RunFacts.Started"/>.</summary>
    public bool Started { get; set; } = true;

    /// <summary>
    /// An agent session was actually spawned for this increment, so
    /// <see cref="Started"/> is a reading and not its default. False on the
    /// early returns and synthesized reports, which must not end a streak of
    /// unstarted runs on the strength of a default.
    /// </summary>
    public bool Spawned { get; set; }

    /// <summary>
    /// What the CLI said on its way out when it never started: the last lines of
    /// its stderr and its non-stream stdout, scrubbed by <see cref="Scrub"/>.
    /// Empty on any run that started, which keeps nothing extra.
    /// </summary>
    public string Kept { get; set; } = "";

    /// <summary>The last of <see cref="Kept"/>'s lines, for the tally; empty when nothing was kept.</summary>
    public string KeptLast { get; set; } = "";

    /// <summary>Questions the session opened on its way out.</summary>
    public int Asked { get; set; }

    /// <summary>
    /// The session ran <c>hatch recuse</c>: the ticket read after it names this
    /// runner among its own omitted runners, and the dispatch did not. Read for
    /// every increment, but only acted on when the ticket did not otherwise move.
    /// </summary>
    public bool Recused { get; set; }

    /// <summary>Why the session recused, as it said so - null when it gave no reason.</summary>
    public string? RecusedReason { get; set; }

    /// <summary>
    /// The model this increment ran locally, under a ticket that prefers one
    /// and stalled on it - null for every other increment. Set with
    /// <see cref="SteppedOff"/> in the stall guard.
    /// </summary>
    public string? LocalModelRan { get; set; }

    /// <summary>
    /// The runner wrote its own omission onto the ticket after a stalled local
    /// attempt, so the next attempt finds no free local runner and runs on the
    /// ordinary model. Not <see cref="Recused"/>: the session did not ask for
    /// it, and it still counts as a stall.
    /// </summary>
    public bool SteppedOff { get; set; }

    /// <summary>
    /// The keys under the ticket after the session that were not there at
    /// dispatch - progress, though the ticket did not move.
    /// </summary>
    public IReadOnlyList<string> Filed { get; set; } = [];

    /// <summary>
    /// The splits this session made with <c>hatch split</c>, read off the ticket's
    /// history - work done, whether or not the ticket moved. Empty for none, and
    /// for a read that did not happen.
    /// </summary>
    public IReadOnlyList<SplitMade> Splits { get; set; } = [];

    /// <summary>Whether this session split an epic.</summary>
    public bool Split => Splits.Count > 0;

    /// <summary>What the splits came to: <c>split, 2 set aside in AER-40</c>, or for a cut <c>split, 2 criteria set aside in AER-52</c>.</summary>
    internal string SplitWords => SplitPhrase("split");

    /// <summary>
    /// <see cref="SplitWords"/> as this increment is to say it: a session sent to split a marked ticket <c>split
    /// it</c>, into the epic or the count set aside, where any other session <c>split</c>.
    /// </summary>
    internal string SplitOutcome => SplitPhrase(MarkedToSplit ? "split it" : "split");

    private string SplitPhrase(string verb) => string.Join(" and ", Splits.Select(s => s.SetAside switch
    {
        null => $"{verb}, into {s.Epic}",
        { } n when s.Criteria => $"{verb}, {n} {(n == 1 ? "criterion" : "criteria")} set aside in {s.Epic}",
        { } n => $"{verb}, {n} set aside in {s.Epic}",
    }));

    /// <summary>
    /// The ids of an ambition's capabilities whose newest verdict is not the
    /// one they had at dispatch - progress on a pass, which leaves the
    /// ambition where it stands. Empty for every other ticket, and for a read
    /// that did not happen.
    /// </summary>
    public IReadOnlyList<long> Judged { get; set; } = [];

    /// <summary>
    /// A plain increment's session wrote no work-log title - the no-fence
    /// case the override in <see cref="Increment.RunAsync"/> catches.
    /// </summary>
    public bool NoWorkLog { get; set; }

    /// <summary>
    /// A plain increment's result event came back <c>is_error</c> - the other
    /// case the override in <see cref="Increment.RunAsync"/> catches.
    /// </summary>
    public bool ResultErrored { get; set; }

    /// <summary>
    /// The lease went while the session was running, so the session was stopped.
    /// Not a failure: it is the loop working correctly on a busy board, and
    /// three of them in a row must not end a night.
    /// </summary>
    public bool LostLease { get; set; }

    /// <summary>
    /// The board asked this runner to stand down for an emergency ticket while
    /// the session was running. Not a lost lease: this runner still owns the
    /// ticket, so it tidies, commits and pushes rather than writing nothing.
    /// </summary>
    public bool Preempted { get; set; }

    /// <summary>The emergency issue this runner was put down for. Empty where a conversation took the runner instead.</summary>
    public string? PreemptedKey { get; set; }

    /// <summary>A conversation's takeover asked for the machine now (HA-3605): the put-down names no emergency ticket.</summary>
    public bool PreemptedByConversation => Preempted && string.IsNullOrEmpty(PreemptedKey);

    /// <summary>Its title, so the put-down comment can say why without a second call.</summary>
    public string? PreemptedTitle { get; set; }

    /// <summary>
    /// A cancellation reached deep enough into the increment - past the spawn
    /// itself, which already answers a Ctrl-C by stopping the session and
    /// returning normally - that nothing further could be read from or written
    /// to the board. Not a failure of the increment, which is why it has no
    /// bearing on <see cref="Outcome"/>: it is one more thing the closing
    /// banner's glyph reads, alongside <see cref="LostLease"/> and a non-zero
    /// exit.
    /// </summary>
    public bool Interrupted { get; set; }

    /// <summary>
    /// A cancellation reached <see cref="RunAsync"/>'s own token, but not the
    /// caller's - the keyboard's <c>k</c>, confirmed, rather than a Ctrl-C.
    /// Mutually exclusive with <see cref="Interrupted"/>: they are the two
    /// readings of one <see cref="OperationCanceledException"/>, told apart by
    /// the one method holding both tokens.
    /// </summary>
    public bool Skipped { get; set; }

    /// <summary>When the increment started and ended, wall clock - the banner's "Took" line.</summary>
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }

    /// <summary>
    /// The four counts added up, the same definition the work log answers with -
    /// so the banner and the issue page never disagree. Null when the session
    /// never reported what it spent, which the banner reads as "not reported"
    /// and never as zero.
    /// </summary>
    public long? TotalTokens { get; set; }

    /// <summary>Requests, out of the stream - one per distinct assistant message id. Null for the same reason <see cref="TotalTokens"/> can be.</summary>
    public int? Requests { get; set; }

    /// <summary>The largest context any one request carried. Null for the same reason <see cref="TotalTokens"/> can be.</summary>
    public long? PeakContextTokens { get; set; }

    /// <summary>Turns, out of the result event. Null for the same reason <see cref="TotalTokens"/> can be.</summary>
    public int? Turns { get; set; }

    /// <summary>
    /// What the board says the increment did to the ticket: a move to another
    /// column and children filed under it. Empty when neither happened - the
    /// one case <see cref="Cause"/>'s override still forces a stall over.
    /// </summary>
    internal string Done
    {
        get
        {
            var pieces = new List<string>();
            if (Ended != From) pieces.Add($"moved it from \"{From}\" to \"{Ended}\"");
            if (Filed.Count > 0) pieces.Add($"filed {Filed.Count} under it");
            if (Judged.Count > 0) pieces.Add($"judged {Judged.Count} {(Judged.Count == 1 ? "capability" : "capabilities")}");
            if (ChangeWorkedOut) pieces.Add($"recorded outcomes on {ChangeEpics} {(ChangeEpics == 1 ? "epic" : "epics")}");
            if (Split) pieces.Add(SplitWords);
            if (Declined) pieces.Add("declined to split it");
            return string.Join(" and ", pieces);
        }
    }

    /// <summary>Why the session's own account cannot be trusted: no work-log, an errored result, or both.</summary>
    internal string Cause
    {
        get
        {
            var pieces = new List<string>();
            if (NoWorkLog) pieces.Add("wrote no work-log");
            if (ResultErrored) pieces.Add("ended with an error");
            return string.Join(" and ", pieces);
        }
    }

    /// <summary>What became of the ticket, in the phrase both the running commentary and the tally say it in.</summary>
    public string Outcome =>
        CannotSign ? $"this runner cannot sign commits{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Moved ? $"{From} -> {Ended}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}{(Split ? $", {SplitWords}" : "")}"
        : PreemptedByConversation ? "a conversation took this runner"
        : Preempted ? $"put down for {PreemptedKey} - {PreemptedTitle}"
        : UsageLimited ? $"out of {AgentDisplayName} usage until {UsageLimit.Clock(UsageLimitResetAt!.Value, UsageLimitResetKnown)}{(UsageLimitPassed ? " (the named reset had just passed)" : UsageLimitResetKnown ? "" : " (unknown, one hour assumed)")}"
        : Unservable ? $"{UnservableModel} is not one this runner can spawn"
        : AuthFailed ? $"the agent is signed out - \"{AuthFailedLine}\""
        : Unstarted ? $"the agent never started{(KeptLast.Length > 0 ? $" - the CLI said \"{KeptLast}\"" : "")}"
        : Skipped ? "skipped from the keyboard"
        : Resolved ? $"conflicts with {ConflictTrunk ?? Conflicts.UnnamedTrunk} resolved{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : FixPushed ? $"fix pushed, build pending{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : HardLimited ? $"the hard limit was hit at {Format.Compact(HardLimitedAtTokens!.Value)} tokens"
            + (Filed.Count > 0 ? $", filed {Filed.Count} under it" : ", its continuation could not be filed")
        : QuietStopped ? $"stopped for quiet after {Format.Duration((long)(QuietAfter ?? TimeSpan.Zero).TotalSeconds)}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : RunTimeStopped ? $"stopped for run time after {Format.Duration((long)(RunAfter ?? TimeSpan.Zero).TotalSeconds)}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : CheckReason is { Length: > 0 } cr ? $"{cr}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : (NoWorkLog || ResultErrored) && Done.Length > 0 ? $"the session {Cause}, and it {Done}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Declined ? $"declined to split it{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Split ? $"{SplitOutcome}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Judged.Count > 0 ? $"judged {Judged.Count} {(Judged.Count == 1 ? "capability" : "capabilities")}, "
            + (Filed.Count > 0 ? $"filed {Filed.Count} under it" : "carved nothing")
        : Designed ? "designed it, and left it in its column"
        : ChangeWorkedOut ? $"change {ChangeId} worked out, outcomes recorded on {ChangeEpics} {(ChangeEpics == 1 ? "epic" : "epics")}"
        : Stalled && ChangeMissing.Count > 0
            ? $"change {ChangeId} still has no outcome for {string.Join(", ", ChangeMissing)}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Filed.Count > 0 ? (Clamped ? $"clamped at {Format.Compact(ClampedAtTokens!.Value)} tokens, filed {Filed.Count} under it" : $"filed {Filed.Count} under it")
        : Recused && Stalled ? $"recused itself ({RecusedReason ?? "no reason given"})"
        : Stalled && StillFailing.Count > 0
            ? $"its build still fails ({string.Join(", ", StillFailing)}){(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Stalled && StillConflicting.Count > 0
            ? $"still conflicts with {ConflictTrunk ?? Conflicts.UnnamedTrunk}{(Flag is { Length: > 0 } ? $", {Flag}" : "")}"
        : Stalled ? $"still in \"{Ended}\"{(Flag is { Length: > 0 } ? $", {Flag}" : "")}{(KeptLast.Length > 0 ? $" - the CLI said \"{KeptLast}\"" : "")}"
        : AnsweringKey is not null ? $"answered or declined the question on {AnsweringKey}"
        : Flag is { Length: > 0 } flag ? flag
        : "where it ended up is not known";
}

/// <summary>
/// One split a session made: the parked epic, and how many tickets moved to it - null where that was not read.
/// With <paramref name="Criteria"/> it is a cut: the new half, and how many acceptance criteria moved to it.
/// </summary>
public sealed record SplitMade(string Epic, int? SetAside, bool Criteria = false);

/// <summary>
/// What a conflict increment needs that <see cref="Increment"/> has no git to
/// find out: what the recheck just found, for the prompt, and the question asked
/// again after the session, for the verdict.
/// </summary>
/// <remarks>
/// A delegate rather than a workspace, so that <see cref="Increment"/> stays
/// without git and a test scripts the answer without a fake tree. Both callers
/// build it from their <see cref="Lifecycle"/>.
/// </remarks>
/// <param name="Found">The recheck that decided a session was worth spending - the prompt's facts.</param>
/// <param name="Judge">Fetches and checks every checkout again, and reports what it finds to the board.</param>
public sealed record ConflictRun(Rechecked Found, Func<CancellationToken, Task<Rechecked>> Judge);

/// <summary>
/// One increment: the header, the session, and what became of the ticket.
/// </summary>
/// <remarks>
/// Everything between "here is the dispatch" and "here is what happened", which
/// is the part <c>work</c> and <c>go-to-work</c> have in common. Choosing the
/// ticket stays with the callers, because they choose it differently, and so
/// does the last word, because one of them is talking to somebody sitting there
/// and the other is writing a log nobody will read until morning.
/// </remarks>
/// <param name="tempDirectory">
/// Where the hooks' directory is made - outside every checkout, so wiring them
/// in never shows up in a session's <c>git status</c>. The system's temporary
/// directory unless a test says otherwise.
/// </param>
public sealed class Increment(
    Board board, ISessionRunner sessions, IAgentAdapter adapter, Settings settings, Terminal say,
    IReadOnlyList<CheckoutEntry> checkouts,
    ReadoutState? readout = null, string? tempDirectory = null, Controls? controls = null,
    Func<string, string?, IWorkspace>? workspace = null, Board? quietBoard = null,
    TimeProvider? clock = null, TimeSpan? toolCeiling = null, GlobalJson? pins = null, InstallSlot? installs = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ReadoutState _readout = readout ?? new();
    private readonly string _temp = tempDirectory ?? Path.GetTempPath();
    private readonly Controls? _controls = controls;
    private RunFacts? _facts;

    /// <summary>
    /// What <c>claude --resume</c> would take, read live off the facts a
    /// running session is filling in - null before a session has said its id,
    /// and null when <see cref="RunAsync"/> was never called. Read by a caller
    /// whose call into this instance threw, to say whether there is a session
    /// left to resume.
    /// </summary>
    public string? SessionId => _facts?.SessionId;

    /// <summary>
    /// What a ticket is told when this runner cannot sign a commit and its
    /// project allows only signed ones: which runner, and what git said.
    /// </summary>
    internal static string CannotSignSentence(string runnerName, string why) =>
        $"{(runnerName.Length > 0 ? runnerName : "This runner")} cannot sign commits, and this project allows only signed ones, so it did not start on this ticket.\n\n"
        + (why.Length > 0 ? $"Git said: {why}\n\n" : "Git is not set to sign commits here.\n\n")
        + "The ticket is free for a runner that can.";

    /// <summary>
    /// Lets a ticket go without spawning anything, because this runner cannot sign
    /// a commit and the project allows only signed ones. The first time in a row
    /// is one quiet comment; the second is the stall the board already resumes
    /// by itself, as for any other ticket that keeps coming back. The report
    /// releases the claim as dropped, and is not a run.
    /// </summary>
    public async Task<IncrementReport> CannotSignAsync(
        WorkDto work, SigningCheck signing, string runnerName, CancellationToken ct)
    {
        var report = new IncrementReport
        {
            Key = work.Issue.Key,
            From = work.FromStatus.Name,
            To = work.ToStatus?.Name ?? "?",
            Ended = work.FromStatus.Name,
            CannotSign = true,
            Stalled = true,
            SigningWhy = signing.Why,
            ReleaseOutcome = ClaimOutcomes.Dropped,
            ReleaseFailure = new(
                RunnerFailureKinds.Signing, signing.Why.Length > 0 ? signing.Why : "git is not set to sign commits here"),
        };

        say.Line("");
        say.Line($"hatch: {report.Key} - this project allows only signed commits and this runner cannot sign{(signing.Why.Length > 0 ? $" ({signing.Why})" : "")} - letting it go");

        if (work.LetGo == 0)
        {
            await LetGo.CannotSignAsync(board, say, report.Key, runnerName, signing.Why, ct);
            report.LetGo = true;
            report.Flag = "let go";
            return report;
        }

        int? open = null;
        try
        {
            open = (await board.QuestionsAsync(report.Key, open: true, ct)).Count;
        }
        catch (HatchException e)
        {
            say.Complain(e.Message);
        }

        await FlagStallAsync(report, open, work.LetGo, runnerName, ct);
        return report;
    }

    public async Task<IncrementReport> RunAsync(
        WorkDto work, string root, string model, string effort, bool quiet,
        Claim claim, CancellationToken ct,
        CancellationToken? callerCt = null,
        IReadOnlyList<string>? addDirs = null,
        IReadOnlyList<Checkouts.RepositoryLine>? repositories = null,
        IReadOnlyList<BranchEntry>? branches = null,
        ConflictRun? conflict = null,
        BuildRun? build = null,
        Func<CancellationToken, Task<bool>>? checkTreeUnchanged = null,
        string runnerName = "",
        int incrementNumber = 1,
        IReadOnlyList<RepoSince>? since = null,
        CommitSigning? signing = null)
    {
        // A caller that passes only ct - every call site before this ticket,
        // and every existing test - is comparing ct against itself, so Skipped
        // can never be set by accident. Only a caller wrapping ct in its own
        // linked source (GoToWork.PassAsync, WorkCommand.SpendAsync) passes a
        // real caller apart from it.
        var caller = callerCt ?? ct;

        var report = new IncrementReport
        {
            Key = work.Issue.Key,
            From = work.FromStatus.Name,
            To = work.ToStatus?.Name ?? "?",
            ConflictTrunk = conflict is null ? null : conflict.Found.Trunk ?? Conflicts.Trunk(work.Issue),
            AnsweringKey = work.Answering?.IssueKey,
            MarkedToSplit = work.Kind == WorkKinds.Split,
            ChangeId = work.Changing?.Id,
            ChangeEpics = work.Changing?.Epics.Count ?? 0,
        };
        report.Ended = report.From;
        report.StartedAt = DateTimeOffset.UtcNow;

        say.Lines(Banner.Opening(report, work, model, effort, runnerName, incrementNumber, conflict, build));
        say.Line("");

        _readout.BeginIncrement(
            report.Key, work.Issue.Title, Banner.What(report, conflict, build), work.IssueUrl, report.StartedAt);
        _controls?.SetIncrementRunning(true);

        try
        {
            // What was open before the run, so that what the run asked can be
            // told apart from what was already sitting there. Ids rather than a
            // count: an operator who answered one question in another terminal
            // while this ran would otherwise see the arithmetic come out to zero.
            var before = work.Questions.Where(q => q.Answers.Count == 0 && q.AskedAgain is null).Select(q => q.Id).ToHashSet();

            // A pass over an ambition leaves it where it stands, so a move
            // cannot say it worked. A verdict can: the newest one on each
            // capability, read now and again once the session ends. A read
            // that fails is not known, and not known is never a stall.
            var judging = work.Issue.Type == "ambition" && work.FromStatus.Id == work.ToStatus?.Id
                && work.Kind != WorkKinds.Answer && work.Changing is null;
            var verdictsBefore = judging ? await ReadVerdictsAsync(board, report.Key, ct) : null;

            // The splits already on the ticket, so that the ones this session
            // made can be told apart. Only a named runner's: the event names
            // who made it, and that name is how it is known to be this one.
            var splitsBefore = runnerName.Length > 0 ? await ReadSplitEventsAsync(report.Key, ct) : null;

            // The declines already on a marked ticket, for the same reason.
            var declinesBefore = report.MarkedToSplit && runnerName.Length > 0
                ? await ReadEventsOfAsync(report.Key, "split_declined", ct) : null;

            var facts = new RunFacts();
            _facts = facts;
            var started = DateTimeOffset.UtcNow;

            // The session is stopped the moment the lease goes, and only then: a
            // Ctrl-C comes down the caller's own token, which this is linked to.
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
            claim.OnLost = _ => stopping.Cancel();
            claim.Readout = _readout;
            claim.OnPreempted = p =>
            {
                report.Preempted = true;
                report.PreemptedKey = p.Key;
                report.PreemptedTitle = p.Title;

                // Before the cancel, not after: BeatAsync reads Chatter.Line at
                // the top of the next tick, so this is what gets onto the very
                // next heartbeat - the card and the Runners page say the ticket
                // is being put down while the session is still being torn down.
                claim.Chatter.Line = string.IsNullOrEmpty(p.Key)
                    ? $"putting {report.Key} down - a conversation is taking this runner"
                    : $"putting {report.Key} down for {p.Key} - {p.Title}";
                stopping.Cancel();
            };

            // The repo copy of the playbook file this dispatch was judged
            // against, read fresh right before the spawn - so a session never
            // runs against a brief the trunk has already moved past. Skipped
            // outright for a table-sourced project (no PlaybookFile) or a
            // runner with no checkout of the primary repository.
            if (work.PlaybookFile is { } reference
                && workspace is not null && quietBoard is not null
                && repositories?.FirstOrDefault(r => r.Primary) is { Path: { } primaryPath } primary)
            {
                var ws = workspace(primaryPath, primary.BaseBranch);
                var heads = ws.Heads();
                if (heads?.TrunkSha is { } trunkSha)
                {
                    if (!ws.Fetch())
                    {
                        say.Complain($"hatch: {report.Key} - could not fetch {primary.Remote} to check {reference.Path} - spawning anyway");
                    }
                    else
                    {
                        var blob = ws.ReadBlob(reference.Trunk, reference.Path);
                        if (blob.Outcome == BlobOutcome.Failed)
                        {
                            say.Complain($"hatch: {report.Key} - could not read {reference.Path} on {reference.Trunk} - {blob.Why} - spawning anyway");
                        }
                        else
                        {
                            var hash = blob.Content is { } bytes ? Convert.ToHexStringLower(SHA256.HashData(bytes)) : null;
                            if (hash != reference.Hash)
                            {
                                var sentence = hash is null
                                    ? $"{reference.Path} is missing on {reference.Trunk} at {trunkSha} - this dispatch was judged against {reference.Sha}"
                                    : $"{reference.Path} on {reference.Trunk} has moved since this dispatch was judged - judged at {reference.Sha}, {reference.Trunk} is now at {trunkSha}";

                                say.Complain($"hatch: {report.Key} - {sentence}");

                                try
                                {
                                    await quietBoard.PlaybookFileAsync(
                                        new PlaybookFileRequest(
                                            primary.Remote, reference.Trunk, trunkSha,
                                            blob.Content is { } b ? Convert.ToBase64String(b) : null,
                                            null, runnerName),
                                        ct);
                                }
                                catch (HatchException e)
                                {
                                    say.Complain($"hatch: {report.Key} - could not put the playbook file - {e.Message}");
                                }

                                report.Flag = sentence;
                                report.PlaybookStale = true;
                                report.EndedAt = DateTimeOffset.UtcNow;
                                return report;
                            }
                        }
                    }
                }
                else
                {
                    say.Complain($"hatch: {report.Key} - origin did not answer for {primary.Remote}, so {reference.Path} was not checked - spawning anyway");
                }
            }

            if (pins is not null && (Prompt.BoundForImplementation(work) || conflict is not null || build is not null))
                await MeetPinsAsync(pins, report, root, repositories, ct);

            var result = await SpawnAsync(work, root, model, effort, quiet, facts, claim, stopping, addDirs, repositories, branches, conflict?.Found, build?.Found, since, signing);
            report.ExitCode = result.ExitCode;
            report.SessionId = facts.SessionId;
            report.Cost = facts.CostUsd;

            // A run that ended before its first stream event has nothing in the
            // stream to say why, so what the CLI wrote is kept - scrubbed here,
            // at the one place it is built, so every later reader gets clean text.
            // A run that started keeps nothing extra.
            report.Started = facts.Started;
            report.Spawned = true;
            if (!facts.Started)
            {
                var kept = Scrub.Lines(result.Stray.Concat(result.Stderr));
                report.Kept = string.Join('\n', kept);
                report.KeptLast = kept.LastOrDefault() ?? "";
            }

            if (facts.Result is { } summary)
            {
                report.Turns = summary.Turns;
                report.TotalTokens = summary.Models?.Sum(m =>
                    m.InputTokens + m.OutputTokens + m.CacheCreationTokens + m.CacheReadTokens);
                report.Requests = summary.Requests;
                report.PeakContextTokens = summary.PeakContextTokens;
            }

            report.ClampedAtTokens = facts.ClampedAtTokens;
            report.ClampedAtRequests = facts.ClampedAtRequests;
            report.HardLimitedAtTokens = facts.HardLimitedAtTokens;
            report.HardLimitedAtRequests = facts.HardLimitedAtRequests;

            // Before anything is written anywhere. A lease that went means this
            // runner no longer holds the ticket, and everything below except the
            // work log is a write onto somebody else's increment.
            if (claim.Lost is { } gone)
            {
                if (claim.LostToOthers)
                {
                    report.LostLease = true;
                    report.Flag = $"the claim was taken - {gone}";
                    say.Complain($"hatch: {report.Key} - {gone}");
                    say.Complain("hatch:   the session was stopped; nothing further was written there");
                }
                else if (claim.LostReason == ClaimLostReasons.RunTime)
                {
                    // LostReason is RunTime: the heartbeat answered run-time before,
                    // or instead of, the watcher below getting to fire. Either way
                    // the token is still this runner's - nothing here is somebody
                    // else's increment.
                    report.RunTimeStopped = true;
                    report.RunAfter = facts.RunStoppedAfter ?? _clock.GetUtcNow() - claim.TakenAt;
                    report.RunLimit = facts.RunLimit ?? claim.RunLimit;
                }
                else
                {
                    // LostReason is Quiet: the heartbeat answered quiet before, or
                    // instead of, the watcher below getting to fire. Either way the
                    // token is still this runner's - nothing here is somebody
                    // else's increment.
                    report.QuietStopped = true;
                    report.QuietAfter = facts.QuietStoppedAfter ?? _clock.GetUtcNow() - (claim.Chatter.SaidAt ?? claim.TakenAt);
                    report.QuietLimit = facts.QuietLimit ?? claim.StallLapse;
                }
            }
            else if (facts.QuietStoppedAfter is { } quietAfter)
            {
                report.QuietStopped = true;
                report.QuietAfter = quietAfter;
                report.QuietLimit = facts.QuietLimit;
            }
            else if (facts.RunStoppedAfter is { } runAfter)
            {
                report.RunTimeStopped = true;
                report.RunAfter = runAfter;
                report.RunLimit = facts.RunLimit;
            }

            if (report.Clamped && !claim.LostToOthers)
                await Clamp.CommentAsync(board, say, report.Key, report.ClampedAtTokens!.Value, report.ClampedAtRequests, ct);

            // The note goes up before the bill, so a failure further down cannot
            // lose it - and never after the lease has gone, since it is a write
            // onto the ticket, unlike the meter reading.
            if (!claim.LostToOthers && facts.ReleaseNote is { } note)
                await PostReleaseNoteAsync(facts.ReleaseNoteFor ?? report.Key, note, claim.Token, ct);

            // Before the board is asked anything, so a row exists even when the
            // reads after it fail. Money was spent on that ticket either way, and
            // a meter reading is not a claim to have done the work.
            await PostWorkLogAsync(report, facts, started, work, model, effort, ct);

            // A run that ended in error, or one that ended before it could report
            // at all, may have ended because the account it ran under ran out of
            // Claude usage - read from whatever it said on its way out, never
            // from the claim, which knows nothing about why a session stopped.
            // Never when the lease was lost: the ticket is somebody else's by
            // then.
            //
            // The result event's own text is trusted on any error - it is the
            // CLI's own structured account of how the run ended. The last thing
            // the assistant said is trusted only when there was no result event
            // at all *and* the process exited abnormally: without that second
            // guard, an ordinary crash whose last words happened to quote this
            // very sentence - and this file's own tests do - would read as a
            // usage limit and hide the crash behind a clean-looking wait instead
            // of the three-strikes stall that would otherwise catch it. A crash
            // whose last assistant words quote the limit needs assistant text,
            // and a run that never started has none: what the CLI itself wrote
            // is read whatever the exit code, since it is not the model quoting.
            var said = !report.Started && report.Kept.Length > 0 ? report.Kept
                : facts.Result is { IsError: true } ? facts.ResultText
                : facts.Result is null && result.ExitCode != 0 ? facts.ResultText ?? facts.LastAssistantText
                : null;

            var endedAt = _clock.GetUtcNow();
            if (!claim.LostToOthers && claim.Preempted is null && adapter.RecogniseLimit(said, endedAt, _clock.LocalTimeZone) is { } hit)
            {
                if (facts.Usage?.FirstOrDefault(w => w.Window == hit.Window) is { ResetsAt: { } resetsAt } && resetsAt > endedAt)
                {
                    report.UsageLimitResetAt = TimeZoneInfo.ConvertTime(resetsAt, _clock.LocalTimeZone);
                    report.UsageLimitResetKnown = true;
                    report.UsageLimitPassed = false;
                }
                else
                {
                    report.UsageLimitResetAt = hit.ResetAt;
                    report.UsageLimitResetKnown = hit.ResetKnown;
                    report.UsageLimitPassed = hit.Passed;
                }
                report.UsageLimitWindow = hit.Window;
                report.AgentDisplayName = adapter.DisplayName;

                var streamWindow = facts.Usage?.FirstOrDefault(w => w.Window == hit.Window);
                var fromStream = streamWindow is { ResetsAt: { } streamResetsAt } && streamResetsAt > endedAt;
                var branch = fromStream ? "stream" : hit.Passed ? "passed-retry" : "parsed";
                say.Line($"hatch: {report.Key} - exhausted-wait set by recognised limit ({branch}): " +
                    $"said=\"{said}\" endedAt={endedAt:O} ({TimeZoneInfo.ConvertTime(endedAt, _clock.LocalTimeZone):O} local) " +
                    $"window={hit.Window} hit.ResetAt={hit.ResetAt:O} hit.ResetKnown={hit.ResetKnown} hit.Passed={hit.Passed} " +
                    $"facts.Usage[{hit.Window}].ResetsAt={(streamWindow?.ResetsAt is { } sr ? sr.ToString("O") : "none")}");

                say.Line("");
                say.Line(report.UsageLimitPassed
                    ? $"hatch: {report.Key} - out of {adapter.DisplayName} usage, the reset it named has just passed - trying again at {UsageLimit.Clock(report.UsageLimitResetAt!.Value, report.UsageLimitResetKnown)}"
                    : report.UsageLimitResetKnown
                    ? $"hatch: {report.Key} - out of {adapter.DisplayName} usage, resets {UsageLimit.Clock(report.UsageLimitResetAt!.Value, report.UsageLimitResetKnown)}"
                    : $"hatch: {report.Key} - out of {adapter.DisplayName} usage, and the reset time could not be read - treating it as an hour away");
            }

            // A model the account cannot spawn is a second kind of session that
            // ended for a reason that is not the ticket's: released unservable,
            // so the board can keep this model off the runner's list. Never
            // when a usage limit was recognised - that sentence wins - nor
            // when the lease was lost or the ticket was put down.
            if (!claim.LostToOthers && claim.Preempted is null && !report.UsageLimited
                && adapter.RecogniseModelRefusal(said, endedAt, _clock.LocalTimeZone) is { } refused)
            {
                var refusedModel = string.IsNullOrWhiteSpace(model) ? refused.Model : model;
                report.Unservable = true;
                report.UnservableModel = refusedModel;
                report.UnservableUntil = refused.ResetAt
                    ?? facts.Usage?.FirstOrDefault(w => w.Window == "weeklyModel" && w.ResetsAt > endedAt
                        && !string.IsNullOrEmpty(refusedModel) && w.Label.Contains(refusedModel, StringComparison.OrdinalIgnoreCase))?.ResetsAt;
                if (report.UnservableUntil is { } until)
                    report.UnservableUntil = TimeZoneInfo.ConvertTime(until, _clock.LocalTimeZone);
                report.ReleaseOutcome = ClaimOutcomes.Unservable;

                say.Line("");
                say.Line($"hatch: {report.Key} - {refusedModel} was refused, not spawnable on this account");
            }

            // A session whose agent is signed out of its account is a third
            // kind of session that ended for a reason that is not the
            // ticket's: the ticket goes back untouched, and the runner pauses
            // at once rather than waiting a second run to notice the same
            // thing twice. Read whether or not the agent ever started a
            // stream - a sign-out partway through one still ends this way -
            // but never when a usage limit or a model refusal already won,
            // nor when the lease was lost or the ticket was put down.
            if (!claim.LostToOthers && claim.Preempted is null && !report.UsageLimited && !report.Unservable
                && adapter.RecogniseAuthFailure(said) is { } signedOut)
            {
                report.AuthFailed = true;
                report.AuthFailedLine = signedOut.Sentence;
                report.ReleaseOutcome = ClaimOutcomes.Unstarted;
                report.ReleaseFailure = new(RunnerFailureKinds.AgentSignedOut, signedOut.Sentence);

                say.Line("");
                say.Line($"hatch: {report.Key} - the agent is signed out ({signedOut.Sentence}) - sign in on this machine");
            }

            // A session whose agent never started - and for which nothing above
            // gives a better reason - left the ticket untouched, and is
            // released unstarted: not a let-go, not a stall. Never in quiet
            // mode, which prints no init, so a quiet run that crashed after
            // real work reads as never started too; never when the token was
            // cancelled, which is a skip or Ctrl-C and not an agent that would
            // not start; and a quiet or run-time stop keeps its own verdict.
            // Nor when the agent is signed out instead - a stderr-only run with
            // nothing started is otherwise both at once.
            if (!report.Started && !quiet && !ct.IsCancellationRequested
                && !claim.LostToOthers && claim.Preempted is null
                && !report.UsageLimited && !report.Unservable && !report.AuthFailed
                && !report.QuietStopped && !report.RunTimeStopped)
            {
                report.Unstarted = true;
                report.ReleaseOutcome = ClaimOutcomes.Unstarted;
                report.ReleaseFailure = new(
                    RunnerFailureKinds.AgentNotStarting,
                    report.KeptLast.Length > 0 ? report.KeptLast : "the agent started no session");

                say.Line("");
                say.Line($"hatch: {report.Key} - the agent never started on this runner, going on to the next");
            }

            // Everything from here on reads from or writes to the board, all of
            // it through the same token a Ctrl-C cancels. The spawn above
            // already answers a cancellation by stopping the session and
            // returning normally, but a signal caught this much later - between
            // the session ending and the last of these calls - has nothing left
            // running to stop, and would otherwise unwind out of this method
            // with no report at all: an opening banner with no closing one. So
            // it is caught here instead, and the report closes with whatever it
            // already knows.
            try
            {
                // Where the ticket actually ended up, asked of the board rather
                // than of the session. An increment that says it did the work
                // and leaves the ticket in the column it found it in did not do
                // the work, and this is the read that can tell the difference -
                // unless it filed work under the ticket instead, which the
                // board can see just as well as a move.
                try
                {
                    var later = await board.WorkAsync(checkouts, report.Key, !claim.LostToOthers ? claim.Token : null, ct);
                    report.Ended = later?.FromStatus.Name ?? report.From;
                    report.EndedInReview = later?.InReview ?? false;
                    report.Filed = later?.Children.Select(c => c.Key).Except(work.Children.Select(c => c.Key)).ToList() ?? [];
                    report.Designed = work.Issue.DesignDoneAt is null && later?.Issue.DesignDoneAt is not null;

                    if (verdictsBefore is not null && await ReadVerdictsAsync(board, report.Key, ct) is { } verdictsAfter)
                    {
                        report.Judged = verdictsAfter
                            .Where(a => !verdictsBefore.TryGetValue(a.Key, out var was) || was != a.Value)
                            .Select(a => a.Key).ToList();
                    }

                    // A split is work, though the ticket may not have moved.
                    if (splitsBefore is not null)
                        report.Splits = await ReadSplitsAsync(report.Key, splitsBefore, runnerName, ct);

                    // So is a decline: the ticket stays where it was, and the board holds the runner's own word.
                    if (declinesBefore is not null && await ReadEventsOfAsync(report.Key, "split_declined", ct) is { } declinesAfter)
                    {
                        var seenDeclines = declinesBefore.Select(e => e.Id).ToHashSet();
                        report.Declined = declinesAfter.Any(e => !seenDeclines.Contains(e.Id)
                            && string.Equals(e.Actor, runnerName, StringComparison.Ordinal));
                    }

                    // A conflict or a build increment is judged by the branch,
                    // below, and not by the column: it starts and ends in
                    // review, so "did not move" is what success looks like. The
                    // column is still read and still reported.
                    if (report.Ended != report.From) report.Moved = true;
                    else if (conflict is null && build is null && work.Answering is null && work.Changing is null && report.Filed.Count == 0 && report.Judged.Count == 0 && !report.Designed && !report.Split && !report.Declined) report.Stalled = true;
                }
                catch (HatchException e)
                {
                    // Not knowing where it ended up is not the same as knowing
                    // it went nowhere. A stall is written on the ticket in front
                    // of a person, so a read that did not happen must not
                    // become one.
                    say.Complain(e.Message);
                    report.Flag ??= "where it ended up is not known - the board did not answer";
                }

                // The verdict on a conflict increment: the branch on origin,
                // fetched now, asked of git again. Never when the lease was
                // lost - the ticket is somebody else's by then, and what the
                // board is told about its branch is theirs to say. Never on a
                // usage limit either: there is no fix to judge, only a session
                // that did not finish.
                if (conflict is not null && !claim.LostToOthers && !report.UsageLimited && !report.Unservable && !report.Unstarted && !report.AuthFailed && !report.Preempted) await JudgeAsync(report, conflict, ct);

                // The same for a build increment, and the same reason: what it
                // did is on origin's branch. Whether that fixed the build is the
                // board's to say, later, when the build on the new tip has run.
                if (build is not null && !claim.LostToOthers && !report.UsageLimited && !report.Unservable && !report.Unstarted && !report.AuthFailed && !report.Preempted) await JudgeBuildAsync(report, build, ct);

                // The verdict on a change increment: the outcomes on the board,
                // read again. A change session moves nothing, so the column
                // above could not say whether it worked. Same guards as the
                // others, plus HardLimited: a session stopped for crossing its
                // hard limit has no finished outcomes to count.
                if (work.Changing is { } changing && !claim.LostToOthers && !report.UsageLimited && !report.Unservable && !report.Unstarted && !report.AuthFailed && !report.Preempted && !report.HardLimited)
                    await JudgeChangeAsync(report, changing, ct);

                // The verdict on a check increment: the tree first - a check
                // that left anything uncommitted or moved HEAD is not one
                // whose verdict belongs on the ticket - then the apply call
                // itself. Same guards as the other two judgments, plus
                // HardLimited: a check that was stopped for crossing its hard
                // limit has nothing finished to apply either.
                if (checkTreeUnchanged is not null && !claim.LostToOthers && !report.UsageLimited && !report.Unservable && !report.Unstarted && !report.AuthFailed && !report.Preempted && !report.HardLimited)
                    await JudgeCheckAsync(report, work, claim, checkTreeUnchanged, ct);

                // A plain increment's session may have written no work-log
                // title, or its result event may have come back is_error -
                // either way its own account cannot be trusted, which is
                // recorded regardless of what the board read above found. But
                // that is only forced into a stall when the board read itself
                // found nothing: a move or a filed child is real whether or
                // not the session said so, and stands. A conflict, build or
                // check increment already has its own independent,
                // git-verified refusal (JudgeAsync's still-conflicts branch,
                // JudgeBuildAsync's still-failing branch, JudgeCheckAsync's
                // applied-is-null branch) and must keep final say over its
                // own verdict, so this is guarded off for all three.
                if (conflict is null && build is null && checkTreeUnchanged is null
                    && (facts.Result?.Title is null || facts.Result is { IsError: true }))
                {
                    report.NoWorkLog = facts.Result?.Title is null;
                    report.ResultErrored = facts.Result is { IsError: true };
                    if (report.Done.Length == 0) (report.Moved, report.Stalled) = (false, true);
                }

                // Whatever the session asked for on its way out. This is the
                // half of the loop that makes asking worth doing: an unattended
                // run's questions are the one thing in its output that somebody
                // has to act on, and they would otherwise be a paragraph in the
                // middle of a transcript nobody scrolls back through.
                int? open = null;
                try
                {
                    var after = await board.QuestionsAsync(report.Key, open: true, ct);
                    open = after.Count;

                    var asked = after.Where(q => !before.Contains(q.Id)).ToList();
                    report.Asked = asked.Count;

                    if (asked.Count > 0)
                    {
                        say.Line("");
                        say.Line($"--- {report.Key} asked {asked.Count} question(s) ---");
                        say.Line("");
                        foreach (var line in Questions.Draw(asked, board.Client.Origin)) say.Line(line);
                        say.Line($"  hatch answer {report.Key}");
                        say.Line($"  {board.Client.Origin}/issues/{report.Key}");
                    }
                }
                catch (HatchException e)
                {
                    say.Complain(e.Message);
                }

                // Whether the session recused this runner from the ticket. A
                // fresh issue read, not the dispatch read above: that one is
                // what work was handed out against, and may one day refuse an
                // omitted runner. The runner's name newly among the ticket's
                // own omitted runners is the recusal; a name already there at
                // dispatch is somebody else's earlier call, and a read that
                // fails is not a recusal at all.
                try
                {
                    var now = await board.IssueAsync(report.Key, ct);
                    var own = now?.OmittedRunnersOwn.FirstOrDefault(o =>
                        string.Equals(o.Runner, runnerName, StringComparison.Ordinal));
                    if (runnerName.Length > 0 && own is not null
                        && !work.Issue.OmittedRunnersOwn.Any(o => string.Equals(o.Runner, runnerName, StringComparison.Ordinal)))
                    {
                        report.Recused = true;
                        report.RecusedReason = own.Reason;
                    }
                }
                catch (HatchException e)
                {
                    say.Complain(e.Message);
                }

                // And if the board says nothing happened, say so on the ticket -
                // once quietly, and only the second time in a row with a flag.
                // Not for an increment whose lease went: writing a stall onto a
                // ticket another runner now holds would flag their increment as
                // ours, and the ticket did not move because we stopped - which
                // the loop already knows. And not for a usage limit: that is not
                // a stall, it is the one increment kind whose ticket is left
                // clean and unquestioned on purpose. Nor a refused model, for
                // the same reason.
                //
                // A recusal comes first: the session said, in the one place
                // that says it, that this runner should not have this ticket,
                // and the ticket is free for another runner the moment the
                // claim is released. It wins over a question asked alongside
                // it, and it is neither commented nor stalled - the omission
                // already carries the reason.
                //
                // Stalled and Moved are not mutually exclusive here: a conflict
                // or build increment is judged by its branch above, and can move
                // the ticket to a new column while still leaving that branch
                // unresolved. This guard runs regardless, so the branch is still
                // said - but see below for who wins the claim's own verdict.
                //
                // A session that never started is neither: it had no chance to
                // move anything, so it leaves one comment, with what the CLI
                // wrote, and is released unstarted.
                if (report.Unstarted && !report.Moved && report.Filed.Count == 0)
                    await LetGo.UnstartedAsync(board, say, report.Key, report.Kept, report.ExitCode, ct);

                // A signed-out agent is neither either, for the same reason -
                // but its comment must not say the ticket was left untouched:
                // the stream may have started and done some of it before the
                // account dropped. One comment, no resume line, no stall mark.
                if (report.AuthFailed && !report.Moved && report.Filed.Count == 0)
                    await LetGo.SignedOutAsync(board, say, report.Key, report.AuthFailedLine ?? "", ct);

                if (report.Stalled && !report.Split && !report.LostLease && !report.UsageLimited && !report.Unservable && !report.Unstarted && !report.AuthFailed && !report.Preempted && !report.HardLimited)
                {
                    if (report.Recused)
                    {
                        report.ReleaseOutcome = ClaimOutcomes.Recused;
                        report.Flag = "recused";
                        say.Line("");
                        say.Line($"hatch: {report.Key} - {runnerName} recused itself ({report.RecusedReason ?? "no reason given"}), going on to the next");
                    }
                    else if (report.Asked > 0)
                    {
                        // The session already asked its own question on the way
                        // out, and a question already does everything a stall
                        // comment would: it blocks the next dispatch and badges
                        // the card. A second comment here would say the same
                        // thing back in different words.
                        report.ReleaseOutcome = ClaimOutcomes.Worked;
                    }
                    else if (work.LetGo == 0)
                    {
                        await StepOffAsync(report, work, model, runnerName, ct);

                        // The first increment in a row to leave this ticket
                        // where it found it is let go of quietly rather than
                        // flagged: most of the time whatever happened is
                        // weather, and a retry a few minutes later just works.
                        // The ticket goes straight back onto the board, free
                        // for the next pass to try again - one comment saying
                        // why, and what to resume, and nothing that blocks it.
                        var why = report.QuietStopped
                            ? report.QuietWhy
                            : report.RunTimeStopped
                            ? report.RunTimeWhy
                            : !report.Started && report.Kept.Length > 0
                            ? "the session ended before it started"
                            : said is { Length: > 0 }
                            ? $"the session ended with an error - \"{said}\""
                            : "the session ended without moving it";

                        await LetGo.LeftAsync(
                            board, say, adapter, report.Key, why, report.SessionId, ct,
                            kept: report.Kept.Length > 0 ? report.Kept : null,
                            steppedOff: report.SteppedOff ? SteppedOffSentence(report, runnerName) : null);
                        report.LetGo = true;
                        report.Flag = "let go";
                        report.ReleaseOutcome = ClaimOutcomes.Dropped;
                        if (report.QuietStopped) report.ReleaseReason = ClaimLostReasons.Quiet;
                        else if (report.RunTimeStopped) report.ReleaseReason = ClaimLostReasons.RunTime;
                        else if (!report.Started || said is { Length: > 0 }) report.ReleaseReason = ClaimLostReasons.Error;
                        say.Line("");
                        say.Line($"hatch: {report.Key} moved nothing - let go, and going on to the next");
                        if (report.SteppedOff) say.Line($"hatch: {report.Key} - {runnerName} stepped off it after a stalled local attempt on {report.LocalModelRan}");
                    }
                    else
                    {
                        // The second increment in a row to do the same thing:
                        // whatever the first one quietly let go of has
                        // repeated, and that is worth a person's eye - flagged
                        // exactly as every stall used to be, before this ticket.
                        await StepOffAsync(report, work, model, runnerName, ct);
                        await FlagStallAsync(report, open, work.LetGo, runnerName, ct);
                        report.ReleaseOutcome = ClaimOutcomes.Dropped;
                        if (report.QuietStopped) report.ReleaseReason = ClaimLostReasons.Quiet;
                        else if (report.RunTimeStopped) report.ReleaseReason = ClaimLostReasons.RunTime;
                        else if (!report.Started || said is { Length: > 0 }) report.ReleaseReason = ClaimLostReasons.Error;
                    }
                }

                // The claim's own verdict: worked for anything that changed
                // something on the ticket's behalf, and that always wins over a
                // stall reported alongside it - a conflict or build increment
                // that moved the ticket did work, whatever its branch still
                // needs, and a recusal that moved it too. Left at whatever the
                // guard above decided (Recused, Dropped, or
                // still null) for everything else - a lost lease, a usage
                // limit, and the "not known" reads above never reach a verdict
                // at all.
                //
                // Verdicts alone are not work when the session was cut short:
                // a pass that judged some capabilities and then ran out of
                // usage (or lost its lease, or was stopped) carved nothing, so
                // counting it would fold its ambition until an epic closes.
                // It keeps whatever the guards above gave it - no outcome for
                // most causes, unstarted for a signed-out agent. A pass that
                // moved or filed something is still worked.
                bool cutShort = report.LostLease || report.UsageLimited || report.Unstarted || report.AuthFailed
                    || report.HardLimited || report.QuietStopped || report.RunTimeStopped;
                if (report.Preempted) report.ReleaseOutcome = ClaimOutcomes.Preempted;
                else if (!report.Unservable && (report.Moved || report.Resolved || report.FixPushed || report.Filed.Count > 0 || (report.Judged.Count > 0 && !cutShort) || report.ChangeWorkedOut || report.Designed || report.Split || report.Declined)) report.ReleaseOutcome = ClaimOutcomes.Worked;
                // An answering session moves nothing and files nothing whether
                // it answered or declined, and the board skips a question only
                // once a worked row names it - so a normal end is worked, and
                // a stall (no work-log, or an errored run) is still a stall.
                else if (work.Answering is not null && !report.Stalled && !report.Recused && !report.Unservable && !cutShort) report.ReleaseOutcome = ClaimOutcomes.Worked;
                // A session that ran out of usage and moved nothing gives the
                // ticket back as usage-limited: the account ran out, not the
                // increment. The runner has written nothing on the ticket for it.
                else if (report.UsageLimited && !report.LostLease && !report.Unservable) report.ReleaseOutcome = ClaimOutcomes.UsageLimited;
            }
            catch (OperationCanceledException)
            {
                // The only place both tokens are visible: ct is what this
                // method operated with, and caller is what an actual Ctrl-C
                // would have cancelled. A skip cancels only the former, so a
                // cancellation that leaves the latter untouched is the
                // keyboard's k and not an interrupt.
                if (ct.IsCancellationRequested && !caller.IsCancellationRequested)
                {
                    report.Skipped = true;
                }
                else
                {
                    report.Interrupted = true;
                    report.Flag ??= "interrupted - nothing further could be read or written";
                }
            }

            report.EndedAt = DateTimeOffset.UtcNow;
            return report;
        }
        finally
        {
            _readout.EndIncrement();
            _controls?.SetIncrementRunning(false);
        }
    }

    // ---- Splits ----

    /// <summary>The ticket's <c>split_off</c> events, or null where they could not be read.</summary>
    private Task<IReadOnlyList<IssueEventDto>?> ReadSplitEventsAsync(string key, CancellationToken ct) =>
        ReadEventsOfAsync(key, "split_off", ct);

    /// <summary>The ticket's events of one kind, or null where they could not be read, which is said.</summary>
    private async Task<IReadOnlyList<IssueEventDto>?> ReadEventsOfAsync(string key, string kind, CancellationToken ct)
    {
        try
        {
            return await board.EventsAsync(key, ct, [kind]);
        }
        catch (HatchException e)
        {
            say.Complain(e.Message);
            return null;
        }
    }

    /// <summary>
    /// The splits made since <paramref name="before"/> was read, by this runner's name. A new event of role
    /// <c>made</c> names the parked epic, and the count is on the epic's own event. A cut also writes an event
    /// with the <c>criteria</c> that moved, which names the new half; the <c>made</c> event of the same instant is
    /// the same cut, so it is not counted twice.
    /// </summary>
    private async Task<IReadOnlyList<SplitMade>> ReadSplitsAsync(
        string key, IReadOnlyList<IssueEventDto> before, string runnerName, CancellationToken ct)
    {
        if (await ReadSplitEventsAsync(key, ct) is not { } after) return [];

        var seen = before.Select(e => e.Id).ToHashSet();
        var fresh = after
            .Where(e => !seen.Contains(e.Id) && string.Equals(e.Actor, runnerName, StringComparison.Ordinal))
            .OrderBy(e => e.Id)
            .ToList();
        var cutAt = fresh.Where(e => Moved(e) is not null).Select(e => e.At).ToHashSet();

        var splits = new List<SplitMade>();
        foreach (var e in fresh)
        {
            if (Moved(e) is { } criteria)
            {
                if (Text(e, "to") is { } half) splits.Add(new SplitMade(half, criteria, Criteria: true));
                continue;
            }

            if (Text(e, "role") != "made" || cutAt.Contains(e.At) || Text(e, "to") is not { } epic) continue;

            var events = await ReadSplitEventsAsync(epic, ct);
            int? setAside = null;
            if (events?.FirstOrDefault(e => Text(e, "role") == "new")?.Payload is { } payload
                && payload.TryGetProperty("setAside", out var count) && count.TryGetInt32(out var n))
                setAside = n;

            splits.Add(new SplitMade(epic, setAside));
        }

        return splits;

        static int? Moved(IssueEventDto e) =>
            e.Payload is { ValueKind: JsonValueKind.Object } payload
            && payload.TryGetProperty("criteria", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.GetArrayLength()
                : null;

        static string? Text(IssueEventDto e, string name) =>
            e.Payload is { ValueKind: JsonValueKind.Object } payload
            && payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    // ---- The verdict ----

    /// <summary>
    /// What became of a conflict, asked of git and not of the column.
    /// </summary>
    /// <remarks>
    /// Three answers, and only one of them is a stall. Nothing conflicts any
    /// more: resolved, and reported as such. Something still does: a stall,
    /// flagged like any other, with the files named - a conflict nobody can
    /// resolve costs one increment and not a night. And a check that could not be
    /// made is neither: not knowing is not the same as knowing it went nowhere,
    /// which is the rule the column read above follows too.
    /// </remarks>
    private async Task JudgeAsync(IncrementReport report, ConflictRun conflict, CancellationToken ct)
    {
        Rechecked judged;
        try
        {
            judged = await conflict.Judge(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            say.Complain($"hatch: {report.Key} - could not check whether its branch still conflicts - {e.Message}");
            report.Flag ??= "whether the branch still conflicts is not known - the check failed";
            return;
        }

        report.ConflictTrunk = judged.Trunk ?? report.ConflictTrunk;

        if (judged.Conflicts.Count > 0)
        {
            report.Stalled = true;
            report.StillConflicting = judged.Files;
            say.Line("");
            say.Line($"hatch: {report.Key} still conflicts with {report.ConflictTrunk} in {judged.Files.Count} file(s): {string.Join(", ", judged.Files)}");
            return;
        }

        if (judged.Unknown)
        {
            say.Complain($"hatch: {report.Key} - whether its branch still conflicts with {report.ConflictTrunk} could not be checked");
            report.Flag ??= "whether the branch still conflicts is not known - the check could not be made";
            return;
        }

        report.Resolved = true;
        say.Line("");
        say.Line($"hatch: {report.Key} conflicts with {report.ConflictTrunk} resolved");
    }

    /// <summary>
    /// What became of a change, asked of the board and not of the column: every
    /// epic the dispatch named has an outcome recorded for it, or one does not.
    /// </summary>
    /// <remarks>
    /// Two answers, and only one of them is a stall. Every outcome is there:
    /// worked out. Some are missing: a stall, with the epics named. A read that
    /// failed, or a change the board no longer lists, is neither - not knowing
    /// is not the same as knowing nothing was recorded, which is the rule the
    /// column read follows too.
    /// </remarks>
    private async Task JudgeChangeAsync(IncrementReport report, WorkChangeDto changing, CancellationToken ct)
    {
        ChangeDto? change;
        try
        {
            change = (await board.ChangesAsync(report.Key, ct)).FirstOrDefault(c => c.Id == changing.Id);
        }
        catch (HatchException e)
        {
            say.Complain($"hatch: {report.Key} - could not read the outcomes on change {changing.Id} - {e.Message}");
            report.Flag ??= "whether the change was worked out is not known - the board did not answer";
            return;
        }

        if (change is null)
        {
            say.Complain($"hatch: {report.Key} - change {changing.Id} is no longer on the board");
            report.Flag ??= "whether the change was worked out is not known - the board no longer lists it";
            return;
        }

        var recorded = change.Outcomes.Select(o => o.EpicKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = changing.Epics.Select(e => e.Key).Where(k => !recorded.Contains(k)).ToList();
        if (missing.Count == 0)
        {
            report.ChangeWorkedOut = true;
            say.Line("");
            say.Line($"hatch: {report.Key} change {changing.Id} worked out - an outcome on each of {changing.Epics.Count} epic(s)");
            return;
        }

        report.ChangeMissing = missing;
        report.Stalled = true;
        say.Line("");
        say.Line($"hatch: {report.Key} change {changing.Id} still has no outcome for {string.Join(", ", missing)}");
    }

    /// <summary>
    /// What became of a failing build, asked of origin's branch and not of the
    /// column - and not of the build, which will not have run by the time the
    /// session ends.
    /// </summary>
    /// <remarks>
    /// Three answers, and only one of them is a stall. A new tip was pushed: a
    /// fix, reported as one, with the build on it pending - the runner has
    /// already told the board so, marked as a build increment's, so that if the
    /// build fails again the board asks and no other agent is sent. The tip did
    /// not move: a stall, flagged like any other with the checks named, so a build
    /// nobody can fix costs one increment and not a night. And a tip that could
    /// not be read is neither, which is the rule the column read follows too.
    /// </remarks>
    private async Task JudgeBuildAsync(IncrementReport report, BuildRun build, CancellationToken ct)
    {
        report.BuildBranch = build.Found.StillFailing.FirstOrDefault()?.Branch;
        report.BuildSha = build.Found.StillFailing.FirstOrDefault()?.TipSha;

        BuildJudged judged;
        try
        {
            judged = await build.Judge(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            say.Complain($"hatch: {report.Key} - could not check whether a fix was pushed - {e.Message}");
            report.Flag ??= "whether a fix was pushed is not known - the check failed";
            return;
        }

        if (judged.Pushed)
        {
            report.FixPushed = true;
            say.Line("");
            say.Line($"hatch: {report.Key} fix pushed - the build on it is pending");
            return;
        }

        if (judged.Unknown)
        {
            say.Complain($"hatch: {report.Key} - whether a fix was pushed could not be checked");
            report.Flag ??= "whether a fix was pushed is not known - origin's branch could not be read";
            return;
        }

        report.Stalled = true;
        report.StillFailing = build.Found.Names;
        say.Line("");
        say.Line($"hatch: {report.Key} pushed nothing - its build still fails ({string.Join(", ", report.StillFailing)})");
    }

    /// <summary>
    /// What became of a check session: the tree first, since a verdict about a
    /// tree the session left changed is not this ticket's to apply, then the
    /// server's own read of what the verdict was and where it moved the ticket.
    /// Sets <see cref="IncrementReport.Moved"/> and <see cref="IncrementReport.Stalled"/>
    /// unconditionally - overriding whatever the plain column read already set
    /// them to - so a child filed mid-session never reads as this check's own
    /// progress.
    /// </summary>
    private async Task JudgeCheckAsync(
        IncrementReport report, WorkDto work, Claim claim, Func<CancellationToken, Task<bool>> treeUnchanged, CancellationToken ct)
    {
        bool clean;
        try
        {
            clean = await treeUnchanged(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            say.Complain($"hatch: {report.Key} - could not verify the tree after the check - {e.Message}");
            report.Flag ??= "whether the check's tree is clean is not known - the check failed";
            return;
        }

        if (!clean)
        {
            (report.Moved, report.Stalled) = (false, true);
            report.CheckReason = "the check changed the tree, so its verdict was not applied";
            say.Line("");
            say.Line($"hatch: {report.Key} left its tree changed - the check's verdict was not applied");
            return;
        }

        IssueDto? applied;
        try
        {
            applied = await board.VerdictAsync(checkouts, report.Key, claim.Token, ct);
        }
        catch (HatchException e)
        {
            say.Complain(e.Message);
            report.Flag ??= "whether the check's verdict was applied is not known - the apply call failed";
            return;
        }

        if (applied is null)
        {
            (report.Moved, report.Stalled) = (false, true);
            report.CheckReason = "the check ended without a verdict";
            say.Line("");
            say.Line($"hatch: {report.Key} ended without a verdict - nothing was applied");
            return;
        }

        report.Ended = work.Statuses?.FirstOrDefault(s => s.Id == applied.StatusId)?.Name ?? report.Ended;
        report.Moved = applied.StatusId != work.FromStatus.Id;
        report.Stalled = !report.Moved;
        say.Line("");
        say.Line(report.Moved
            ? $"hatch: {report.Key} {work.FromStatus.Name} -> {report.Ended}"
            : $"hatch: {report.Key} held in \"{report.Ended}\" - a second consecutive fail");
    }

    // ---- The session ----

    /// <summary>
    /// The hard limit sits this far above the playbook's own budget: a 5M-token
    /// budget's hard limit is <c>5_000_000 * HardLimitMultiplierNumerator /
    /// HardLimitMultiplierDenominator</c>, computed in whole tokens so a budget
    /// never drifts through <c>decimal</c> or a floating multiply.
    /// </summary>
    private const long HardLimitMultiplierNumerator = 3;
    private const long HardLimitMultiplierDenominator = 2;

    /// <summary>
    /// Before a development session, installs the .NET SDK a checkout's <c>global.json</c> pins where the
    /// machine lacks it, and says so on the ticket. Whatever comes of it, the session still starts: it
    /// can recuse as it does today. A failed install is also named on the release and recorded for the
    /// next beat.
    /// </summary>
    private async Task MeetPinsAsync(
        GlobalJson pins, IncrementReport report, string root, IReadOnlyList<Checkouts.RepositoryLine>? repositories,
        CancellationToken ct)
    {
        const string id = "dotnet";
        var key = report.Key;
        string? tried = null, failed = null, standing = null, installed = null;
        var met = false;

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var directories = (repositories ?? []).Select(r => r.Path).OfType<string>().Distinct(comparer).ToList();
        if (directories.Count == 0) directories.Add(root);

        foreach (var directory in directories)
        {
            var verdict = await pins.CheckAsync(directory, ct);
            met |= verdict.PinMet;
            standing ??= verdict.Standing;
            if (verdict.Outcome == GlobalJson.Outcome.Installed) installed ??= verdict.Version;
            if (verdict.Outcome == GlobalJson.Outcome.Unmet)
            {
                tried ??= verdict.Version;
                failed ??= verdict.Comment;
            }

            if (verdict.Comment is not { } comment) continue;

            try
            {
                await board.CommentAsync(key, comment, ct);
            }
            catch (HatchException e)
            {
                say.Complain($"hatch: {key} - could not write the .NET SDK note on the ticket - {e.Message}");
            }
        }

        // Recorded once for the whole pass, so a second checkout's met pin cannot
        // clear the failure of the first.
        if ((failed ?? standing) is { } why) installs?.Record(InstallSlot.Pin, id, why);
        else if (met || installed is not null) installs?.Record(InstallSlot.Pin, id, null);

        if (failed is not null)
        {
            report.ReleaseFailure = new(RunnerFailureKinds.Install, $"{id}: {InstallSlot.OneLine(failed)}");
            report.InstallLine = $"Could not install {id} {tried}";
        }
        else if (installed is not null)
        {
            report.InstallLine = $"Installed {id} {installed}";
        }
    }

    private async Task<SessionResult> SpawnAsync(
        WorkDto work, string root, string model, string effort, bool quiet,
        RunFacts facts, Claim claim, CancellationTokenSource stopping,
        IReadOnlyList<string>? addDirs, IReadOnlyList<Checkouts.RepositoryLine>? repositories,
        IReadOnlyList<BranchEntry>? branches, Rechecked? conflict, BuildFound? build,
        IReadOnlyList<RepoSince>? since, CommitSigning? signing)
    {
        var ct = stopping.Token;

        // Races the server's own quiet-claim rule to the same deadline, a
        // margin early, so the session is stopped by the runner that is
        // actually watching it rather than by a heartbeat refused out from
        // under a process still running. Covers both the streamed and the
        // --quiet path alike, since neither one otherwise learns the claim
        // has gone quiet until its next heartbeat - which a --quiet session
        // never sends at all.
        await using var quietWatch = claim.StallLapse is { } lapse && lapse > TimeSpan.Zero
            ? new Probing(ct2 => WatchQuietAsync(work.Issue.Key, facts, claim, lapse, stopping, ct2), ct)
            : null;

        // Covers both the streamed and --quiet path alike, same as the quiet
        // watch above - a cap the playbook names, timed from the take.
        await using var runWatch = claim.RunLimit is { } cap && cap > TimeSpan.Zero
            ? new Probing(ct2 => WatchRunTimeAsync(work.Issue.Key, facts, claim, cap, stopping, ct2), ct)
            : null;

        // The hooks a message sent while this runs reaches the session by. Made
        // for this increment and deleted with it, in a directory of its own.
        using var hooks = adapter.WriteHooks(_temp, work.Issue.Key, SessionHooks.Binary(Environment.ProcessPath),
            SessionHooks.Rtk(Environment.GetEnvironmentVariable("HATCH_RTK"), Environment.GetEnvironmentVariable("PATH")));
        if (hooks is null && adapter.CanHook)
            say.Complain($"hatch: {work.Issue.Key} - could not write the hooks a message reaches the session by; one sent now waits for the next session");

        var budget = work.Playbook?.Budget is { } m ? m * 1_000_000L : (long?)null;
        if (budget is { } limitTokens && hooks is not null)
        {
            try
            {
                File.WriteAllText(hooks.Budget, limitTokens.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A budget that cannot be written must not fail the increment -
                // a --quiet session's hook simply has nothing to clamp against.
            }
        }

        var prompt = Prompt.Compose(work, repositories, branches, conflict, build, since, signing);
        var render = adapter.CreateReader(root, facts, model);
        var request = new SessionRequest(root, model, effort, prompt, quiet, addDirs, hooks?.Opaque, work.Playbook?.DeniedTools ?? [],
            SessionId: facts.SessionId, Settings: settings)
        {
            Unsigned = signing is { State: Signing.Fails, Allows: true },
            Issue = work.Issue.Key,
        };

        // Whichever side wrote hooks.Clamp - the streamed callback below, or a
        // --quiet session's own transcript-reading hook - this is the one place
        // that reads it back onto the facts the increment reports from.
        void ReadClamp()
        {
            if (hooks is null || !File.Exists(hooks.Clamp)) return;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(hooks.Clamp));
                facts.ClampedAtTokens = doc.RootElement.GetProperty("tokens").GetInt64();
                if (doc.RootElement.TryGetProperty("requests", out var requests))
                    facts.ClampedAtRequests = requests.GetInt32();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // Best-effort, the same as every other read of a hook file in
                // this area: a clamp that cannot be read is not reported, but
                // must not fail the increment.
            }
        }

        // The CLI's own final answer, where this adapter asked it to write one.
        // Preferred over what the stream said last: a process killed mid-render
        // can leave the stream short of the model's true last word, and the file
        // is written whole.
        void ReadOutputLastMessage()
        {
            if (adapter.OutputLastMessagePath(request) is not { Length: > 0 } path || !File.Exists(path)) return;

            try
            {
                var said = File.ReadAllText(path).Trim();
                if (said.Length > 0) facts.LastAssistantText = said;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Best-effort, the same as every other read of a file in this
                // area: the stream's own last word stands.
            }
        }

        await MarkSaidAsync(work, ct);

        // What a loop that dies mid-increment leaves for the next one in this
        // checkout to find: the agent's pid and start time, and the claim it
        // runs under. Written the moment the child is running, since nothing
        // else sees its pid, and again once the stream has said the session's
        // id - the resume command the clean-up's comment offers needs it.
        SessionRecord? record = null;
        void OnStarted(int pid, DateTime startedAt)
        {
            record = new SessionRecord(
                pid, startedAt.Ticks, claim.Key, claim.Token, _clock.GetUtcNow(), settings.Base, facts.SessionId);
            claim.RecordPath = SessionRecord.PathFor(root, _temp);
            record.Write(claim.RecordPath);
        }

        void NoteSessionId()
        {
            if (record is null || claim.RecordPath is null) return;
            if (facts.SessionId is not { Length: > 0 } id || id == record.SessionId) return;

            record = record with { SessionId = id };
            record.Write(claim.RecordPath);
        }

        // Through both exits below, the streamed one and the --quiet one: a
        // quiet session gets no rate_limit_event to move the readout at all.
        await using var probing = new Probing(ProbeDuringAsync, ct);

        if (quiet)
        {
            // No renderer, so the facts come from the CLI's own summary instead:
            // one object at the end carrying the session id, the cost, and the
            // last thing the session said. Nothing is carried on the claim, and
            // that is what --quiet is rather than a gap to engineer around.
            var quietly = await sessions.RunAsync(request, null, ct, OnStarted);
            var output = quietly.Output.Trim();

            if (output.StartsWith('{'))
            {
                // What the session said on its way out, and then the same object
                // read as the event a stream ends with - so the closing lines and
                // the facts come from one place rather than being written twice.
                //
                // Handed over whole rather than flattened onto a line: the shell
                // needed a line because its renderer read a pipe, and the text a
                // session ends with is made of newlines that matter.
                if (adapter.ReadClosing(output) is { Length: > 0 } closing) say.Line(closing);

                // One event per line, as the streamed path reads them: an agent
                // whose quiet output is itself a stream has no single closing
                // object, and a reader handed the whole blob would throw on the
                // second event and draw nothing. For an agent that does answer
                // with one object this is a single pass.
                foreach (var raw in output.Split('\n'))
                {
                    if (raw.Trim().Length == 0) continue;
                    foreach (var line in render.Read(raw)) say.Line(line);
                }
            }
            else if (output.Length > 0)
            {
                // Not JSON, so it is the CLI complaining - or, on a crash that
                // never reached its final object, whatever of the run's own
                // output survived. Kept as the last-resort text a usage limit
                // can still be read from in quiet mode, the same as the
                // streamed path keeps the assistant's last line for the same
                // reason.
                facts.LastAssistantText ??= output;
                say.Line(output);
            }

            if (facts.Result is { } quietEntry) facts.Result = quietEntry with { PromptChars = prompt.Length };

            ReadClamp();
            ReadOutputLastMessage();
            return quietly;
        }

        using var pulse = new Pulse(settings.HeartbeatSeconds, say);

        // A tool call in flight says nothing on the stream, so the runner says
        // it for the call - see KeepTalkingAsync. Streamed sessions only: a
        // --quiet one has no stream to see a call open in, and returned above.
        var inFlight = new InFlight();
        var ceiling = toolCeiling ?? adapter.ToolCeiling;
        var every = claim.StallLapse is { } lapsing && lapsing > TimeSpan.Zero
            ? TimeSpan.FromTicks(Math.Min(TimeSpan.FromSeconds(60).Ticks, lapsing.Ticks / 3))
            : TimeSpan.FromSeconds(60);
        await using var talking = new Probing(ct2 => KeepTalkingAsync(inFlight, claim, every, ceiling, ct2), ct);

        var streamed = await sessions.RunAsync(request, raw =>
        {
            foreach (var line in render.Read(raw))
            {
                say.Line(line);
                pulse.Said(line);
                _readout.Activity(render.TokensSoFar, DateTimeOffset.UtcNow, pulse.Inside);

                // Only what the run is inside of goes to the board. An empty
                // line is a blank in a transcript, and the heartbeat reads it as
                // "no change" rather than clearing a card mid-run.
                if (line.Length > 0) claim.Chatter.Line = line.Trim();
            }

            NoteSessionId();

            // Outside the loop above, for the same reason as the usage read
            // below: a tool call opening or returning is not always a line.
            inFlight.Note(render.Open, render.TurnEnded, _clock.GetUtcNow());

            // Outside the loop above, and reading the property rather than
            // Read's own (always empty) result: a rate_limit_event draws no
            // line, so the foreach body never runs for the raw line that
            // carried one - but Read already updated Usage by the time it
            // returned.
            if (render.UsageReadAt is { } readAt) _readout.SetUsage(render.Usage, readAt, "stream");

            // Same reason the usage read above is out here and not in the loop:
            // a usage-only assistant message draws no line either, yet still
            // moves TokensSoFar. The first crossing, and only the first - once
            // hooks.Clamp exists nothing here writes it again, so the session is
            // told to wrap up once for the rest of its life and not on every
            // line after.
            if (budget is { } limit && hooks is not null && render.TokensSoFar >= limit && !File.Exists(hooks.Clamp))
            {
                try
                {
                    File.WriteAllText(hooks.Clamp, JsonSerializer.Serialize(
                        new ClampFact(render.TokensSoFar, render.Requests), HatchJson.Default.ClampFact));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A clamp that cannot be written must not fail the
                    // increment; the session runs on undirected.
                }
            }

            // Past the soft clamp above by half again, the session is stopped
            // outright rather than asked to wrap up - cancelling the same
            // source a lost lease already cancels. Guarded on the fact rather
            // than a file: this runs in-process and can cancel directly, so
            // there is no hook file for it to wait on.
            if (budget is { } hardBudget && render.TokensSoFar >= hardBudget * HardLimitMultiplierNumerator / HardLimitMultiplierDenominator && facts.HardLimitedAtTokens is null)
            {
                facts.HardLimitedAtTokens = render.TokensSoFar;
                facts.HardLimitedAtRequests = render.Requests;
                say.Line("");
                say.Line($"hatch: {work.Issue.Key} - the hard limit was hit at {Format.Compact(render.TokensSoFar)} tokens; stopping the session");
                stopping.Cancel();
            }
        }, ct, OnStarted);

        if (facts.Result is { } streamedEntry)
            facts.Result = streamedEntry with
            {
                Requests = render.Requests,
                PeakContextTokens = render.PeakContextTokens,
                Reads = render.Reads,
                PromptChars = prompt.Length,
            };

        // No result event arrived, but the session spent tokens the stream
        // already counted and left a session id behind - a stopped session
        // still logs its spend (HA-3555). The row carries no outcome; the
        // claim release stamps that on separately, by session id.
        if (facts.Result is null && render.TokensSoFar > 0 && !string.IsNullOrEmpty(facts.SessionId))
        {
            var (title, summary) = facts.WorkLogFrom("");
            facts.Unfinished = new WorkLogEntryRequest(
                SessionId: facts.SessionId,
                StartedAt: default,
                EndedAt: default,
                DurationMs: 0,
                Title: title,
                Summary: summary,
                IsError: false,
                Turns: render.Requests,
                CostUsd: null,
                Models: render.ModelsSoFar,
                Requests: render.Requests,
                PeakContextTokens: render.PeakContextTokens,
                PromptChars: prompt.Length,
                Reads: render.Reads);
        }

        facts.Usage = render.Usage;

        ReadClamp();
        ReadOutputLastMessage();
        return streamed;
    }

    /// <summary>
    /// Stops the session itself the moment the claim's own quiet window is
    /// about to run out with no word from it - a beat before the server's
    /// own heartbeat refusal would, so the runner that is actually watching
    /// the process is the one that stops it rather than finding out secondhand
    /// on the next heartbeat (which a <c>--quiet</c> session never sends at all).
    /// </summary>
    /// <remarks>
    /// The deadline is read fresh on every wake, since a word said while this
    /// was asleep moves it - <see cref="Chatter.Line"/> is the only thing that
    /// counts as one. <see cref="Pulse"/>'s own lines are still not carried onto
    /// it; the runner's still-running line is, by <see cref="KeepTalkingAsync"/>.
    /// Margin is the smaller of ten seconds or a tenth of the lapse, so a test
    /// driving the lapse in milliseconds still gets a watcher that fires inside
    /// its own window rather than one that rounds the margin away to nothing.
    /// </remarks>
    private async Task WatchQuietAsync(
        string key, RunFacts facts, Claim claim, TimeSpan lapse, CancellationTokenSource stopping, CancellationToken ct)
    {
        var margin = TimeSpan.FromTicks(Math.Min(TimeSpan.FromSeconds(10).Ticks, lapse.Ticks / 10));

        while (!ct.IsCancellationRequested)
        {
            var last = claim.Chatter.SaidAt ?? claim.TakenAt;
            var deadline = last + lapse - margin;
            var remaining = deadline - _clock.GetUtcNow();
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

            try
            {
                await Task.Delay(remaining, _clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // A word said while this slept moves the deadline - re-read before
            // deciding the window actually ran out, rather than trusting the
            // delay alone to have waited the right amount.
            if ((claim.Chatter.SaidAt ?? claim.TakenAt) != last) continue;

            var after = _clock.GetUtcNow() - last;
            facts.QuietStoppedAfter = after;
            facts.QuietLimit = lapse;
            say.Line("");
            say.Line($"hatch: {key} - no word for {Format.Duration((long)after.TotalSeconds)}; stopping the session");
            stopping.Cancel();
            return;
        }
    }

    /// <summary>
    /// Stops the session itself the moment the claim has run for the
    /// playbook's own cap, timed from <see cref="Claim.TakenAt"/> - a beat
    /// before the server's own heartbeat refusal would, so the runner that is
    /// actually watching the process is the one that stops it. Simpler than
    /// <see cref="WatchQuietAsync"/>: one deadline, fixed at the take, with no
    /// margin - the server's own cap runs from that same instant, so this
    /// fires first or ties with it, and a lost race there reads the same way,
    /// through the heartbeat refusal below.
    /// </summary>
    private async Task WatchRunTimeAsync(
        string key, RunFacts facts, Claim claim, TimeSpan limit, CancellationTokenSource stopping, CancellationToken ct)
    {
        var remaining = claim.TakenAt + limit - _clock.GetUtcNow();
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

        try
        {
            await Task.Delay(remaining, _clock, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // The quiet watcher already won - never set both.
        if (stopping.IsCancellationRequested) return;

        var after = _clock.GetUtcNow() - claim.TakenAt;
        facts.RunStoppedAfter = after;
        facts.RunLimit = limit;
        say.Line("");
        say.Line($"hatch: {key} - ran for {Format.Duration((long)after.TotalSeconds)}, past its limit; stopping the session");
        stopping.Cancel();
    }

    /// <summary>
    /// What a streamed session is inside of that the stream says nothing
    /// about - a tool call, or a wait after its turn has ended - and since
    /// when. Written by the stream's callback, read by the talker.
    /// </summary>
    private sealed class InFlight
    {
        private readonly object _gate = new();
        private OpenCall? _call;
        private DateTimeOffset _since;
        private DateTimeOffset? _waitingSince;

        /// <summary>
        /// The reader's open call and turn, as of now: a new call starts the
        /// clock, none clears it; a turn that has ended starts the wait's
        /// clock once and keeps it, and a new turn clears it.
        /// </summary>
        public void Note(OpenCall? open, bool turnEnded, DateTimeOffset now)
        {
            lock (_gate)
            {
                if (open is null) _call = null;
                else if (_call?.Id != open.Id)
                {
                    _call = open;
                    _since = now;
                }

                if (!turnEnded) _waitingSince = null;
                else _waitingSince ??= now;
            }
        }

        public (OpenCall Call, DateTimeOffset Since)? Get()
        {
            lock (_gate) return _call is { } call ? (call, _since) : null;
        }

        /// <summary>Since when the session has been between turns, or null if it is inside one.</summary>
        public DateTimeOffset? GetWait()
        {
            lock (_gate) return _waitingSince;
        }
    }

    /// <summary>
    /// Says on the claim, once a minute, that a tool call is still running or
    /// that the session is waiting on background work - because the stream is
    /// silent for the whole of either, and a silent claim is a stopped one.
    /// </summary>
    /// <remarks>
    /// It speaks only while a call is open or the reader says the turn has
    /// ended (a session thinking, writing, or between calls gets nothing; an
    /// open call wins over a wait), only until the call or wait is past
    /// <paramref name="ceiling"/> (a call the agent itself should have ended is
    /// hung, and the quiet window then runs as it always has) - unless the
    /// claim carries a run cap, in which case it keeps talking past the
    /// ceiling too, since <see cref="WatchRunTimeAsync"/> is what bounds the
    /// call or wait there, not this - and only when nothing else has been said for
    /// half a beat, so a real line - a sub-agent talking - keeps the card. A
    /// runner that has died runs no loop and says nothing, so its claim
    /// lapses on the server's rule unchanged. The line is the call as the
    /// transcript already printed it and the minutes: never its output.
    /// </remarks>
    private async Task KeepTalkingAsync(
        InFlight inFlight, Claim claim, TimeSpan every, TimeSpan ceiling, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(every, _clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var open = inFlight.Get();
            var since = open?.Since ?? inFlight.GetWait();
            if (since is not { } started) continue;

            var now = _clock.GetUtcNow();
            var age = now - started;
            var capped = claim.RunLimit is { } cap && cap > TimeSpan.Zero;
            if (age >= ceiling && !capped) continue;
            if (now - (claim.Chatter.SaidAt ?? claim.TakenAt) < every / 2) continue;

            claim.Chatter.Line = open is { } call
                ? $"still running: {call.Call.Line}, {(int)age.TotalMinutes}m"
                : $"waiting on background work, {(int)age.TotalMinutes}m";
        }
    }

    /// <summary>
    /// The idle pass's own <c>/usage</c> probe, on the same clock, run through
    /// a session instead of between them: the stream's <c>rate_limit_event</c>
    /// may not arrive for minutes, and a --quiet session has none, so the
    /// readout the claim heartbeat carries would age past what the board
    /// trusts. A probe that answers nothing leaves whichever reading is in the
    /// readout alone, and one that fails is said and tried again - it must
    /// never fail the increment it is watching.
    /// </summary>
    private async Task ProbeDuringAsync(CancellationToken ct)
    {
        if (sessions is not IUsageProbe probe) return;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(UsageReport.ProbeMaxAge, _clock, ct);
                await UsageReport.ProbeAndSetUsageAsync(probe, _temp, _readout, _clock.GetUtcNow(), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
            {
                say.Complain($"hatch: a usage probe during the increment failed - {e.Message}");
            }
        }
    }

    /// <summary>The probe loop of one session: started with it, stopped and awaited when it ends.</summary>
    private sealed class Probing : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop;
        private readonly Task _task;

        public Probing(Func<CancellationToken, Task> loop, CancellationToken ct)
        {
            _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _task = loop(_stop.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            try { await _task; }
            catch (OperationCanceledException) { }
            _stop.Dispose();
        }
    }

    /// <summary>
    /// Marks read exactly the messages the prompt is about to carry, and no
    /// others - one sent since the dispatch was read is not in the prompt, and
    /// is left for the hooks to deliver. Public because an attached session is
    /// handed the same prompt.
    /// </summary>
    /// <remarks>
    /// A failure is said and does not stop the increment. The message stays
    /// unread, and the session's own hooks will hand it over at its first step.
    /// </remarks>
    public async Task MarkSaidAsync(WorkDto work, CancellationToken ct)
    {
        if (work.Messages is not { Count: > 0 } said) return;

        try
        {
            await board.DeliverMessagesAsync(work.Issue.Key, said.Select(m => m.Id).ToList(), ct);
        }
        catch (HatchException e)
        {
            say.Complain(e.Message);
            say.Complain($"hatch: {work.Issue.Key} - could not mark what was said to the session as read; the session's hooks will hand it over");
        }
    }

    /// <summary>
    /// Each capability of the ambition by id, with the id of its newest
    /// verdict, or null with none. Null altogether when the board did not
    /// answer: a read that did not happen must not read as a pass that did
    /// nothing.
    /// </summary>
    private static async Task<Dictionary<long, long?>?> ReadVerdictsAsync(Board board, string key, CancellationToken ct)
    {
        try
        {
            return (await board.CapabilitiesAsync(key, ct)).ToDictionary(c => c.Id, c => c.NewestVerdict?.Id);
        }
        catch (HatchException)
        {
            return null;
        }
    }

    // ---- The meter ----

    /// <summary>
    /// Which playbook a row bills: a board or project row's id as text, or
    /// <c>{types}:{shape}</c> for a file row, <c>*</c> when it names no types.
    /// <see cref="PlaybookDto.Types"/> arrives in the file's canonical order, so
    /// joining it as given is the key the file's own duplicate check builds.
    /// </summary>
    private static string? PlaybookKeyOf(PlaybookDto? playbook) =>
        playbook is null ? null
        : playbook.Source == "file"
            ? $"{(playbook.Types.Count == 0 ? "*" : string.Join(",", playbook.Types))}:{playbook.Shape}"
            : playbook.Id.ToString();

    /// <summary>
    /// What the increment just spent, on the ticket it spent it: one row per
    /// agent session, which is the only record anywhere that knows <em>which</em>
    /// ticket the money went on.
    /// </summary>
    /// <remarks>
    /// Nothing here may fail the increment. The work happened either way, and a
    /// loop must not stop because a meter did not.
    /// </remarks>
    private async Task PostWorkLogAsync(IncrementReport report, RunFacts facts, DateTimeOffset started, WorkDto work, string model, string effort, CancellationToken ct)
    {
        var key = report.Key;

        // No result event arrived, and the stream counted no tokens either (or
        // never attached a session id) - a run interrupted before it spent
        // anything, or a CLI that fell over before it could even start.
        // Nothing is posted, because a row of zeros would be a claim rather
        // than a record.
        if (facts.Result is null && facts.Unfinished is null)
        {
            say.Complain($"hatch: no work log entry for {key} - the run ended before it said what it had spent");
            return;
        }

        var unfinished = facts.Result is null;
        var entry = facts.Result ?? facts.Unfinished!;

        // Wall clock either side of the CLI. Deliberately not reconciled with
        // the duration the session reports: this pair says when the increment
        // occupied the machine, and DurationMs says how long it was thinking,
        // which is the smaller number and the honest answer to "how long did
        // this take".
        var source = work.Playbook?.Source;

        // What dispatch chose, and where it ran. An ollama runner is local by
        // definition, so an issue override naming a local id is not mislabelled
        // cloud. The digest is looked up from the list the adapter last read,
        // which is the one this session started under: it is only re-read between
        // increments, so a tag pushed again during the run is not recorded. A
        // fallback ran the ordinary model, so it carries no digest.
        var dispatchModel = work.Model ?? work.Playbook?.Model;
        var placement = work.ModelIsLocal || adapter.Id == "ollama" ? "local"
            : work.ModelFellBack ? "fallback"
            : "cloud";
        var endedAt = DateTimeOffset.UtcNow;

        // What set each value the session was spawned with: the dispatch's own
        // answer where the value is the one it named, and the runner's flag
        // where it is not. A dispatch that did not say leaves all six unknown.
        var choice = work.ModelChoice;
        var modelFrom = choice is null ? null : work.Playbook?.Model == model ? choice.ModelFrom : ModelSources.Flag;
        var effortFrom = choice is null ? null : work.Playbook?.Effort == effort ? choice.EffortFrom : ModelSources.Flag;
        var picked = modelFrom == ModelSources.Pick || effortFrom == ModelSources.Pick;

        var row = entry with
        {
            StartedAt = started,
            EndedAt = endedAt,
            // An unfinished entry's own DurationMs is the placeholder set when
            // it was built - the session never reported one, so this pair's
            // own span stands in.
            DurationMs = unfinished ? (long)(endedAt - started).TotalMilliseconds : entry.DurationMs,
            PlaybookSource = source,
            PlaybookFileTrunk = source == "file" ? work.PlaybookFile?.Trunk : null,
            PlaybookFileSha = source == "file" ? work.PlaybookFile?.Sha : null,
            PlaybookFileHash = source == "file" ? work.PlaybookFile?.Hash : null,
            Agent = adapter.Id,
            PlaybookKey = PlaybookKeyOf(work.Playbook),
            QuestionId = work.Answering?.QuestionId,
            ChangeEventId = work.Changing?.Id,
            PlaybookFromStatusId = work.Playbook?.FromStatusId,
            PlaybookToStatusId = work.Playbook?.ToStatusId,
            IssueType = work.Issue.Type,
            // What the session was spawned with, not the playbook's own: the two
            // differ exactly when `--model`/`--effort` overrode it.
            PlaybookModel = model.Length > 0 ? model : null,
            PlaybookEffort = effort.Length > 0 ? effort : null,
            ModelFrom = modelFrom,
            EffortFrom = effortFrom,
            RowModel = choice?.RowModel,
            RowEffort = choice?.RowEffort,
            PickSide = picked ? choice!.PickSide : null,
            PickBy = picked ? choice!.PickBy : null,
            DispatchModel = string.IsNullOrEmpty(dispatchModel) ? null : dispatchModel,
            ModelPlacement = placement,
            ModelDigest = placement == "local" ? adapter.Digest(dispatchModel) : null,
        };

        // A skip or Ctrl-C has already cancelled ct by the time an unfinished
        // row reaches here - its own short budget, the same as Claim.ReleaseAsync's,
        // so the row the token counted still reaches the board.
        using var ownBudget = unfinished ? new CancellationTokenSource(TimeSpan.FromSeconds(10), _clock) : null;
        var postCt = ownBudget?.Token ?? ct;

        try
        {
            var written = await board.WorkLogAsync(key, row, postCt);
            say.Line(written is null
                ? $"hatch: work log: written to {key}"
                : $"hatch: work log: {Format.Compact(written.TotalTokens)} tokens, "
                  + $"{Format.Spent(written.CostUsd)}, {StreamRender.Clock(written.DurationMs / 1000)}"
                  + $", {(written.Requests is { } r ? $"{r} requests" : "requests not reported")}"
                  + $", {(written.PeakContextTokens is { } p ? $"{Format.Compact(p)} peak context" : "peak context not reported")}");

            // The server's own figure, when it wrote one - so the closing
            // banner and the issue page never disagree about the headline.
            if (written is not null)
            {
                report.TotalTokens = written.TotalTokens;
                report.Requests = written.Requests;
                report.PeakContextTokens = written.PeakContextTokens;
            }
        }
        catch (Exception e) when (e is HatchException or OperationCanceledException)
        {
            say.Complain($"hatch: the work log entry for {key} could not be written - {e.Message}");
        }
    }

    /// <summary>
    /// The release note the session wrote, put on the ticket under the claim
    /// this runner holds.
    /// </summary>
    /// <remarks>
    /// Nothing here may fail the increment. The work happened either way, and a
    /// refused note is a line for the operator, not a reason to stop the loop.
    /// </remarks>
    private async Task PostReleaseNoteAsync(string key, string note, Guid token, CancellationToken ct)
    {
        try
        {
            await board.ReleaseNoteAsync(key, note, token, ct);
            say.Line($"hatch: release note: written to {key}");
        }
        catch (Exception e) when (e is HatchException or OperationCanceledException)
        {
            say.Complain($"hatch: the release note for {key} could not be written - {e.Message}");
        }
    }

    // ---- The stall guard ----

    /// <summary>
    /// A stalled attempt that ran on the ticket's local model under
    /// <c>prefer</c> takes this runner off the ticket, the way <c>hatch recuse</c>
    /// does, so the next attempt finds no free local runner and runs on the
    /// ordinary model. Under <c>require</c> nothing is written: the ticket wants
    /// the local model and no other. Written at the first stall, not the second,
    /// or the first retry would run locally again.
    ///
    /// <para>A failed write is said and carried past: the stall comment is
    /// worth more than the omission, and it never claims a step-off that did not
    /// happen. A model the operator set with <c>--model</c> is not the local
    /// model, whatever the dispatch said.</para>
    /// </summary>
    private async Task StepOffAsync(IncrementReport report, WorkDto work, string model, string runnerName, CancellationToken ct)
    {
        if (report.Recused || report.Asked > 0 || runnerName.Length == 0) return;
        if (!work.ModelIsLocal || work.Issue.LocalModel != LocalModelLevels.PreferName) return;
        if (work.Model is not { Length: > 0 } ran || !string.Equals(model, ran, StringComparison.Ordinal)) return;

        var reason = $"{ran} stalled here; this ticket prefers a local model, so the next attempt runs on the ordinary one";
        if (reason.Length > 200) reason = reason[..200];

        try
        {
            await board.OmitRunnerAsync(report.Key, runnerName, reason, ct);
            report.LocalModelRan = ran;
            report.SteppedOff = true;
        }
        catch (HatchException e)
        {
            say.Complain($"hatch: {report.Key} - {runnerName} could not step off after a stalled local attempt: {e.Message}");
        }
    }

    private static string SteppedOffSentence(IncrementReport report, string runnerName) =>
        $"This attempt ran locally on {report.LocalModelRan}. {runnerName} has stepped off this ticket, so the next attempt runs on the ordinary model.";

    /// <summary>
    /// An increment that ended with the ticket in the column it found it in,
    /// said where a person will see it.
    /// </summary>
    /// <remarks>
    /// <para>This is the one failure mode of an unattended loop that is
    /// dangerous rather than merely disappointing. Nothing about the board
    /// changed, so the next pass picks the same issue, spends the same money and
    /// fails the same way - and does it all night. Every other way an increment
    /// can go badly costs one increment.</para>
    ///
    /// <para>The mark is what blocks the next dispatch and badges the card
    /// (<c>Dispatch.Blocked</c>, the board's own <c>stalledAt</c> styling) - the
    /// loop resumes the ticket itself after <c>StallResumeMinutes</c> rather than
    /// waiting on an answer, so the comment's only remaining job is the session
    /// id: that is most of why a stall is worth recording rather than merely
    /// counting.</para>
    ///
    /// <para>Reached only for the second increment in a row to leave a ticket
    /// where it found it - <paramref name="letGo"/> counts the ones before
    /// this that already went quietly (see <see cref="LetGo.LeftAsync"/>), so
    /// it is always at least one here, and the comment says which one this is.</para>
    /// </remarks>
    private async Task FlagStallAsync(IncrementReport report, int? open, int letGo, string runnerName, CancellationToken ct)
    {
        // Nothing is written on a guess. If the questions could not be read,
        // whether this issue is already flagged is not known, and a second
        // question under the first is one more thing for somebody to answer
        // saying no more than it did.
        if (open is not { } waiting)
        {
            report.Flag = "not flagged - its questions could not be read";
            say.Complain($"hatch: {report.Key} moved nothing and could not be flagged - a later pass may offer it again");
            return;
        }

        var body = report.CannotSign
            ? CannotSignSentence(runnerName, report.SigningWhy)
            : report.QuietStopped
            ? $"""
              An unattended increment ran here, and the runner stopped the session itself rather
              than wait for the board to: {report.QuietWhy}.
              """
            : report.RunTimeStopped
            ? $"""
              An unattended increment ran here, and the runner stopped the session itself rather
              than wait for the board to: {report.RunTimeWhy}.
              """
            : report.StillFailing.Count > 0
            ? $"""
              An unattended increment ran here to fix this branch's failing build, and the branch
              on origin has not moved: {report.BuildBranch} is still at {report.BuildSha}, and the build on it
              still fails. The checks that fail:

              {string.Join('\n', report.StillFailing.Select(f => $"- {f}"))}
              """
            : report.StillConflicting.Count > 0
            ? $"""
              An unattended increment ran here to resolve this branch's conflicts with
              {report.ConflictTrunk}, and the branch on origin still conflicts with it. The
              files that still conflict:

              {string.Join('\n', report.StillConflicting.Select(f => $"- {f}"))}
              """
            : $"""
              An unattended increment ran here and left this issue where it found it:
              still in "{report.From}", under a playbook moving {report.From} -> {report.To}. The
              board is the report that counts, and it says nothing happened.
              """;

        body += $"\n\nThis is the {Ordinal(letGo + 1)} increment in a row to leave this ticket here.";

        if (report.SteppedOff) body += "\n\n" + SteppedOffSentence(report, runnerName);

        if (!report.CannotSign)
            body += report.SessionId is { Length: > 0 } session
                ? $"\n\nThe session it ran in is still there, with everything it did in context:\n\n    {adapter.ResumeCommand(session)}"
                : "\n\nThere is no session to resume: the run ended before it said what its id was.";

        if (report.Kept.Length > 0) body += "\n\n" + Scrub.Fence(report.Kept);

        if (report.ExitCode != 0) body += $"\n\nIt exited {report.ExitCode}.";

        say.Line("");
        if (waiting > 0)
        {
            // A question already open on the ticket is this flag, raised -
            // usually the session's own, asked on the way out by something that
            // knew why it was stopping. It blocks the next dispatch and badges
            // the same card, so all that is left to do is write down which
            // session it was.
            body += "\n\nThere is already a question open here, and that is the flag: nothing further\n"
                  + "will be dispatched at this issue until somebody answers it.";
            say.Line($"hatch: {report.Key} moved nothing, and is already waiting on a question");
        }
        else
        {
            body += "\n\nThis ticket is marked stalled along with this comment, so the loop\n"
                  + "picks it back up by itself after a while rather than waiting on anybody\n"
                  + "to answer a question about it.";
            say.Line($"hatch: {report.Key} moved nothing - marking it stalled, and going on to the next");
        }

        if (report.SteppedOff) say.Line($"hatch: {report.Key} - {runnerName} stepped off it after a stalled local attempt on {report.LocalModelRan}");

        say.Line("");

        // A stall is not a reason to stop, and neither is failing to write one
        // down. The comment goes on either way - it is where the session id
        // lives, and resuming the conversation is most of why a stall is worth
        // recording rather than merely counting. The mark goes up only when
        // there is not already a question open here.
        try
        {
            await board.CommentAsync(report.Key, body, ct);

            if (waiting == 0)
            {
                var why = report.CannotSign
                    ? "this runner cannot sign commits"
                    : report.QuietStopped
                    ? report.QuietWhy
                    : report.RunTimeStopped
                    ? report.RunTimeWhy
                    : report.StillFailing.Count > 0
                    ? $"the build on {report.BuildBranch} still fails"
                    : report.StillConflicting.Count > 0
                    ? $"the branch still conflicts with {report.ConflictTrunk}"
                    : $"left it in \"{report.From}\" without moving it";

                await board.StallAsync(report.Key, why, ct);
            }

            report.Flag = waiting > 0 ? "waiting on a question" : "flagged";
        }
        catch (Exception e) when (e is HatchException or OperationCanceledException)
        {
            report.Flag = "not flagged - the write was refused";
            say.Complain($"hatch: {report.Key} could not be flagged - a later pass may offer it again");
        }
    }

    /// <summary>
    /// <c>2</c> as "second", the common case - a lone prior let-go turning
    /// into this, its flagged sequel - through <c>10</c> named in full, and a
    /// plain numeral suffixed past that: nobody needs "twelfth" read out, but
    /// "12th" says exactly the same thing in fewer words.
    /// </summary>
    internal static string Ordinal(int n)
    {
        string[] named = ["zeroth", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];
        if (n >= 0 && n < named.Length) return named[n];

        if (n % 100 is >= 11 and <= 13) return $"{n}th";

        return (n % 10) switch
        {
            1 => $"{n}st",
            2 => $"{n}nd",
            3 => $"{n}rd",
            _ => $"{n}th",
        };
    }
}

/// <summary>
/// The rendered lines, plus a pulse when there are none.
/// </summary>
/// <remarks>
/// The renderer covers everything the agent says; this covers the gaps between,
/// which is where the doubt actually lives - a three-minute <c>make test-api</c>
/// produces no events at all, and silence is indistinguishable from a crash. So
/// the last thing seen is held onto and said back: "still working - Bash make
/// test-api (2m14s)" is the difference between waiting and wondering.
/// </remarks>
public sealed class Pulse : IDisposable
{
    private readonly Terminal _say;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly Timer? _timer;
    private readonly Lock _gate = new();
    private TimeSpan _lastSaid;
    private string _inside = "starting up";

    /// <summary>What the run is inside of right now - the readout's live version of the same fact.</summary>
    public string Inside { get { lock (_gate) return _inside; } }

    public Pulse(int everySeconds, Terminal say)
    {
        _say = say;
        if (everySeconds <= 0) return;

        var every = TimeSpan.FromSeconds(everySeconds);
        _timer = new Timer(_ => Tick(every), null, every, TimeSpan.FromSeconds(1));
    }

    /// <summary>A line went out, so the silence starts again from here.</summary>
    public void Said(string line)
    {
        lock (_gate)
        {
            _lastSaid = _elapsed.Elapsed;

            // Tool calls, and nothing else - the thinking counter is already a
            // pulse, and prose is not a thing the run can be stuck inside of.
            var mark = line.IndexOf("⏺ ", StringComparison.Ordinal);
            if (mark >= 0) _inside = line[(mark + 2)..].Trim();
        }
    }

    private void Tick(TimeSpan every)
    {
        // A timer callback runs on its own thread, outside anything an
        // increment's own try/catch could reach - an exception here takes the
        // whole process down, claim and all, so nothing above this line may
        // escape it.
        try
        {
            string inside;
            long seconds;

            lock (_gate)
            {
                if (_elapsed.Elapsed - _lastSaid < every) return;

                _lastSaid = _elapsed.Elapsed;
                inside = _inside;
                seconds = (long)_elapsed.Elapsed.TotalSeconds;
            }

            _say.Line($"  · still working - {inside} ({seconds / 60}m{seconds % 60:00}s)");
        }
        catch (Exception)
        {
        }
    }

    public void Dispose() => _timer?.Dispose();
}
