using System.Data;
using System.Data.Common;
using Hatch.Api.Modules.Hatch;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The request log line and the closed list of callers (HA-2792). The meter
/// itself is read in the queue test, and the statement counter against the
/// driver in the database lane, each beside the code they check.
/// </summary>
public class ScanTallyTests
{
    private const string Page = "src/Hatch.Web/apps/hatch/docs/troubleshooting.md";

    [Fact]
    public async Task ARequestThatRanAScan_WritesOneInformationLineWithItsFields()
    {
        var logs = new CapturedLogs();
        var middleware = new ScanTallyMiddleware(
            _ =>
            {
                var tally = ScanTally.Current!;
                tally.CountStatement();
                tally.CountStatement();
                tally.RecordScan(ScanCaller.Queue, outermost: true, elapsedTicks: 0);
                tally.RecordScan(ScanCaller.Queue, outermost: false, elapsedTicks: 0);
                tally.RecordTreeBuild();
                return Task.CompletedTask;
            },
            logs.CreateLogger("test").AsLogger<ScanTallyMiddleware>());

        await middleware.InvokeAsync(new DefaultHttpContext());

        var line = Assert.Single(logs.AtLevel(LogLevel.Information));
        Assert.Contains("Dispatch reads on unrouted: 2 scans, 0 loads, 1 tree builds, 2 statements, 0 ms in scans,", line);
        Assert.Contains("by caller queue=2", line);
    }

    [Fact]
    public async Task ARequestThatOnlyRead_WritesNothing()
    {
        var logs = new CapturedLogs();
        var middleware = new ScanTallyMiddleware(
            _ =>
            {
                ScanTally.Current!.CountStatement();
                return Task.CompletedTask;
            },
            logs.CreateLogger("test").AsLogger<ScanTallyMiddleware>());

        await middleware.InvokeAsync(new DefaultHttpContext());

        Assert.Empty(logs.Messages);
    }

    [Fact]
    public async Task TheTally_IsGoneWhenTheRequestEnds()
    {
        var middleware = new ScanTallyMiddleware(_ => Task.CompletedTask, new CapturedLogs().CreateLogger("test").AsLogger<ScanTallyMiddleware>());

        await middleware.InvokeAsync(new DefaultHttpContext());

        Assert.Null(ScanTally.Current);
    }

    [Fact]
    public void ANestedScan_TakesItsStatementsAndTheParentKeepsItsOwn()
    {
        using var probe = new ScanMeterProbe();

        var parent = ScanFrame.Push(ScanCaller.Next);
        StatementCounter.Instance.NonQueryExecuting(null!, null!, default);
        var child = ScanFrame.Push(ScanCaller.Next);
        StatementCounter.Instance.NonQueryExecuting(null!, null!, default);
        StatementCounter.Instance.NonQueryExecuting(null!, null!, default);
        child.Pop();
        parent.Pop();

        Assert.Equal(1, parent.Statements);
        Assert.Equal(2, child.Statements);
        Assert.Equal(3, probe.Tally.Statements);
    }

    [Fact]
    public void WithNoTally_TheCounterCountsNothingAndReturnsTheResultUntouched()
    {
        var result = StatementCounter.Instance.NonQueryExecuting(null!, null!, default);

        Assert.False(result.HasResult);
        Assert.Null(ScanTally.Current);
    }

    [Fact]
    public void EveryCaller_IsNamedOnTheTroubleshootingPage()
    {
        var page = File.ReadAllText(Path.Combine(MinimalDatabases.RepositoryRoot(), Page.Replace('/', Path.DirectorySeparatorChar)));

        var missing = ScanCaller.All.Where(c => !page.Contains($"`{c.Name}`", StringComparison.Ordinal)).Select(c => c.Name).ToList();

        Assert.True(
            missing.Count == 0,
            $"troubleshooting.md does not name the scan caller(s) {string.Join(", ", missing)}. Add each to \"A busy database\".");
    }

    [Fact]
    public void TheClosedList_HoldsEveryStaticMember()
    {
        var declared = typeof(ScanCaller).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.FieldType == typeof(ScanCaller))
            .Select(f => ((ScanCaller)f.GetValue(null)!).Name)
            .Order()
            .ToList();

        Assert.Equal(declared, ScanCaller.All.Select(c => c.Name).Order().ToList());
    }
}

