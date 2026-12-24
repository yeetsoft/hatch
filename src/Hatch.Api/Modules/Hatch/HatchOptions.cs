using System.Text.RegularExpressions;
using Hatch.Api.Common;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Deploy-time config for Hatch (the "Hatch" appsettings section), shaped like
/// <see cref="Hatch.Api.Services.Auth.AuthOptions"/> and bound by
/// <see cref="HatchModule"/> - a module owns its own registrations
/// (Modules/README.md).
/// </summary>
/// <remarks>
/// Nothing here is written into appsettings.json. The default below is the
/// value, and a section that only ever restated it would be a second place for
/// it to drift.
/// </remarks>
public class HatchOptions
{
    public const string SectionName = "Hatch";

    /// <summary>
    /// How long a claim survives without a heartbeat - see
    /// <see cref="EfHatchIssue.ClaimToken"/>. Long enough that an increment
    /// pausing on a slow build does not lose its lease, short enough that a
    /// runner killed at the wall clock frees its ticket before anybody is
    /// waiting on it.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.TtlSeconds"/> and nowhere else, so
    /// the guard against a value that would make every claim dead on arrival
    /// lives in one place. Returned to the client in the claim response rather
    /// than configured on both sides: the server honours it, so the server says
    /// what it is.
    /// </remarks>
    public int ClaimTtlSeconds { get; set; } = 300;

    /// <summary>
    /// How long a runner may go without a heartbeat before its row reads
    /// <em>gone</em> - see <see cref="EfHatchRunner.LastSeenAt"/>. Shorter than
    /// a claim's TTL on purpose: a claim is a lease that must outlast a slow
    /// build, and this is a control surface, where a runner that stopped
    /// answering a minute ago is worth saying so about.
    /// </summary>
    /// <remarks>
    /// <para>Read through <see cref="Runners.GoneAfterSeconds"/> and nowhere
    /// else, guarded there the way the TTL above is.</para>
    ///
    /// <para>The second horizon - the one past which a row is not returned at
    /// all - is deliberately not a setting. It is a fixed two hours, or this if
    /// that is longer (<see cref="Runners.RetentionSeconds"/>), because the two are not
    /// independent judgements: one says "this runner is not answering" and the
    /// other says "this runner is not coming back", and an installation that
    /// could set them apart could set the second shorter than the first and
    /// have rows vanish before they were ever gone.</para>
    /// </remarks>
    public int RunnerGoneAfterSeconds { get; set; } = 90;

    /// <summary>
    /// How long one read may hand a caller what it built for another, in seconds.
    /// <c>GET /api/work/review</c> and <c>GET /api/trains</c> share an answer between callers with
    /// the same scope; <c>GET /api/board</c>, <c>GET /api/board/health</c>, <c>GET /api/attention</c>
    /// and <c>GET /api/work/queue</c> share one priority tree, and the last two one scan load
    /// (<see cref="TreeShare"/>, <see cref="LoadShare"/>). Each is kept for at most this long, and
    /// only while nothing it reads has been written (<see cref="BoardVersion"/>) and no time window
    /// in it has run out. Zero turns all of it off: every call reads the database, as it did before.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="AnswerShare{T}.Life"/> and nowhere else; a negative
    /// value reads as zero. With more than one replica a write through another
    /// is seen within this many seconds, so the default is the loop's own
    /// merge-train interval.
    /// </remarks>
    public int ReviewShareSeconds { get; set; } = 5;

    /// <summary>
    /// How long a claim may go untouched before it is considered quiet - see
    /// <see cref="IssueClaims.StallLapseSeconds"/>. Named in minutes rather than
    /// hours or seconds: the whole point of this setting is that it is small
    /// enough an operator will actually type it in.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.StallLapseSeconds"/> and nowhere
    /// else, with the same three-way guard <see cref="ClaimTtlSeconds"/> has
    /// with one difference: zero turns lapsing off rather than falling back,
    /// because "never lapse" is a setting an operator may actually want, and a
    /// negative value is the misconfiguration the fallback is for.
    /// </remarks>
    public int StallLapseMinutes { get; set; } = 5;

