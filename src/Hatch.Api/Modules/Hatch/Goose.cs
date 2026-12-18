using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One thing the goose looks at every sweep. Registered with the container in
/// the order it should run; <see cref="GooseJob"/> takes them as registered.
/// </summary>
public interface IGooseCheck
{
    /// <summary>Names the check in a run. Stable: a rename reads as a changed conclusion.</summary>
    string Name { get; }

    Task<GooseObservation> RunAsync(CancellationToken ct);
}

/// <summary>
/// What a check saw and what it made of it, both free-form text.
/// <see cref="Looked"/> is for a person reading the run and never decides
/// whether two sweeps are the same; <see cref="Concluded"/> does.
/// </summary>
public record GooseObservation(string Looked, string Concluded);

/// <summary>One check's part of a sweep, as stored in <see cref="EfHatchGooseRun.Entries"/>.</summary>
public record GooseEntry(string Check, string Looked, string Concluded, bool Failed, string? Error)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Whether two entries reached the same conclusion. Never compares
    /// <see cref="Looked"/>, and nothing here carries a timing.
    /// </summary>
    public bool SameConclusionAs(GooseEntry other) =>
        Check == other.Check && Failed == other.Failed && Concluded == other.Concluded && Error == other.Error;

    public static string Write(IReadOnlyList<GooseEntry> entries) => JsonSerializer.Serialize(entries, Json);

    public static List<GooseEntry> Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<GooseEntry>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// When this process started, kept for the attention read's judgement that the
/// goose has stopped: with no run stored there is no last sweep to measure from,
/// and "the server has been up three intervals and no sweep has ever been
/// recorded" needs a clock that outlives a request. A singleton, as
/// <see cref="BackupStatus"/> is, and never written after construction.
/// </summary>
public class GooseWatch(TimeProvider? clock = null)
{
    /// <summary>When this process started.</summary>
    public DateTimeOffset StartedAt { get; } = (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>
    /// When the goose last swept and whether it has stopped, at <paramref name="now"/>:
    /// stopped is the newest run's last sweep being older than three intervals,
    /// or - with no run stored - the server having been up that long. The one
    /// rule, read by the attention page and by <see cref="ChatProblemWatch"/>.
    /// Read through <c>GooseRuns</c>, which has no query filter, so a narrowed
    /// caller still learns the goose has stopped. The sweep writes nothing for it.
    /// </summary>
    public static async Task<AttentionGooseDto> JudgeAsync(
        HatchContext db, GooseWatch watch, HatchOptions options, DateTimeOffset now, CancellationToken ct)
    {
        var lastRan = await db.GooseRuns.AsNoTracking()
            .OrderByDescending(r => r.LastRanAt)
            .Select(r => (DateTimeOffset?)r.LastRanAt)
            .FirstOrDefaultAsync(ct);
        var interval = GooseSettings.IntervalSeconds(options);
        var stopped = now - (lastRan ?? watch.StartedAt) > TimeSpan.FromSeconds(3L * interval);
        return new AttentionGooseDto(lastRan, interval, stopped);
    }
}

/// <summary>
/// The goose's two options, guarded in one place as <see cref="BackupService"/>
/// guards <see cref="HatchOptions.BackupKeepDays"/>: a value that cannot mean
/// anything falls back to <see cref="HatchOptions"/>'s own default.
/// </summary>
public static class GooseSettings
{
    /// <summary>Seconds between sweeps. Zero or negative falls back to the default.</summary>
    public static int IntervalSeconds(HatchOptions options) =>
        options.GooseIntervalSeconds > 0 ? options.GooseIntervalSeconds : new HatchOptions().GooseIntervalSeconds;

    /// <summary>
    /// Days a run is kept after its last sweep. Zero keeps everything - the
    /// operator turning pruning off - and only a negative falls back.
    /// </summary>
    public static int KeepDays(HatchOptions options) =>
        options.GooseKeepDays >= 0 ? options.GooseKeepDays : new HatchOptions().GooseKeepDays;

    /// <summary>
    /// How long <see cref="TrainReadyCheck"/>'s bound is. Zero turns the check
    /// off - the operator's own choice, as <see cref="KeepDays"/>'s zero is -
    /// and only a negative falls back to the default.
    /// </summary>
    public static TimeSpan TrainReadyBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseTrainReadyMinutes >= 0 ? options.GooseTrainReadyMinutes : new HatchOptions().GooseTrainReadyMinutes);

