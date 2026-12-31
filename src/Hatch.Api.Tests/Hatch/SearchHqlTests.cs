using Hatch.Api.Common;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Api.Modules.Hatch.Hql;
using Hatch.Api.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <c>GET /api/search?mode=hql</c>: a query in the Hatch Query Language read
/// into one condition and run over the issues. In-memory, so nothing here asks a
/// search vector; the parser's own shapes and sentences are in
/// <c>HqlSyntaxTests</c>.
/// </summary>
/// <remarks>
/// The board these tests share, oldest first (a newer issue lists first):
/// <code>
/// AER-1 epic   inbox   - no parent
/// AER-2 story  To Do   - under AER-1
/// AER-3 task   To Do   - under AER-2
/// AER-4 task   Done    - under AER-2
/// AER-5 bug    inbox   - no parent
/// AER-6 epic   inbox   - no parent
/// OPS-1 story  inbox   - no parent
/// OPS-2 task   inbox   - under OPS-1
/// OPS-3 bug    In Progress - no parent
/// </code>
/// </remarks>
public class SearchHqlTests : SearchHqlTestBase
{
    // ---- The first example ----

    [Fact]
    public async Task TypeEpicAndProjectAer_ListsTheEpicsOfAerAndNothingElse()
    {
        var h = await NewAsync();

        Assert.Equal(["AER-6", "AER-1"], await h.KeysAsync("type = epic and project = AER"));
    }

    [Fact]
    public async Task AQuery_IsOneRouteWithTheSameCardsAsASearchWithNoWords()
    {
        var h = await NewAsync();

        var hql = await h.SearchAsync("project = AER");
        var all = await h.SearchAsync(null, mode: null, projectId: [h.AerId]);

        Assert.Equal(all.Total, hql.Total);
        Assert.Equal(all.Hits.Select(x => x.Card.Key), hql.Hits.Select(x => x.Card.Key));
        Assert.All(hql.Hits, hit => Assert.Empty(hit.Matched));
    }

    // ---- Joins ----

    [Fact]
    public async Task And_BindsTighterThanOr()
    {
        var h = await NewAsync();

        // bug, or (task in AER): the bug in OPS stays, which a reading of
        // "(bug or task) and AER" would drop.
        Assert.Equal(["AER-4", "OPS-3", "AER-5", "AER-3"], await h.KeysAsync("type = bug or type = task and project = AER"));
        Assert.Equal(["AER-4", "AER-5", "AER-3"], await h.KeysAsync("(type = bug or type = task) and project = AER"));
    }

    [Fact]
    public async Task Not_BindsTighterThanAnd()
    {
        var h = await NewAsync();

        // (not type = task) and project = OPS
        Assert.Equal(["OPS-3", "OPS-1"], await h.KeysAsync("not type = task and project = OPS"));
        Assert.Equal(["OPS-3", "OPS-1", "AER-6", "AER-5", "AER-2", "AER-1"], await h.KeysAsync("not (type = task and project = OPS) and not type = task"));
        Assert.Equal(["AER-6", "AER-5", "AER-2", "AER-1"], await h.KeysAsync("not (type = task or project = OPS)"));
        Assert.Equal(["AER-4", "AER-3", "AER-2"], await h.KeysAsync("not not under = AER-1"));
    }

    // ---- The six fields ----