    /// <summary>
    /// How long a marked issue is folded before the loop picks it back up by
    /// itself - see <see cref="EfHatchIssue.StalledAt"/>. Zero means never
    /// resume unattended; negative falls back to the default, exactly as
    /// <see cref="StallLapseMinutes"/> does.
    /// </summary>
    /// <remarks>
    /// Deliberately not <see cref="StallLapseMinutes"/> raised to 15. That one
    /// is also the claim-quiet window - <see cref="IssueClaims.IsQuiet"/> and
    /// <see cref="IssueClaimController"/> read the same seconds - and raising
    /// it would make a dead runner's claim hold three times as long, which is
    /// not what this setting is for.
    ///
    /// Read through <see cref="IssueClaims.StallResumeSeconds"/> and nowhere
    /// else, guarded there the way <see cref="StallLapseMinutes"/> is.
    /// </remarks>
    public int StallResumeMinutes { get; set; } = 15;

    /// <summary>
    /// How long a merge train's head may be judged continuously
    /// <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/> before its
    /// driver is passed over for another live, eligible one - see
    /// <see cref="TrainWatch.Observe"/>. Also how long a pass-over lasts at least:
    /// the runner passed over is not elected to that head again until the
    /// runner elected in its place has been passed over in turn, a full window
    /// later, or until no other runner is live. Named in minutes for the same
    /// reason <see cref="StallLapseMinutes"/> is.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="Runners.TrainStallSeconds"/> and nowhere else,
    /// with the same three-way guard <see cref="RunnerGoneAfterSeconds"/> has:
    /// zero or a negative falls back to the default, because "never pass a
    /// driver over" is not this setting's job - <see cref="EfHatchProject.TrainStalledDriver"/>
    /// not naming anybody is.
    /// </remarks>
    public int TrainStallMinutes { get; set; } = 10;

    /// <summary>
    /// How many consecutive stalls an issue may resume through before it
    /// holds for a person instead.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.StallResumeLimit"/> and nowhere
    /// else.
    /// </remarks>
    public int StallResumeLimit { get; set; } = 3;

    /// <summary>
    /// How many releases in a row that spent no tokens pause a runner
    /// session. Zero turns the pause off.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.RunnerPauseAfter"/> and nowhere
    /// else.
    /// </remarks>
    public int RunnerPauseAfter { get; set; } = 3;

    /// <summary>
    /// How many claims of one ticket by one holder in the last hour, with the
    /// ticket not moving, pause a runner session: the claim that makes the
    /// count reach this is refused. Zero turns the pause off.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.RunnerPauseClaims"/> and nowhere
    /// else.
    /// </remarks>
    public int RunnerPauseClaims { get; set; } = 20;

    /// <summary>How long a paused session stands down, in minutes.</summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.RunnerPauseMinutes"/> and nowhere
    /// else.
    /// </remarks>
    public int RunnerPauseMinutes { get; set; } = 60;

    /// <summary>
    /// How many runners recusing from one ticket in one column make the board
    /// ask whether it should become human work. Zero turns the question off.
    /// </summary>
    /// <remarks>
    /// Read through <see cref="IssueClaims.HumanWorkAskAfterRecusals"/> and
    /// nowhere else.
    /// </remarks>
    public int HumanWorkAskAfterRecusals { get; set; } = 3;

    /// <summary>
    /// How long a card sits in a terminal column before the board stops handing
    /// it over - see <see cref="DoneHorizon.Cutoff"/>. Zero turns the fold off
    /// and is kept as the operator's own choice; only a negative falls back to
    /// the default, exactly as <see cref="StallLapseMinutes"/> does.
    /// </summary>
    public int DoneHorizonHours { get; set; } = 48;

    /// <summary>
    /// Where backups are written - see <see cref="BackupFolder"/>. Empty turns
    /// backups off; that is the default, so an installation that never sets
    /// this gets no process writing to its disk unasked.
    /// </summary>
    public string BackupPath { get; set; } = "";

    /// <summary>
    /// How many days of backups are kept before the oldest are pruned. Zero
    /// means never prune; negative falls back to
    /// <see cref="HatchOptions"/>'s own default, as
    /// <see cref="IssueClaims.StallLapseSeconds"/> does for
    /// <see cref="StallLapseMinutes"/>. The guard is applied by the backup
    /// service, not here.
    /// </summary>
    public int BackupKeepDays { get; set; } = 14;

    /// <summary>
    /// Seconds between the goose's sweeps of the board. Zero or negative falls
    /// back to <see cref="HatchOptions"/>'s own default, as
    /// <see cref="BackupKeepDays"/> does. The guard is <see cref="GooseSettings"/>.
    /// </summary>
    public int GooseIntervalSeconds { get; set; } = 60;

    /// <summary>
    /// How many days a goose run is kept after its last sweep. Zero keeps every
    /// run; negative falls back to the default. The guard is <see cref="GooseSettings"/>.
    /// </summary>
    public int GooseKeepDays { get; set; } = 7;

