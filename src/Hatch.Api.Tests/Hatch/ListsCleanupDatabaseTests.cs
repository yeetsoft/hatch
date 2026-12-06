using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Auth;
using Hatch.Api.Tests.Auth;
using Hatch.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// An admin's delete of a list, on a real Postgres. The in-memory provider applies no foreign key, so
/// it cannot say whether the rows go in an order the database accepts: a question and its answer
/// point at each other, a todo's parent is another todo of the list, and the project's key refuses
/// while anything still holds it. Skips without a Postgres; run it with <c>make test-api-db</c>.
/// </summary>
[Collection(HatchDatabaseCollection.Name)]
public class ListsCleanupDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task ADeleteTakesTheTodosTheirTrailsAndTheAttachments_AndNothingOfAnotherList()
    {
        Skip.IfNot(HatchDatabase.Available, "HATCH_TEST_DATABASE_URL is unset - run `make test-api-db`.");
        var connection = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connection).Options;

        var gone = Guid.NewGuid();
        await using (var seed = new HatchContext(options))
        {
            var status = new EfHatchStatus { Name = "todo", SortOrder = 20 };
            seed.Statuses.Add(status);
            await seed.SaveChangesAsync();

            foreach (var key in new[] { "ABC", "KEP" })
            {
                var list = new EfHatchProject { Key = key, Name = key, Kind = ProjectKinds.List, CreatedAt = Now };
                seed.Projects.Add(list);
                seed.ProjectMembers.Add(new EfHatchProjectMember { Project = list, PersonId = gone, Role = ProjectMemberRole.Owner, CreatedAt = Now });

                var epic = NewIssue(list, status, 1);
                var story = NewIssue(list, status, 2);
                story.Parent = epic;
                seed.Issues.AddRange(epic, story);

                var question = new EfHatchComment { Issue = story, Author = "a", Body = "q", Kind = EfHatchComment.Question, CreatedAt = Now };
                seed.Comments.Add(question);
                seed.IssueEvents.Add(new EfHatchIssueEvent { Issue = story, Actor = "a", Kind = EfHatchIssueEvent.Created, At = Now });
                seed.IssueEvents.Add(new EfHatchIssueEvent { Issue = epic, Actor = "a", Kind = EfHatchIssueEvent.Created, At = Now });
                seed.ListTodayLines.Add(new EfHatchListTodayLine { Project = list, PersonId = gone, AfterTodo = story });
                seed.Attachments.Add(new EfHatchAttachment
                {
                    Id = Guid.NewGuid(), Bytes = [1], ContentType = "image/png", FileName = "image.png", Size = 1, Project = list, CreatedAt = Now,
                });
                await seed.SaveChangesAsync();

                // The answer names the question, a foreign key of its own that the database refuses to break.
                seed.Comments.Add(new EfHatchComment { Issue = story, Author = "b", Body = "a", Kind = EfHatchComment.Answer, AnswersId = question.Id, CreatedAt = Now });
                await seed.SaveChangesAsync();
            }
        }

        await using (var db = new HatchContext(options))
        {
            // Nobody is live: the directory resolves no one.
            var actors = new StubActorDirectory { Me = new Actor(ActorKind.Person, Guid.NewGuid(), "Admin") };
            var caller = new StubCallerIdentity { Person = new EfPerson { Name = "Admin", CreatedAt = Now, UpdatedAt = Now } };
            var lists = new ListsController(db, new FakeTimeProvider(Now), caller, actors, new ProjectAccess(db, actors), new RankService(db), TestClaims.With(), new ListAgents(db, new StubAuthService(), new FakeTimeProvider(Now)), new StubAuthService(), NullLogger<ListsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var result = await lists.DeleteListForAdmin("ABC", new ListCleanupRequest("ABC"), default);

            Assert.IsType<NoContentResult>(result);
        }

        await using var check = new HatchContext(options);
        Assert.Equal(["KEP"], await check.Projects.IgnoreQueryFilters().Select(p => p.Key).ToListAsync());
        Assert.Equal(1, await check.ProjectMembers.IgnoreQueryFilters().CountAsync());
        Assert.Equal(2, await check.Issues.IgnoreQueryFilters().CountAsync());
        Assert.Equal(2, await check.Comments.IgnoreQueryFilters().CountAsync());
        Assert.Equal(2, await check.IssueEvents.IgnoreQueryFilters().CountAsync());
        Assert.Equal(1, await check.Attachments.IgnoreQueryFilters().CountAsync());
        Assert.Equal(1, await check.ListTodayLines.IgnoreQueryFilters().CountAsync());
    }

    private static EfHatchIssue NewIssue(EfHatchProject list, EfHatchStatus status, int number) => new()
    {
        Project = list, ProjectId = 0, Number = number, Type = "story", Title = "a todo", Status = status, StatusId = 0, Rank = number * 1000,
        CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
    };
}