    [Theory]
    [InlineData("key = AER-2", new[] { "AER-2" })]
    [InlineData("KEY = aer-2", new[] { "AER-2" })]
    [InlineData("key in (AER-1, OPS-1, 'ops-3')", new[] { "OPS-3", "OPS-1", "AER-1" })]
    [InlineData("project = ops", new[] { "OPS-3", "OPS-2", "OPS-1" })]
    [InlineData("project in (OPS, AER)", new[] { "AER-4", "OPS-3", "OPS-2", "OPS-1", "AER-6", "AER-5", "AER-3", "AER-2", "AER-1" })]
    [InlineData("type = Epic", new[] { "AER-6", "AER-1" })]
    [InlineData("type in (epic, bug)", new[] { "OPS-3", "AER-6", "AER-5", "AER-1" })]
    [InlineData("status = todo", new[] { "AER-3", "AER-2" })]
    [InlineData("status = 'To Do'", new[] { "AER-3", "AER-2" })]
    [InlineData("column = \"to do\"", new[] { "AER-3", "AER-2" })]
    [InlineData("STATUS = To-Do", new[] { "AER-3", "AER-2" })]
    [InlineData("status in (done, inprogress)", new[] { "AER-4", "OPS-3" })]
    [InlineData("parent = AER-2", new[] { "AER-4", "AER-3" })]
    [InlineData("parent in (AER-1, OPS-1)", new[] { "OPS-2", "AER-2" })]
    [InlineData("parent is empty", new[] { "OPS-3", "OPS-1", "AER-6", "AER-5", "AER-1" })]
    [InlineData("parent is not empty", new[] { "AER-4", "OPS-2", "AER-3", "AER-2" })]
    [InlineData("under = AER-1", new[] { "AER-4", "AER-3", "AER-2" })]
    [InlineData("under = AER-2", new[] { "AER-4", "AER-3" })]
    [InlineData("under = AER-3", new string[0])]
    [InlineData("under in (AER-2, OPS-1)", new[] { "AER-4", "OPS-2", "AER-3" })]
    public async Task EachField_ListsWhatItSays(string q, string[] keys)
    {
        var h = await NewAsync();

        Assert.Equal(keys, await h.KeysAsync(q));
    }

    [Theory]
    [InlineData("category = feature", new[] { "AER-3" })]
    [InlineData("CATEGORY = Bug", new[] { "AER-2" })]
    [InlineData("category in (FEATURE, bug)", new[] { "AER-3", "AER-2" })]
    [InlineData("category != none", new[] { "AER-3", "AER-2" })]
    [InlineData("category not in (none, feature)", new[] { "AER-2" })]
    [InlineData("category = bug and type = bug", new string[0])]
    [InlineData("category = none and type = bug", new[] { "OPS-3", "AER-5" })]
    public async Task Category_ReadsTheTicketsOwn(string q, string[] keys)
    {
        var h = await NewAsync();
        Value(await h.Issues.BulkEdit(new IssueBulkEditRequest(["AER-3"], Category: "feature"), default));
        Value(await h.Issues.BulkEdit(new IssueBulkEditRequest(["AER-2"], Category: "bug"), default));
        foreach (var bug in await h.Db.Issues.Where(i => i.Type == "bug").ToListAsync()) bug.Category = Categories.None;
        await h.Db.SaveChangesAsync();

        Assert.Equal(keys, await h.KeysAsync(q));
    }

    [Fact]
    public async Task ATwoColumnsOfOneSquashedName_AreBothMatched()
    {
        var h = await NewAsync();
        await h.PutInAsync("OPS-1", await h.AddColumnAsync("To-Do", 50));

        Assert.Equal(["OPS-1", "AER-3", "AER-2"], await h.KeysAsync("status = todo"));
        Assert.Equal(["OPS-1", "AER-3", "AER-2"], await h.KeysAsync("status = \"TO DO\""));
    }

    [Fact]
    public async Task ColumnsAreMatchedOnLettersAndDigitsAlone()
    {
        var h = await NewAsync();
        await h.PutInAsync("OPS-1", await h.AddColumnAsync("Stage 2 / Review", 60));

        Assert.Equal(["OPS-1"], await h.KeysAsync("status = stage2review"));
        Assert.Equal(["OPS-1"], await h.KeysAsync("status = \"stage-2: review\""));
    }

    // ---- True or false, never unknown ----

    [Theory]
    [InlineData("parent = AER-1", "parent != AER-1")]
    [InlineData("parent in (AER-1, AER-2)", "parent not in (AER-1, AER-2)")]
    [InlineData("parent is empty", "parent is not empty")]
    [InlineData("key = AER-1", "key != AER-1")]
    [InlineData("key in (AER-1, AER-2)", "key not in (AER-1, AER-2)")]
    [InlineData("project = AER", "project != AER")]
    [InlineData("project in (AER)", "project not in (AER)")]
    [InlineData("type = epic", "type != epic")]
    [InlineData("type in (epic, story)", "type not in (epic, story)")]
    [InlineData("status = todo", "status != todo")]
    [InlineData("column in (todo, done)", "column not in (todo, done)")]
    [InlineData("under = AER-1", "under != AER-1")]
    [InlineData("under in (AER-1, OPS-1)", "under not in (AER-1, OPS-1)")]
    public async Task TheNegativeOperators_ListExactlyWhatThePositiveLeavesOut(string positive, string negative)
    {
        var h = await NewAsync();

        var yes = await h.KeysAsync(positive);
        var no = await h.KeysAsync(negative);

        Assert.Empty(yes.Intersect(no));
        Assert.Equal(Everything.Order(), yes.Concat(no).Order());
    }