    /// <summary>
    /// How long a project's merge train may have a head judged
    /// <see cref="WorkKinds.Merge"/> or <see cref="WorkKinds.Update"/> continuously
    /// before the <c>train-ready</c> check opens a finding - see
    /// <see cref="TrainReadyCheck"/>. Three of <see cref="TrainStallMinutes"/>'s
    /// own default window, so the board's own pass-over goes first.
    /// </summary>
    /// <remarks>
    /// Zero turns the check off - every open finding it holds then closes, the
    /// next sweep that sees no candidate at all - unlike every other guarded
    /// setting here, where zero is the thing a misconfiguration produces. A
    /// negative falls back to the default, as <see cref="GooseKeepDays"/> does.
    /// The guard is <see cref="GooseSettings.TrainReadyBound"/>.
    /// </remarks>
    public int GooseTrainReadyMinutes { get; set; } = 30;

    /// <summary>
    /// How long a project may have ready work and a live, idle runner able to
    /// take some of it, with no claim taken anywhere in the project, before
    /// the <c>ready-unclaimed</c> check opens a finding - see
    /// <see cref="ReadyUnclaimedCheck"/>. Zero turns the check off; a negative
    /// falls back to the default. The guard is <see cref="GooseSettings.UnclaimedBound"/>.
    /// </summary>
    public int GooseUnclaimedMinutes { get; set; } = 10;

    /// <summary>
    /// How long a project may have ready work that no live runner can take
    /// before the <c>ready-no-runner</c> check opens a finding - see
    /// <see cref="ReadyNoRunnerCheck"/>. Zero turns the check off; a negative
    /// falls back to the default. The guard is <see cref="GooseSettings.NoRunnerBound"/>.
    /// </summary>
    public int GooseNoRunnerMinutes { get; set; } = 15;

    /// <summary>
    /// How many live runners must hold no claim, for <see cref="GooseWipIdleMinutes"/>,
    /// while the WIP section folds ready work, before the <c>wip-holding</c>
    /// check opens a finding - see <see cref="WipHoldingCheck"/>. Zero turns
    /// the check off; a negative falls back to the default. The guard is
    /// <see cref="GooseSettings.WipIdleRunners"/>.
    /// </summary>
    public int GooseWipIdleRunners { get; set; } = 3;

    /// <summary>
    /// How long that many live runners may hold no claim while the WIP section
    /// folds ready work before the <c>wip-holding</c> check opens a finding -
    /// see <see cref="WipHoldingCheck"/>. Zero turns the check off; a negative
    /// falls back to the default. The guard is <see cref="GooseSettings.WipIdleBound"/>.
    /// </summary>
    public int GooseWipIdleMinutes { get; set; } = 15;

    /// <summary>
    /// How many claims by one runner on one ticket, with nothing about the
    /// ticket moving between them, make the <c>claim-repeating</c> check open a
    /// finding - see <see cref="RepeatClaimsCheck"/>.
    /// </summary>
    /// <remarks>
    /// Zero turns the check off, as <see cref="GooseTrainReadyMinutes"/>'s zero
    /// does. A negative falls back to the default. The guard is
    /// <see cref="GooseSettings.RepeatClaims"/>.
    /// </remarks>
    public int GooseRepeatClaims { get; set; } = 5;

    /// <summary>
    /// How many hours a question may wait on a person before the
    /// <c>questions-waiting</c> check opens a finding - see
    /// <see cref="QuestionsWaitingCheck"/>. A question counts once it is this old.
    /// </summary>
    /// <remarks>
    /// Zero turns the check off, as <see cref="GooseTrainReadyMinutes"/>'s zero
    /// does. A negative falls back to the default. The guard is
    /// <see cref="GooseSettings.QuestionBound"/>.
    /// </remarks>
    public int GooseQuestionHours { get; set; } = 24;

    /// <summary>
    /// How many hours a ticket may stand in one column, with no runner on it and
    /// nobody it is waiting for, before the <c>standing-still</c> check opens a
    /// finding - see <see cref="StandingStillCheck"/>.
    /// </summary>
    /// <remarks>
    /// Zero turns the check off, as <see cref="GooseTrainReadyMinutes"/>'s zero
    /// does. A negative falls back to the default. The guard is
    /// <see cref="GooseSettings.StandingBound"/>.
    /// </remarks>
    public int GooseStandingHours { get; set; } = 4;

