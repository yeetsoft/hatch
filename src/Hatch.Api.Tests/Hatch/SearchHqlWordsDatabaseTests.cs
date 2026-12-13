using Hatch.Api.Modules.Hatch;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The <c>text</c> and <c>title</c> fields of HQL (HA-3237), on the Postgres that
/// ships: the match runs against a search vector, which only Postgres has. Each
/// place plain search reads holds the words "drill garage" on an issue of its
/// own, so a field that reads too little or too much shows.
///
/// <para>Skipped without <c>HATCH_TEST_DATABASE_URL</c>; <c>make test-api-db</c>
/// sets it.</para>
/// </summary>
/// <remarks>
/// The board, oldest first:
/// <code>
/// AAA-1 task  closed - title "garage drill rack"
/// AAA-2 task  open   - title "garage drill rack"     (ties with AAA-1; made later)
/// AAA-3 task  open   - the words in the description
/// AAA-4 task  open   - the words in the Specification
/// AAA-5 task  open   - the words in a comment
/// AAA-6 task  open   - the words in the work log
/// AAA-7 task  open   - the words in a previous title
/// AAA-8 bug   open   - no words
/// AAA-9 epic  open   - "drill" and nothing more
/// </code>
/// </remarks>
[Collection(HatchDatabaseCollection.Name)]
public class SearchHqlWordsDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] Everything = ["AAA-1", "AAA-2", "AAA-3", "AAA-4", "AAA-5", "AAA-6", "AAA-7", "AAA-8", "AAA-9"];

    // ---- The same answer as plain search (criteria 1 to 3) ----

    [SkippableFact]
    public async Task TextTilde_ListsWhatPlainSearchListsForTheSameWords_InTheSameOrderWithTheSameTotal()
    {
        var h = await NewAsync();

        var plain = await h.SearchAsync("drill garage", "text");
        var query = await h.SearchAsync("text ~ \"drill garage\"", "hql");

        Assert.Equal(7, plain.Total);
        Assert.Equal(plain.Total, query.Total);
        Assert.Equal(plain.Hits.Select(x => x.Card.Key), query.Hits.Select(x => x.Card.Key));
        Assert.Equal(plain.Hits.Select(x => x.Matched), query.Hits.Select(x => x.Matched));
    }

    [SkippableFact]
    public async Task TextTilde_ReadsTheTitleThePreviousTitlesTheDescriptionTheSpecificationTheCommentsAndTheWorkLog()
    {
        var h = await NewAsync();

        var found = await h.KeysAsync("text ~ \"drill garage\"");

        Assert.Equal(["AAA-1", "AAA-2", "AAA-3", "AAA-4", "AAA-5", "AAA-6", "AAA-7"], found.Order());
    }

    [SkippableFact]
    public async Task TitleTilde_ReadsTheCurrentTitleAlone()
    {
        var h = await NewAsync();

        Assert.Equal(["AAA-1", "AAA-2"], (await h.KeysAsync("title ~ \"drill garage\"")).Order());
        Assert.Empty(await h.KeysAsync("title ~ lives"));
        Assert.Empty(await h.KeysAsync("title ~ hammock"));
    }

    [SkippableFact]
    public async Task Words_AreReadAsThePlainSearchBoxReadsThem()
    {
        var h = await NewAsync();

        // The start of a word, in any case, with the punctuation ignored.
        var plain = await h.KeysAsync("DRILL, gar", "text");

        Assert.Equal(plain, await h.KeysAsync("text ~ \"DRILL, gar\""));
        Assert.Equal(plain, await h.KeysAsync("text ~ \"drill garage\""));
        Assert.Equal(2, (await h.KeysAsync("title ~ \"DRILL, gar\"")).Length);
    }

    [SkippableTheory]
    [InlineData("text ~ \"!!\"", "column 8: words need a letter or a digit - \"!!\" has none")]
    [InlineData("title !~ \" \"", "column 10: words need a letter or a digit - \" \" has none")]
    public async Task AValueWithNoLetterOrDigit_IsRefused(string q, string sentence)
    {
        var h = await NewAsync();

        var result = await h.Search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql");

        Assert.Equal(sentence, Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    // ---- !~ leaves out what ~ lists (criterion 4) ----

    [SkippableTheory]
    [InlineData("text ~ \"drill garage\"", "text !~ \"drill garage\"")]
    [InlineData("title ~ \"drill garage\"", "title !~ \"drill garage\"")]
    [InlineData("text ~ drill", "text !~ drill")]
    [InlineData("title ~ plan", "title !~ plan")]
    public async Task NotTilde_ListsExactlyWhatTildeLeavesOut(string positive, string negative)
    {
        var h = await NewAsync();

        var yes = await h.KeysAsync(positive);
        var no = await h.KeysAsync(negative);

        Assert.NotEmpty(yes);
        Assert.NotEmpty(no);
        Assert.Empty(yes.Intersect(no));
        Assert.Equal(Everything.Order(), yes.Concat(no).Order());
    }

    [SkippableFact]
    public async Task ANotAroundATilde_IsTheSameAsNotTilde()
    {
        var h = await NewAsync();

        Assert.Equal(await h.KeysAsync("text !~ drill"), await h.KeysAsync("not text ~ drill"));
        Assert.Equal(await h.KeysAsync("title !~ drill"), await h.KeysAsync("not (title ~ drill)"));
    }

    // ---- The order of the hits (criterion 5) ----

    [SkippableFact]
    public async Task AClosedIssue_ComesAheadOfAnOpenOneThatTiesWithIt_EvenMadeFirst()
    {
        var h = await NewAsync();

        // AAA-1 is closed and was made first; AAA-2 is open and newer, and the
        // same title gives it the same rank, so only the tie-break puts AAA-1 first.
        Assert.Equal(["AAA-1", "AAA-2"], await h.KeysAsync("title ~ \"drill garage\""));
    }

    [SkippableFact]
    public async Task ABetterMatch_ComesBeforeAWorseOne()
    {
        var h = await NewAsync();

        var keys = await h.KeysAsync("text ~ \"drill garage\"");

        // The title is weighted above the rest, so the two with the words there lead.
        Assert.Equal(["AAA-1", "AAA-2"], keys[..2]);
    }

    [SkippableFact]
    public async Task AQueryWithNoTilde_StaysNewestFirst_AndMarksNothing()
    {
        var h = await NewAsync();

        var query = await h.SearchAsync("type = task", "hql");
        var plain = await h.SearchAsync(null, "text", type: "task");

        Assert.Equal(plain.Hits.Select(x => x.Card.Key), query.Hits.Select(x => x.Card.Key));
        Assert.Equal("AAA-1", query.Hits[0].Card.Key);
        Assert.All(query.Hits, x => Assert.Empty(x.Matched));
    }

    [SkippableFact]
    public async Task AnOrderBy_ListsByItsOwnFieldNotByRank_WithMatchedUnchanged()
    {
        var h = await NewAsync();

        var found = await h.SearchAsync("title ~ drill order by created asc", "hql");

        Assert.Equal(["AAA-1", "AAA-2", "AAA-9"], found.Hits.Select(x => x.Card.Key));
        Assert.All(found.Hits, x => Assert.Equal(["title"], x.Matched));
    }

    [SkippableFact]
    public async Task ATildeUnderANot_DoesNotRank_AndTheOrderIsNewestFirst()
    {
        var h = await NewAsync();

        var query = await h.KeysAsync("text !~ drill");
        var newestFirst = await h.KeysAsync("type in (task, bug, epic)");

        Assert.Equal(newestFirst.Where(query.Contains), query);
    }

    [SkippableFact]
    public async Task ATildeAlongsideANegatedOne_RanksByTheFirstAlone()
    {
        var h = await NewAsync();

        var alone = await h.KeysAsync("text ~ drill");
        var with = await h.KeysAsync("text ~ drill and not title ~ rack");

        Assert.Equal(alone.Where(k => k is not ("AAA-1" or "AAA-2")), with);
    }

    // ---- Where the words were found (criterion 6) ----

    [SkippableFact]
    public async Task Matched_SaysWhereTheWordsOfEveryTildeClauseWereFound()
    {
        var h = await NewAsync();

        var found = await h.SearchAsync("text ~ lives or title ~ rack", "hql");
        var matched = found.Hits.ToDictionary(x => x.Card.Key, x => x.Matched.ToArray());

        Assert.Equal(["title"], matched["AAA-1"]);
        Assert.Equal(["title"], matched["AAA-2"]);
        Assert.Equal(["description"], matched["AAA-3"]);
        Assert.Equal(3, found.Total);
    }

    [SkippableFact]
    public async Task Matched_FollowsPlainSearch_ForEachPlaceItReads()
    {
        var h = await NewAsync();

        var query = (await h.SearchAsync("text ~ \"drill garage\"", "hql")).Hits.ToDictionary(x => x.Card.Key, x => x.Matched.ToArray());

        Assert.Equal(["title"], query["AAA-1"]);
        Assert.Equal(["description"], query["AAA-3"]);
        Assert.Equal(["specification"], query["AAA-4"]);
        Assert.Equal(["comment"], query["AAA-5"]);
        Assert.Equal(["work-log"], query["AAA-6"]);
        Assert.Equal(["previous-title"], query["AAA-7"]);
    }

    [SkippableFact]
    public async Task Matched_IsEmptyForANotTilde()
    {
        var h = await NewAsync();

        var found = await h.SearchAsync("text !~ drill", "hql");

        Assert.NotEmpty(found.Hits);
        Assert.All(found.Hits, x => Assert.Empty(x.Matched));
    }

    [SkippableFact]
    public async Task ATildeJoinedToOtherFields_NarrowsAsAndDoes()
    {
        var h = await NewAsync();

        Assert.Equal(["AAA-8"], await h.KeysAsync("type = bug and text !~ drill"));
        Assert.Equal(["AAA-3", "AAA-4", "AAA-5", "AAA-6", "AAA-7"],
            (await h.KeysAsync("type = task and text ~ \"drill garage\" and not title ~ rack")).Order());
    }

    // ---- The reader's view (criterion 7) ----

    [SkippableFact]
    public async Task AReader_FindsThroughACommentOfATodoTheyHold_AndNotThroughItsWorkLog()
    {
        var h = await NewAsync();
        var reader = h.HoldingTheTodo();

        // The todo is read through the filters, and so is its comment. Its work log is not.
        Assert.Equal(["LLL-1"], await h.KeysAsync("text ~ hammock", search: reader));
        Assert.Empty(await h.KeysAsync("text ~ trellis", search: reader));

        // The same words, asked by a reader who sees everything of the list, find both.
        Assert.Equal(["LLL-1"], await h.KeysAsync("text ~ trellis", search: h.OfTheWholeList()));
        Assert.Equal(["LLL-1"], await h.KeysAsync("text ~ hammock", search: h.OfTheWholeList()));

        // Plain search finds the same as the query, for the same reader.
        Assert.Equal(["LLL-1"], await h.KeysAsync("hammock", "text", reader));
        Assert.Empty(await h.KeysAsync("trellis", "text", reader));
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required SearchController Search { get; init; }

        public required DbContextOptions<HatchContext> Options { get; init; }

        public required int BoardId { get; init; }

        public required int ListId { get; init; }

        public required long TodoId { get; init; }

        /// <summary>A reader of the board who holds the todo, as a key on a route that takes the held todos does.</summary>
        public SearchController HoldingTheTodo()
        {
            var request = new RequestScope(new ScopeSeed.FixedAccessor(new DefaultHttpContext()))
            {
                Current = ScopeSeed.Only(BoardId),
                HeldTodos = new HashSet<long> { TodoId },
                HeldLists = new HashSet<int> { ListId },
            };
            return new SearchController(new HatchContext(Options, request), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));
        }

        /// <summary>A reader let into the list as a whole.</summary>
        public SearchController OfTheWholeList() =>
            new(ScopeSeed.Request(Options, ScopeSeed.Only(BoardId), [ListId]), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now));

        public async Task<SearchDto> SearchAsync(string? q, string mode, string? type = null, SearchController? search = null)
        {
            var result = await (search ?? Search).GetSearch(q, null, type, null, null, null, null, null, 50, 0, default, mode);
            return result.Value ?? throw new InvalidOperationException(Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString());
        }

        public async Task<string[]> KeysAsync(string q, string mode = "hql", SearchController? search = null) =>
            (await SearchAsync(q, mode, search: search)).Hits.Select(x => x.Card.Key).ToArray();
    }

    private static async Task<Harness> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - a words clause is matched by a search vector, which only Postgres has. " +
            "Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        await using var db = new HatchContext(options);

        var board = new EfHatchProject { Key = "AAA", Name = "A", CreatedAt = Now.AddDays(-30) };
        var list = new EfHatchProject { Key = "LLL", Name = "L", Kind = global::Hatch.Contracts.ProjectKinds.List, CreatedAt = Now.AddDays(-30) };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 20 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 90, IsTerminal = true };
        db.AddRange(board, list, todo, done);
        await db.SaveChangesAsync();

        EfHatchIssue Issue(EfHatchProject project, int number, string type, string title, int day, EfHatchStatus status) => new()
        {
            ProjectId = project.Id,
            Number = number,
            Type = type,
            Title = title,
            Description = "",
            StatusId = status.Id,
            Rank = 1024L * number,
            CreatedBy = "operator",
            CreatedAt = Now.AddDays(day),
            UpdatedAt = Now,
        };

        var plan = "the plan";
        var issues = new[]
        {
            Issue(board, 1, "task", "garage drill rack", -9, done),
            Issue(board, 2, "task", "garage drill rack", -8, todo),
            Issue(board, 3, "task", plan, -7, todo),
            Issue(board, 4, "task", plan, -6, todo),
            Issue(board, 5, "task", plan, -5, todo),
            Issue(board, 6, "task", plan, -4, todo),
            Issue(board, 7, "task", plan, -3, todo),
            Issue(board, 8, "bug", plan, -2, todo),
            Issue(board, 9, "epic", "drill only", -1, todo),
        };
        issues[0].ClosedAt = Now.AddDays(-1);
        issues[2].Description = "the drill lives in the garage";
        issues[3].Specification = "drill garage";
        issues[6].PreviousTitles = "drill garage";

        var held = Issue(list, 1, EfHatchIssue.Todo, "buy a plant", -2, todo);
        db.AddRange(issues);
        db.Add(held);
        await db.SaveChangesAsync();

        db.Comments.Add(new EfHatchComment { IssueId = issues[4].Id, Author = "bo", Kind = EfHatchComment.Note, CreatedAt = Now, Body = "the drill is in the garage" });
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = issues[5].Id, SessionId = "s1", StartedAt = Now.AddHours(-2), EndedAt = Now.AddHours(-1), DurationMs = 3_600_000,
            Title = "a pass", Summary = "put the drill in the garage", CreatedAt = Now,
        });

        // One word in each of the two places a held todo is read through differently.
        db.Comments.Add(new EfHatchComment { IssueId = held.Id, Author = "bo", Kind = EfHatchComment.Note, CreatedAt = Now, Body = "hang the hammock" });
        db.WorkLog.Add(new EfHatchWorkLogEntry
        {
            IssueId = held.Id, SessionId = "s2", StartedAt = Now.AddHours(-2), EndedAt = Now.AddHours(-1), DurationMs = 3_600_000,
            Title = "a pass", Summary = "built the trellis", CreatedAt = Now,
        });
        await db.SaveChangesAsync();

        return new Harness
        {
            Search = new SearchController(new HatchContext(options), new StubActorDirectory(), TestClaims.With(), new FakeTimeProvider(Now)),
            Options = options,
            BoardId = board.Id,
            ListId = list.Id,
            TodoId = held.Id,
        };
    }
}