    [Fact]
    public async Task ParentNotEqual_ListsTheIssuesWithNoParentToo()
    {
        var h = await NewAsync();

        Assert.Equal(["OPS-3", "OPS-2", "OPS-1", "AER-6", "AER-5", "AER-2", "AER-1"], await h.KeysAsync("parent != AER-2"));
        Assert.Equal(Everything.Length - 2, (await h.SearchAsync("parent != AER-2")).Total);
    }

    [Fact]
    public async Task NotOfAClause_IsTheSameAsItsNegativeOperator()
    {
        var h = await NewAsync();

        Assert.Equal(await h.KeysAsync("parent != AER-2"), await h.KeysAsync("not parent = AER-2"));
        Assert.Equal(await h.KeysAsync("status not in (todo)"), await h.KeysAsync("not status in (todo)"));
    }

    // ---- under, and ancestorKey ----

    [Theory]
    [InlineData("AER-1")]
    [InlineData("AER-2")]
    [InlineData("AER-3")]
    [InlineData("OPS-1")]
    public async Task Under_ListsWhatAncestorKeyLists(string key)
    {
        var h = await NewAsync();

        var ancestor = Value(await h.Issues.SearchIssues(null, null, null, null, key, null, null, default)).Select(c => c.Key);

        Assert.Equal(ancestor.Order(), (await h.KeysAsync($"under = {key}")).Order());
    }

    // ---- priority ----

    private static readonly string[] Levels = ["paused", "economy", "low", "normal", "expedited", "emergency"];

    [Theory]
    [InlineData("priority = emergency", new[] { "AER-2", "AER-1" })]
    [InlineData("priority >= expedited", new[] { "AER-4", "AER-2", "AER-1" })]
    [InlineData("priority > normal", new[] { "AER-4", "AER-2", "AER-1" })]
    [InlineData("priority < normal", new[] { "OPS-2", "OPS-1", "AER-3" })]
    [InlineData("priority <= low", new[] { "OPS-2", "OPS-1", "AER-3" })]
    [InlineData("priority = normal", new[] { "OPS-3", "AER-6", "AER-5" })]
    [InlineData("priority != normal", new[] { "AER-4", "OPS-2", "OPS-1", "AER-3", "AER-2", "AER-1" })]
    [InlineData("priority in (paused, low)", new[] { "OPS-2", "OPS-1", "AER-3" })]
    [InlineData("priority not in (normal, low)", new[] { "AER-4", "AER-3", "AER-2", "AER-1" })]
    [InlineData("PRIORITY = Expedited", new[] { "AER-4" })]
    [InlineData("priority = economy", new string[0])]
    [InlineData("priority > emergency", new string[0])]
    [InlineData("priority < paused", new string[0])]
    public async Task Priority_ListsTheIssuesRunningAtTheLevelsItNames(string q, string[] keys)
    {
        var h = await NewAsync();
        await h.SetPrioritiesAsync();

        Assert.Equal(keys, await h.KeysAsync(q));
    }

    [Fact]
    public async Task Priority_IsTheLevelTheCardShows()
    {
        var h = await NewAsync();
        await h.SetPrioritiesAsync();

        var seen = new List<string>();
        foreach (var level in Levels)
        {
            var hits = (await h.SearchAsync($"priority = {level}")).Hits;
            Assert.All(hits, hit => Assert.Equal(level, hit.Card.Priority));
            seen.AddRange(hits.Select(x => x.Card.Key));
        }

        // Every issue is at one of the six, so the six lists are every issue, once.
        Assert.Equal(Everything.Order(), seen.Order());
    }