    /// <summary>
    /// How many minutes sends to a chat workspace or room may keep failing
    /// before the <c>chat-sends-failing</c> check opens a finding - see
    /// <see cref="ChatSendsFailingCheck"/>.
    /// </summary>
    /// <remarks>
    /// Sixty, because the sender's backoff tops out at ten minutes, so an hour is
    /// six full retries and not a blip. Zero turns the check off, as
    /// <see cref="GooseTrainReadyMinutes"/>'s zero does. A negative falls back to
    /// the default. The guard is <see cref="GooseSettings.ChatSendBound"/>.
    /// </remarks>
    public int GooseChatSendMinutes { get; set; } = 60;

    /// <summary>
    /// How many minutes a chat workspace's connection may keep failing to open
    /// before the <c>chat-listen-failing</c> check opens a finding - see
    /// <see cref="ChatListenFailingCheck"/>.
    /// </summary>
    /// <remarks>
    /// Sixty, because the listener's own wait tops out at ten minutes, so an hour
    /// is six full retries and not a blip. Zero turns the check off, as
    /// <see cref="GooseChatSendMinutes"/>'s zero does. A negative falls back to
    /// the default. The guard is <see cref="GooseSettings.ChatListenBound"/>.
    /// </remarks>
    public int GooseChatListenMinutes { get; set; } = 60;

    /// <summary>
    /// How long a pre-approved ticket may stand ready for the board to move
    /// - an approve hop or a close hop that is clear - before the
    /// <c>hop-waiting</c> check opens a finding, see <see cref="HopWaitingCheck"/>.
    /// Ten, because a hop takes no claim and needs no runner, so ten minutes
    /// is long enough for the board to have moved it. Zero turns the check off;
    /// a negative falls back to the default. The guard is
    /// <see cref="GooseSettings.HopWaitingBound"/>.
    /// </summary>
    public int GooseHopWaitingMinutes { get; set; } = 10;

    /// <summary>
    /// How long the board's own stuck mark, a ready step no live runner can
    /// take, or a ring or a dead-end chain may stand before the <c>stuck</c>
    /// check lists the ticket, see <see cref="GooseStuckCheck"/>. Sixty, so a
    /// single slow sweep or a runner mid-beat is not a false alarm. Zero turns
    /// the check off and clears its rows, as <see cref="GooseHopWaitingMinutes"/>'s
    /// zero does; a negative falls back to the default. The guard is
    /// <see cref="GooseSettings.StuckBound"/>.
    /// </summary>
    public int GooseStuckMinutes { get; set; } = 60;

    /// <summary>
    /// How many milliseconds a request may take before it writes one
    /// Information line naming its route pattern, time, statements and bytes -
    /// see <see cref="RequestTableMiddleware"/>.
    /// </summary>
    /// <remarks>
    /// Zero turns the line off, as <see cref="GooseTrainReadyMinutes"/>'s zero
    /// does. A negative falls back to the default. The guard is
    /// <see cref="RequestTable.SlowBound"/>.
    /// </remarks>
    public int SlowRequestMs { get; set; } = 1000;

    /// <summary>
    /// How many milliseconds a request may run before it writes one Warning line,
    /// while it is still running, naming its route pattern, time so far,
    /// statements and rows read - see <see cref="LongRequestCheck"/>. A route
    /// that waits on purpose (<see cref="HeldOpenAttribute"/>) gets its wait on
    /// top.
    /// </summary>
    /// <remarks>
    /// Zero turns the line off. A negative falls back to the default. The guard
    /// is <see cref="LongRequestCheck.Bound"/>.
    /// </remarks>
    public int LongRequestMs { get; set; } = 10000;

    /// <summary>
    /// The share of its ceiling, in percent, at which the managed heap writes one
    /// Warning line naming every request in flight - see
    /// <see cref="HeapPressureCheck"/>. The ceiling is the limit the runtime holds
    /// the heap to, which under a container memory limit is 75% of it by default.
    /// </summary>
    /// <remarks>
    /// Zero turns the line off. A negative, or one over 100, falls back to the
    /// default. The guard is <see cref="HeapPressureCheck.WarnPercent"/>.
    /// </remarks>
    public int HeapWarnPercent { get; set; } = 80;

    /// <summary>
    /// Seconds between the Information lines that say how the copy stands: heap,
    /// connection pools, threads and the requests since the line before - see
    /// <see cref="PressureLogCheck"/>. After a crash, the last of them is how it
    /// stood.
    /// </summary>
    /// <remarks>
    /// Zero turns the line off. A negative falls back to the default. The guard
    /// is <see cref="PressureLogCheck.Interval"/>.
    /// </remarks>
    public int PressureLogSeconds { get; set; } = 60;

