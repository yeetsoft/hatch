using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Services.Chat;
using Hatch.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The waiting list read for a named person where nobody is calling, on the host that ships: a chat listener has no
/// request, so the attention read, the stuck list and the scope must all work with none behind them, and the list must
/// be narrowed to the person's own projects. Skips without a Postgres.
/// </summary>
public class WaitingForPersonHostTests
{
    private const int CaseBudgetSeconds = 90;

    [SkippableFact(Timeout = (CaseBudgetSeconds + 10) * 1000)]
    public async Task AListenersScope_ReadsTheList_WithNoRequest_AndTheRunHandlersAreRegistered()
    {
        Skip.IfNot(HatchDatabase.Available, $"{HatchDatabase.Variable} is unset");

        var logs = new CapturedLogs();
        var deadline = new Deadline(TimeSpan.FromSeconds(CaseBudgetSeconds), () => string.Join(Environment.NewLine, logs.Messages));
        var (hatch, quartz) = await deadline.BoundAsync("creating the scratch databases", MinimalDatabases.CreateMigratedAsync);
        var factory = new MinimalFactory(hatch, quartz, logs);
        try
        {
            await deadline.BoundAsync("starting the host", () => Task.Run(() => factory.CreateClient().Dispose()));

            string key;
            await using (var seed = factory.Services.CreateAsyncScope())
            {
                var db = seed.ServiceProvider.GetRequiredService<HatchContext>();
                var project = new EfHatchProject { Key = "HW", Name = "Host", CreatedAt = DateTimeOffset.UtcNow };
                db.Projects.Add(project);
                await db.SaveChangesAsync();

                // Not the board's first column: a ticket still being written is nobody's to answer.
                var status = (await db.Statuses.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync())
                    .Where(s => !s.IsTerminal && !s.IsDeferred).Skip(1).First();
                var issue = new EfHatchIssue
                {
                    ProjectId = project.Id, Number = 1, Type = "task", Title = "A ticket", Description = "", StatusId = status.Id,
                    Rank = 1024, CreatedBy = "operator", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
                };
                db.Issues.Add(issue);
                await db.SaveChangesAsync();
                db.Comments.Add(new EfHatchComment
                {
                    IssueId = issue.Id, Author = "hatch-agent", AuthorKind = ActorKind.Key, Body = "Which way?",
                    Kind = EfHatchComment.Question, Level = QuestionLevels.HoldName,
                    Options = Questions.WriteOptions([new QuestionOptionDto("left", Recommended: true), new QuestionOptionDto("right")]),
                    CreatedAt = DateTimeOffset.UtcNow,
                });
                await db.SaveChangesAsync();
                key = IssueKey.Format(project.Key, issue.Number);
            }

            // A scope of its own, as the listener makes one: no HTTP context, nobody calling.
            await using var scope = factory.Services.CreateAsyncScope();
            var list = scope.ServiceProvider.GetRequiredService<IWaitingForPerson>();
            var waiting = await deadline.BoundAsync("reading the list", () => list.ReadAsync(LocalCaller.PersonId, default));

            var item = Assert.Single(waiting.Items);
            Assert.Equal((WaitingKinds.QuestionOptions, key), (item.Kind, item.Key));

            // The module registers what a run needs, and the starter last of the message handlers.
            var handlers = scope.ServiceProvider.GetServices<IChatMessageHandler>().Select(h => h.GetType()).ToList();
            Assert.True(handlers.IndexOf(typeof(ChatWaitingRunStarter)) > handlers.IndexOf(typeof(ChatConversationFiler)));
            Assert.True(handlers.IndexOf(typeof(ChatWaitingRunStarter)) > handlers.IndexOf(typeof(ChatDirectMessageFiler)));
            Assert.Contains(typeof(ChatWaitingRunPress), scope.ServiceProvider.GetServices<IChatPressHandler>().Select(h => h.GetType()));
            Assert.Equal(
                [typeof(QuestionFinisher), typeof(ProseQuestionFinisher), typeof(ReviewFinisher), typeof(CloseFinisher), typeof(HumanWorkFinisher), typeof(AmbitionFinisher),
                 typeof(StalledFinisher), typeof(FindingFinisher)],
                scope.ServiceProvider.GetServices<IWaitingFinisher>().Select(f => f.GetType()));
        }
        finally
        {
            await deadline.BoundAsync("stopping the host", () => factory.DisposeAsync().AsTask());
            await deadline.BoundAsync("dropping the scratch databases", () => MinimalDatabases.DropAsync(hatch, quartz));
        }
    }
}