    [Theory]
    [InlineData("priority = normal", "priority != normal")]
    [InlineData("priority in (low, paused)", "priority not in (low, paused)")]
    [InlineData("priority >= expedited", "priority < expedited")]
    [InlineData("priority > low", "priority <= low")]
    public async Task Priority_TheNegativeOperators_ListExactlyWhatThePositiveLeavesOut(string positive, string negative)
    {
        var h = await NewAsync();
        await h.SetPrioritiesAsync();

        var yes = await h.KeysAsync(positive);
        var no = await h.KeysAsync(negative);

        Assert.Empty(yes.Intersect(no));
        Assert.Equal(Everything.Order(), yes.Concat(no).Order());
    }

    [Fact]
    public async Task Priority_ForAReaderScopedToOneProject_ListsNoIssueBeyondThem()
    {
        var h = await NewAsync();
        await h.SetPrioritiesAsync();
        var scoped = h.ScopedTo(h.AerId);

        var keys = await scoped.KeysAsync("priority != normal");

        Assert.Equal(["AER-4", "AER-3", "AER-2", "AER-1"], keys);
        Assert.DoesNotContain(keys, k => k.StartsWith("OPS-"));
        Assert.Equal(["AER-4", "AER-2", "AER-1"], await scoped.KeysAsync("priority >= expedited"));
    }

    // ---- The route's other parameters ----

    [Fact]
    public async Task TheOtherParameters_StillApply_ByAnd()
    {
        var h = await NewAsync();

        Assert.Equal(["AER-4", "AER-3"], await h.KeysAsync("project = AER", type: "task"));
        Assert.Equal(["AER-4", "AER-3"], await h.KeysAsync("under = AER-1", type: "task"));
        Assert.Equal(["OPS-1", "AER-2"], await h.KeysAsync("parent is empty or type = story", type: "story"));
        Assert.Equal(["AER-2"], await h.KeysAsync("type = story", projectId: [h.AerId]));
        Assert.Equal(["AER-3", "AER-2"], await h.KeysAsync("project = AER", statusId: h.ToDoId));
        Assert.Empty(await h.KeysAsync("project = OPS", statusId: h.ToDoId));
        Assert.Empty(await h.KeysAsync("project = OPS", projectId: [h.AerId]));
    }

    [Fact]
    public async Task TheDateBounds_StillApply()
    {
        var h = await NewAsync();

        // Issue n was made on Day + n days, in the order above; AER-4 was closed on October 12th.
        Assert.Equal(["AER-4", "AER-5"], await h.KeysAsync("project = AER", createdFrom: "2026-09-15", createdTo: "2026-09-16"));
        Assert.Equal(["AER-4"], await h.KeysAsync("project = AER", closedFrom: "2026-10-12", closedTo: "2026-10-12"));
        Assert.Equal(["AER-4"], await h.KeysAsync("under = AER-1", closedFrom: "2026-10-01"));
    }

    [Fact]
    public async Task TheTotalCountsEveryMatch_AndThePageIsALimitAndAnOffset()
    {
        var h = await NewAsync();

        var page = await h.SearchAsync("project = AER", limit: 2, offset: 1);

        Assert.Equal(6, page.Total);
        Assert.Equal(["AER-6", "AER-5"], page.Hits.Select(x => x.Card.Key));

        var past = await h.SearchAsync("project = AER", limit: 2, offset: 6);
        Assert.Equal(6, past.Total);
        Assert.Empty(past.Hits);
    }

    [Fact]
    public async Task AnOpenAndAClosedIssue_AreOrderedAsASearchWithNoWordsOrdersThem()
    {
        var h = await NewAsync();

        // AER-4 closed on October 12th, after every other issue was made.
        Assert.Equal("AER-4", (await h.KeysAsync("project = AER")).First());
        Assert.Equal((await h.KeysAsync(null, mode: null, projectId: [h.AerId])), await h.KeysAsync("project = AER"));
    }

    [Fact]
    public async Task ABlankQuery_IsTheWholeList()
    {
        var h = await NewAsync();

        Assert.Equal(9, (await h.SearchAsync("")).Total);
        Assert.Equal(9, (await h.SearchAsync("   ")).Total);
        Assert.Equal(9, (await h.SearchAsync(null)).Total);
    }
}
