using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// The half of a press a run leaves to the database: two presses on one button at once leave one answer, and the next
/// item is given out once. The in-memory provider takes no lock, so only a real one can show it. Skips without a
/// Postgres; run it with <c>make test-api-db</c>.
/// </summary>
public class ChatWaitingRunDatabaseTests
{
    [SkippableFact]
    public async Task TwoPressesOnOneButtonAtOnce_AnswerOnce_AndTheNextItemIsGivenOnce()
    {
        var w = await RunWorld.NewAsync(database: true);
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        await w.SayAsync("an hour");
        var item = Assert.Single(await w.ItemsAsync());
        var connection = w.Db.Database.GetConnectionString()!;
        var gate = new TaskCompletionSource();

        var presses = new[] { "a0", "a1" }.Select(async verb =>
        {
            // One context of each per press, as two requests would have.
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
            await using var app = new AppDbContext(w.W.AppOptions);
            var press = w.PressOn(db, app);
            await gate.Task;
            await press.HandleAsync(w.W.Workspace, w.Pressed(item, verb), default);
        }).ToArray();

        // Let every context open before any press starts.
        await Task.Delay(200);
        gate.SetResult();
        await Task.WhenAll(presses);

        Assert.Single(await w.AnswersAsync());
        Assert.Equal(1, await w.Db.IssueEvents.CountAsync(e => e.Kind == EfHatchIssueEvent.Answered));
        Assert.Equal(1, Assert.Single(await w.RunsAsync()).DoneCount);
        Assert.Equal([EfHatchChatWaitingRunItem.Done, EfHatchChatWaitingRunItem.Sent], (await w.ItemsAsync()).Select(i => i.State));

        // The one that lost was told, in a reply only it sees, and sent nothing: one edit, one next item.
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);
        Assert.Single(w.Provider.Sends);
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
    }

    [SkippableFact]
    public async Task ARunStartedOnPostgres_TakesTheUniqueThread_AndASecondStartOfItIsRefused()
    {
        var w = await RunWorld.NewAsync(database: true);
        await w.AskAsync("Which?");

        await w.SayAsync("an hour", id: "1.900");
        await w.SayAsync("an hour", id: "1.900");

        Assert.Single(await w.RunsAsync());
        Assert.Single(w.Provider.ThreadPosts);
    }

    [SkippableFact]
    public async Task TwoCopiesOfOneReplyAtOnce_GiveOneOffer()
    {
        var w = await RunWorld.NewAsync(database: true);
        await w.AskAsync("Which?");
        var thread = (await w.SayAsync("an hour")).ThreadId;
        var connection = w.Db.Database.GetConnectionString()!;
        var gate = new TaskCompletionSource();
        var reply = w.W.Said("Use the second.", id: "1.700", thread: thread);

        var copies = new[] { 0, 1 }.Select(async _ =>
        {
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
            await using var app = new AppDbContext(w.W.AppOptions);
            var starter = w.StarterOn(db, app);
            await gate.Task;
            await starter.HandleAsync(w.W.Workspace, reply, default);
        }).ToArray();

        await Task.Delay(200);
        gate.SetResult();
        await Task.WhenAll(copies);

        // The item, and one offer: not two.
        Assert.Equal(2, w.Provider.ThreadPosts.Count);
        Assert.Equal("1.700", Assert.Single(await w.ItemsAsync()).ReplyMessageId);
    }

    [SkippableFact]
    public async Task TwoPressesOnTheSendButtonAtOnce_WriteOneAnswer()
    {
        var w = await RunWorld.NewAsync(database: true);
        await w.AskAsync("First?");
        await w.AskAsync("Second?");
        var thread = (await w.SayAsync("an hour")).ThreadId;
        await w.SayAsync("Use the second.", thread: thread);
        var item = Assert.Single(await w.ItemsAsync());
        var connection = w.Db.Database.GetConnectionString()!;
        var gate = new TaskCompletionSource();

        var presses = new[] { 0, 1 }.Select(async _ =>
        {
            await using var db = new HatchContext(new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options);
            await using var app = new AppDbContext(w.W.AppOptions);
            var press = w.PressOn(db, app);
            await gate.Task;
            await press.HandleAsync(w.W.Workspace, w.Pressed(item, ChatRunAction.Send, message: item.OfferMessageId), default);
        }).ToArray();

        await Task.Delay(200);
        gate.SetResult();
        await Task.WhenAll(presses);

        Assert.Equal("Use the second.", Assert.Single(await w.AnswersAsync()).Body);
        Assert.Equal(1, await w.Db.IssueEvents.CountAsync(e => e.Kind == EfHatchIssueEvent.Answered));
        Assert.Equal("This one is already done", Assert.Single(w.Provider.Replies).Content.Title);
    }
}