/// <summary>
/// The row count the statement counter adds (HA-3892): each <c>Read</c> that
/// finds a row adds one to the tally that was current when the reader came
/// back, and nothing else the reader does adds or changes anything.
/// </summary>
public class RowCountingReaderTests
{
    // The interceptor reads only the duration from its event data, which a test
    // cannot build through a public constructor.
    private static CommandExecutedEventData Executed() =>
        (CommandExecutedEventData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CommandExecutedEventData));

    // CommandSource has no setter either; the property reads its backing field.
    private static CommandExecutedEventData Executed(CommandSource source)
    {
        var data = Executed();
        // Found by type, not by name: the field behind the property is not ours to spell.
        for (var type = typeof(CommandEventData); type is not null; type = type.BaseType)
        {
            var field = type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
                .FirstOrDefault(f => f.FieldType == typeof(CommandSource));
            if (field is null) continue;
            field.SetValue(data, source);
            break;
        }
        return data;
    }

    private static DbDataReader Table(int rows)
    {
        var table = new DataTable();
        table.Columns.Add("n", typeof(int));
        for (var i = 0; i < rows; i++) table.Rows.Add(i);
        return table.CreateDataReader();
    }

    [Fact]
    public void WithNoTallyCurrent_TheReaderComesBackAsItWasGiven()
    {
        using var reader = Table(2);

        Assert.Same(reader, StatementCounter.Instance.ReaderExecuted(null!, Executed(), reader));
    }

    [Fact]
    public async Task WithNoTallyCurrent_TheAsyncReaderComesBackAsItWasGiven()
    {
        await using var reader = Table(2);

        Assert.Same(reader, await StatementCounter.Instance.ReaderExecutedAsync(null!, Executed(), reader));
    }

    // The Npgsql provider casts the reader a save is given to NpgsqlDataReader,
    // so a save's reader is handed back as it came and its rows are not counted.
    [Fact]
    public void ASaveChangesReader_ComesBackAsItWasGiven_EvenWithATallyCurrent()
    {
        using var scope = ScanTally.Begin("test");
        using var reader = Table(2);

        var given = StatementCounter.Instance.ReaderExecuted(null!, Executed(CommandSource.SaveChanges), reader);

        Assert.Same(reader, given);
        Assert.True(given.Read());
        Assert.Equal(0, scope.Tally.RowsRead);
    }

    [Fact]
    public async Task ASaveChangesAsyncReader_ComesBackAsItWasGiven_EvenWithATallyCurrent()
    {
        using var scope = ScanTally.Begin("test");
        await using var reader = Table(2);

        var given = await StatementCounter.Instance.ReaderExecutedAsync(null!, Executed(CommandSource.SaveChanges), reader);

        Assert.Same(reader, given);
    }

    [Fact]
    public void ALinqQueryReader_IsCounted()
    {
        using var scope = ScanTally.Begin("test");
        using var reader = StatementCounter.Instance.ReaderExecuted(null!, Executed(CommandSource.LinqQuery), Table(2));

        Assert.IsType<RowCountingReader>(reader);
    }

    [Fact]
    public void ARead_AddsOnlyWhenItFindsARow()
    {
        using var scope = ScanTally.Begin("test");
        using var reader = StatementCounter.Instance.ReaderExecuted(null!, Executed(), Table(3));

        Assert.IsType<RowCountingReader>(reader);
        Assert.Equal(0, scope.Tally.RowsRead);

        Assert.True(reader.Read());
        Assert.Equal(1, scope.Tally.RowsRead);
        Assert.Equal(0, reader.GetInt32(0));
        Assert.True(reader.Read());
        Assert.True(reader.Read());
        Assert.Equal(3, scope.Tally.RowsRead);

        Assert.False(reader.Read());
        Assert.False(reader.Read());
        Assert.Equal(3, scope.Tally.RowsRead);
    }

    [Fact]
    public async Task AReadAsync_AddsOnlyWhenItFindsARow()
    {
        using var scope = ScanTally.Begin("test");
        await using var reader = await StatementCounter.Instance.ReaderExecutedAsync(null!, Executed(), Table(2));

        Assert.True(await reader.ReadAsync());
        Assert.True(await reader.ReadAsync());
        Assert.False(await reader.ReadAsync());

        Assert.Equal(2, scope.Tally.RowsRead);
    }

    [Fact]
    public async Task ARowRead_LandsOnTheRequestThatSentTheCommand_WhateverFlowReadsIt()
    {
        ScanTally tally;
        DbDataReader reader;
        using (var scope = ScanTally.Begin("test"))
        {
            tally = scope.Tally;
            reader = StatementCounter.Instance.ReaderExecuted(null!, Executed(), Table(2));
        }

        // The scope is over, as it is on a thread the request's context did not reach.
        Assert.Null(ScanTally.Current);
        await Task.Run(() => reader.Read());

        Assert.Equal(1, tally.RowsRead);
        reader.Dispose();
    }

    [Fact]
    public void EverythingElse_IsForwardedToTheReaderItWraps()
    {
        using var scope = ScanTally.Begin("test");
        using var reader = StatementCounter.Instance.ReaderExecuted(null!, Executed(), Table(1));

        Assert.Equal(1, reader.FieldCount);
        Assert.Equal("n", reader.GetName(0));
        Assert.Equal(0, reader.GetOrdinal("n"));
        Assert.Equal(typeof(int), reader.GetFieldType(0));
        Assert.True(reader.HasRows);
        Assert.True(reader.Read());
        Assert.False(reader.IsDBNull(0));
        Assert.Equal(0, reader[0]);
        Assert.Equal(0, reader["n"]);
        Assert.Equal(0, reader.GetFieldValue<int>(0));
        Assert.False(reader.IsClosed);

        reader.Close();
        Assert.True(reader.IsClosed);
        Assert.Equal(1, scope.Tally.RowsRead);
    }
}

internal static class LoggerShim
{
    /// <summary>The test's captured logger, seen as the typed one a middleware asks for.</summary>
    public static ILogger<T> AsLogger<T>(this ILogger logger) => new Typed<T>(logger);

    private sealed class Typed<T>(ILogger inner) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