    /// <summary>
    /// How long <see cref="ReadyUnclaimedCheck"/>'s bound is. Zero turns the
    /// check off, as <see cref="TrainReadyBound"/>'s does; a negative falls
    /// back to the default.
    /// </summary>
    public static TimeSpan UnclaimedBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseUnclaimedMinutes >= 0 ? options.GooseUnclaimedMinutes : new HatchOptions().GooseUnclaimedMinutes);

    /// <summary>
    /// How long <see cref="ReadyNoRunnerCheck"/>'s bound is. Zero turns the
    /// check off, as <see cref="TrainReadyBound"/>'s does; a negative falls
    /// back to the default.
    /// </summary>
    public static TimeSpan NoRunnerBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseNoRunnerMinutes >= 0 ? options.GooseNoRunnerMinutes : new HatchOptions().GooseNoRunnerMinutes);

    /// <summary>
    /// How many idle live runners <see cref="WipHoldingCheck"/> waits for. Zero
    /// turns the check off, as <see cref="TrainReadyBound"/>'s does; a negative
    /// falls back to the default.
    /// </summary>
    public static int WipIdleRunners(HatchOptions options) =>
        options.GooseWipIdleRunners >= 0 ? options.GooseWipIdleRunners : new HatchOptions().GooseWipIdleRunners;

    /// <summary>
    /// How long <see cref="WipHoldingCheck"/>'s bound is. Zero turns the check
    /// off, as <see cref="TrainReadyBound"/>'s does; a negative falls back to
    /// the default.
    /// </summary>
    public static TimeSpan WipIdleBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseWipIdleMinutes >= 0 ? options.GooseWipIdleMinutes : new HatchOptions().GooseWipIdleMinutes);

    /// <summary>
    /// How many repeated claims <see cref="RepeatClaimsCheck"/> waits for. Zero
    /// turns the check off, and only a negative falls back to the default.
    /// </summary>
    public static int RepeatClaims(HatchOptions options) =>
        options.GooseRepeatClaims >= 0 ? options.GooseRepeatClaims : new HatchOptions().GooseRepeatClaims;

    /// <summary>
    /// How long a question may wait before <see cref="QuestionsWaitingCheck"/>
    /// opens a finding. Zero turns the check off, as <see cref="TrainReadyBound"/>'s
    /// zero does, and only a negative falls back to the default.
    /// </summary>
    public static TimeSpan QuestionBound(HatchOptions options) => TimeSpan.FromHours(
        options.GooseQuestionHours >= 0 ? options.GooseQuestionHours : new HatchOptions().GooseQuestionHours);

    /// <summary>
    /// How long a ticket may stand before <see cref="StandingStillCheck"/> opens
    /// a finding. Zero turns the check off, as <see cref="TrainReadyBound"/>'s
    /// zero does, and only a negative falls back to the default.
    /// </summary>
    public static TimeSpan StandingBound(HatchOptions options) => TimeSpan.FromHours(
        options.GooseStandingHours >= 0 ? options.GooseStandingHours : new HatchOptions().GooseStandingHours);

    /// <summary>
    /// How long sends to a chat room or workspace may keep failing before
    /// <see cref="ChatSendsFailingCheck"/> opens a finding. Zero turns the check
    /// off, as <see cref="TrainReadyBound"/>'s zero does, and only a negative
    /// falls back to the default.
    /// </summary>
    public static TimeSpan ChatSendBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseChatSendMinutes >= 0 ? options.GooseChatSendMinutes : new HatchOptions().GooseChatSendMinutes);

    /// <summary>
    /// How long a chat workspace's connection may keep failing before
    /// <see cref="ChatListenFailingCheck"/> opens a finding. Zero turns the check
    /// off, as <see cref="ChatSendBound"/>'s zero does, and only a negative falls
    /// back to the default.
    /// </summary>
    public static TimeSpan ChatListenBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseChatListenMinutes >= 0 ? options.GooseChatListenMinutes : new HatchOptions().GooseChatListenMinutes);

    /// <summary>
    /// How long a pre-approved ticket may stand ready for the board to move
    /// before <see cref="HopWaitingCheck"/> opens a finding. Zero turns the check
    /// off, as <see cref="UnclaimedBound"/>'s does; a negative falls back to the
    /// default.
    /// </summary>
    public static TimeSpan HopWaitingBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseHopWaitingMinutes >= 0 ? options.GooseHopWaitingMinutes : new HatchOptions().GooseHopWaitingMinutes);

    /// <summary>
    /// How long <see cref="GooseStuckCheck"/>'s bound is. Zero turns the check
    /// off, as <see cref="HopWaitingBound"/>'s does; a negative falls back to
    /// the default.
    /// </summary>
    public static TimeSpan StuckBound(HatchOptions options) => TimeSpan.FromMinutes(
        options.GooseStuckMinutes >= 0 ? options.GooseStuckMinutes : new HatchOptions().GooseStuckMinutes);
}

/// <summary>One label and value a <see cref="FindingCheck"/> reported for a finding, as stored in <see cref="EfHatchGooseFinding.Evidence"/>.</summary>
public record GooseFindingEvidence(string Label, string Value)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Write(IReadOnlyList<GooseFindingEvidence> evidence) => JsonSerializer.Serialize(evidence, Json);

    public static List<GooseFindingEvidence> Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<GooseFindingEvidence>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Keeps two sweeps from running at once, on this instance or another.