    /// <summary>
    /// Absolute base URL of this Hatch install as it should be *printed* -
    /// e.g. "https://home.example.com". Empty by default and supplied at
    /// deploy (compose.yaml passes <c>Hatch__PublicBaseUrl</c> from the
    /// <c>HATCH_PUBLIC_URL</c> operator variable); deliberately never a literal
    /// in the repo, per docs/ethos.md.
    ///
    /// It exists because a link that leaves Hatch - the issue link a dispatched
    /// session writes into a pull request - has to carry the canonical host,
    /// which a runner reaching Hatch as <c>http://api:8080</c> could not
    /// otherwise get right. Left empty, the runner links with the address it
    /// reaches Hatch at. Everything else in the web apps is same-origin and
    /// needs no base URL at all.
    /// </summary>
    public string PublicBaseUrl { get; set; } = "";

    /// <summary>
    /// The value as a client should use it, or null if it is unset or unusable.
    /// Trailing slashes go (callers append rooted paths), and anything that
    /// isn't an absolute http(s) URL is rejected rather than passed on: a bare
    /// "home.example.com" in a pull request gives a reviewer nothing to open.
    /// </summary>
    public static string? NormalizeBaseUrl(string? value)
    {
        var trimmed = value?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(trimmed)) return null;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? trimmed
                : null;
    }

    /// <summary>
    /// The Android apps allowed to open this install's links without the user
    /// granting it by hand - deploy-time only, and never a literal in the repo,
    /// per docs/ethos.md (HA-265). Empty by default; <c>compose.yaml</c> passes
    /// <c>Hatch__AssetLinks__0__…</c> from the operator's <c>HATCH_ANDROID_PACKAGE</c>
    /// and <c>HATCH_ANDROID_CERT_FINGERPRINT</c> variables. Unlike
    /// <see cref="PublicBaseUrl"/>, a bad entry here is not left to degrade quietly:
    /// <see cref="AssetLinksValidation"/> rejects it at startup, because Android's
    /// own verification already fails silently and the config feeding it must not.
    /// </summary>
    public AssetLinkPackage[] AssetLinks { get; set; } = [];

    /// <summary>
    /// The key secrets are sealed under - base64 of exactly 32 bytes, supplied at
    /// deploy as <c>HATCH_SECRET_KEY</c> (compose.yaml passes it as
    /// <c>Hatch__SecretKey</c>). Empty means not set: the API still starts, says so
    /// once, and cannot save a secret. A value that is set and unusable stops the
    /// API at start - see <see cref="SecretKeyValidation"/>. Never logged and never
    /// returned by a route; only its key id (<see cref="SecretKeys.KeyId"/>) may be.
    /// </summary>
    public string SecretKey { get; set; } = "";

    /// <summary>
    /// The key before the current one, kept while values sealed under it are
    /// resealed - <c>HATCH_PREVIOUS_SECRET_KEY</c>, passed as
    /// <c>Hatch__PreviousSecretKey</c>. It opens values and seals none. Same form
    /// and same rules as <see cref="SecretKey"/>.
    /// </summary>
    public string PreviousSecretKey { get; set; } = "";

    public static bool IsValidPackageName(string value) =>
        Regex.IsMatch(value, @"^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$", RegexOptions.None, TimeSpan.FromSeconds(1));

    public static bool IsValidFingerprint(string value) =>
        Regex.IsMatch(value, @"^([0-9A-Fa-f]{2}:){31}[0-9A-Fa-f]{2}$", RegexOptions.None, TimeSpan.FromSeconds(1));
}

/// <summary>
/// A single statement's worth of <see cref="HatchOptions.AssetLinks"/>: one Android
/// app, identified by its package name, trusted for every certificate fingerprint
/// it was signed with (ordinarily one, until a key rotation needs both old and new
/// recognised at once).
/// </summary>
public class AssetLinkPackage
{
    public string PackageName { get; set; } = "";
    public string[] Sha256CertFingerprints { get; set; } = [];

    /// <summary>
    /// compose.yaml's blank-default slot: every field empty. The options binder has no
    /// way to represent "array index absent", so this is what an unconfigured phone
    /// binds to rather than an empty array - and it reads as unconfigured both here and
    /// in the route that serves it (AssetLinksController), not as the malformed entry it
    /// would be if only some of its fields were blank.
    /// </summary>
    public bool IsUnconfigured =>
        string.IsNullOrEmpty(PackageName) && Array.TrueForAll(Sha256CertFingerprints, string.IsNullOrEmpty);
}
