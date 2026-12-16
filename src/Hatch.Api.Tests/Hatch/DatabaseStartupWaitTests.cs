using System.Net.Sockets;
using Hatch.Api.Ef;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// HA-3397: which database errors the API waits out at start, and which it
/// stops on. No database is needed - the open is a stand-in.
/// </summary>
public class DatabaseStartupWaitTests
{
    private const string Secret = "Password=hunter2";

    private static PostgresException Postgres(string sqlState, string message) =>
        new(message, "FATAL", "FATAL", sqlState);

    private static NpgsqlException Wrapping(Exception inner) => new("Exception while connecting", inner);

    public static TheoryData<Exception, bool> Decisions => new()
    {
        { Postgres("57P03", "the database system is starting up"), true },
        { Wrapping(new SocketException((int)SocketError.ConnectionRefused)), true },
        { Wrapping(new SocketException((int)SocketError.ConnectionReset)), true },
        { Wrapping(new SocketException((int)SocketError.HostNotFound)), true },
        { Wrapping(new IOException("Unable to read data from the transport connection")), true },
        { Wrapping(new TimeoutException()), true },
        { Postgres("28P01", "password authentication failed"), false },
        { Postgres("28000", "no pg_hba.conf entry"), false },
        { Postgres("3D000", "database does not exist"), false },
        { Postgres("42P01", "relation does not exist"), false },
        { new NpgsqlException("something else"), false },
        { new InvalidOperationException("not a database error"), false },
        { new SocketException((int)SocketError.ConnectionRefused), false },
    };

    [Theory]
    [MemberData(nameof(Decisions))]
    public void RetriesOnlyWhatPassesOnItsOwn(Exception error, bool transient) =>
        Assert.Equal(transient, DatabaseStartupWait.IsTransient(error));

    public static TheoryData<Exception, bool> Exits => new()
    {
        { new TimeoutException("The hatch database did not accept connections within 120 seconds"), true },
        { Postgres("28P01", "password authentication failed"), true },
        { Postgres("3D000", "database does not exist"), true },
        { new Quartz.SchedulerException("Database schema validation failed", Postgres("42P01", "relation does not exist")), true },
        { new Quartz.SchedulerException("Database schema validation failed", Postgres("57P03", "starting up")), true },
        // Not a database problem: left to propagate, so a host started in a test fails
        // that test and the process is not ended under the test runner.
        { new OptionsValidationException("HatchOptions", typeof(string), ["HATCH_SECRET_KEY is not a usable key"]), false },
        { new Quartz.SchedulerException("wrapped", new OptionsValidationException("HatchOptions", typeof(string), ["x"])), false },
        { new InvalidOperationException("not a database error"), false },
        { new OperationCanceledException(), false },
    };

    [Theory]
    [MemberData(nameof(Exits))]
    public void ExitsTheProcessOnlyForADatabaseFailure(Exception error, bool exits) =>
        Assert.Equal(exits, DatabaseStartupWait.IsDatabaseFailure(error));

    [Fact]
    public async Task WaitsOutAStartingDatabaseAndLogsTheWaitOnce()
    {
        var log = new RecordingLogger();
        var time = new FakeTimeProvider();
        var calls = 0;

        var wait = DatabaseStartupWait.WaitAsync(
            new DatabaseConnections($"Host=db;{Secret}", null), log, TimeSpan.FromSeconds(60), default, time,
            (_, _) => ++calls <= 2
                ? Task.FromException(Postgres("57P03", "the database system is starting up"))
                : Task.CompletedTask);
        await Pump(wait, time);

        Assert.Equal(3, calls);
        Assert.Equal(2, log.Lines.Count);
        Assert.Contains("hatch", log.Lines[0]);
        Assert.Contains("starting up", log.Lines[0]);
        Assert.All(log.Lines, l => Assert.DoesNotContain("hunter2", l));
        Assert.All(log.Lines, l => Assert.DoesNotContain("Password", l));
    }

    [Fact]
    public async Task SaysNothingWhenTheFirstTryWorks()
    {
        var log = new RecordingLogger();

        await DatabaseStartupWait.WaitAsync(
            new DatabaseConnections("Host=db", "Host=db"), log, TimeSpan.FromSeconds(60), default,
            open: (_, _) => Task.CompletedTask);

        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task StopsAtOnceOnACredentialFailure()
    {
        var calls = 0;

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => DatabaseStartupWait.WaitAsync(
            new DatabaseConnections("Host=db", "Host=db"), new RecordingLogger(), TimeSpan.FromSeconds(60), default,
            open: (_, _) =>
            {
                calls++;
                return Task.FromException(Postgres("28P01", "password authentication failed"));
            }));

        Assert.Equal("28P01", thrown.SqlState);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GivesUpOnceTheBoundHasPassed()
    {
        var time = new FakeTimeProvider();
        var calls = 0;

        var wait = DatabaseStartupWait.WaitAsync(
            new DatabaseConnections("Host=db", null), new RecordingLogger(), TimeSpan.FromSeconds(30), default, time,
            (_, _) =>
            {
                calls++;
                return Task.FromException(Postgres("57P03", "the database system is starting up"));
            });
        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => Pump(wait, time));

        Assert.True(calls > 2);
        Assert.Contains("hatch", thrown.Message);
        Assert.Contains("starting up", thrown.Message);
        Assert.IsType<PostgresException>(thrown.InnerException);
    }

    [Fact]
    public async Task SkipsBlankStrings()
    {
        var calls = 0;

        await DatabaseStartupWait.WaitAsync(
            new DatabaseConnections(null, "  "), new RecordingLogger(), TimeSpan.FromSeconds(60), default,
            open: (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            });

        Assert.Equal(0, calls);
    }

    /// <summary>Moves the fake clock on until the wait finishes, so its delays pass without sleeping.</summary>
    private static async Task Pump(Task wait, FakeTimeProvider time)
    {
        for (var i = 0; i < 1000 && !wait.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }
        await wait;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