/// <see cref="GooseJob"/> has <c>[DisallowConcurrentExecution]</c>, but Quartz
/// only keeps a firing to one copy at a time - a second copy's sweep still
/// runs on its own schedule, so the lock lives in the database to keep both
/// copies' sweeps from overlapping.
/// </summary>
public interface IGooseLock
{
    /// <summary>
    /// Takes the lock, or returns null when another sweep holds it. Disposing
    /// what is returned releases it.
    /// </summary>
    Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct);
}

/// <summary>
/// A Postgres session advisory lock, held on a connection of its own for the
/// whole sweep. Its own connection, so the context's work neither shares nor
/// ends the session, and a process that dies mid-sweep drops the lock when its
/// connection does.
/// </summary>
public sealed class PostgresGooseLock : IGooseLock
{
    /// <summary>The lock's key, arbitrary but fixed - "goose" in ASCII. Advisory locks are per database.</summary>
    private const long Key = 0x676F6F7365;

    public Task<IAsyncDisposable?> TryAcquireAsync(HatchContext db, CancellationToken ct)
    {
        var connectionString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The Hatch context has no connection string to take the sweep lock on");

        return PostgresAdvisoryLock.TryAcquireAsync(connectionString, Key, ct);
    }
}

/// <summary>
/// The one way Hatch takes a Postgres session advisory lock: on a connection
/// of its own, without waiting. Whatever holds it keeps that connection open
/// until it is disposed, and a process that dies drops the lock with its
/// session. Keys are per database, and each caller has one of its own.
/// </summary>
internal static class PostgresAdvisoryLock
{
    /// <summary>
    /// Takes the lock <paramref name="key"/> on a new connection to
    /// <paramref name="connectionString"/>, or returns null when another
    /// session holds it. Disposing what is returned releases it.
    /// </summary>
    public static async Task<IAsyncDisposable?> TryAcquireAsync(string connectionString, long key, CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);

            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", key);

            if ((bool)(await command.ExecuteScalarAsync(ct))!) return new Held(connection, key);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }

    /// <summary>
    /// <see cref="TryAcquireAsync"/>, for a lock that is held for the life of a
    /// process rather than one sweep: the hold can be asked whether its session
    /// is still alive, since a session that has died has lost the lock.
    /// <paramref name="afterTaking"/> runs on the connection once the lock is
    /// taken, before the hold is returned; if it throws the lock is released and
    /// the exception goes up.
    /// </summary>
    public static async Task<AdvisoryHold?> TryHoldAsync(
        string connectionString, long key, Func<NpgsqlConnection, CancellationToken, Task>? afterTaking, CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);

            await using (var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection))
            {
                command.Parameters.AddWithValue("key", key);
                if (!(bool)(await command.ExecuteScalarAsync(ct))!)
                {
                    await connection.DisposeAsync();
                    return null;
                }
            }

            if (afterTaking is not null) await afterTaking(connection, ct);

            return new AdvisoryHold(connection, key);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// A lock taken by <see cref="TryHoldAsync"/>. Disposing it releases the
    /// lock. Disposed twice at once - the host stopped twice under
    /// WebApplicationFactory - it releases once, and the second caller waits on
    /// the first's release rather than closing the connection under it.
    /// </summary>
    internal sealed class AdvisoryHold(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        private readonly object gate = new();
        private Task? release;

        /// <summary>The session the lock is held on.</summary>
        internal NpgsqlConnection Connection => connection;

        /// <summary>
        /// Whether the session is still there: a round trip on it. False when it
        /// cannot be made - the connection is gone, and the lock with it.
        /// </summary>
        public async Task<bool> StillHeldAsync(CancellationToken ct)
        {
            try
            {
                await using var command = new NpgsqlCommand("SELECT 1", connection);
                await command.ExecuteScalarAsync(ct);
                return true;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return false;
            }
        }

        public ValueTask DisposeAsync()
        {
            lock (gate) return new ValueTask(release ??= ReleaseAsync(connection, key));
        }
    }

    /// <summary>How long an unlock may take before the connection is closed under it. The lock goes with the session either way.</summary>
    private static readonly TimeSpan ReleaseBudget = TimeSpan.FromSeconds(5);

    /// <summary>Lets the lock go and closes its session. Bounded, so no holder can hang on it.</summary>
    private static async Task ReleaseAsync(NpgsqlConnection connection, long key)
    {
        try
        {
            using var budget = new CancellationTokenSource(ReleaseBudget);
            await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
            command.Parameters.AddWithValue("key", key);
            await command.ExecuteScalarAsync(budget.Token);
        }
        catch
        {
            // A connection that cannot say so, or does not say so in time, loses the lock with its session below.
        }

        await connection.DisposeAsync();
    }

    private sealed class Held(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                command.Parameters.AddWithValue("key", key);
                await command.ExecuteScalarAsync();
            }
            catch
            {
                // A connection that cannot say so has already lost the lock with its session.
            }

            await connection.DisposeAsync();
        }
    }
}
