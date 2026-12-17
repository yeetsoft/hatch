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
public class SearchHqlTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 7, 3, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset Day = new(2026, 9, 12, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Everything = ["AER-1", "AER-2", "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3"];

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

    // ---- Modes ----

    [Fact]
    public async Task TextMode_AndNoMode_AnswerAsTheyDid()
    {
        var h = await NewAsync();

        var none = await h.SearchAsync(null, mode: null);
        var text = await h.SearchAsync(null, mode: "text");
        var blank = await h.SearchAsync(null, mode: "");

        Assert.Equal(none.Hits.Select(x => x.Card.Key), text.Hits.Select(x => x.Card.Key));
        Assert.Equal(none.Hits.Select(x => x.Card.Key), blank.Hits.Select(x => x.Card.Key));
        Assert.Equal(9, text.Total);
    }

    [Fact]
    public async Task TextMode_DoesNotReadAQueryAsOne()
    {
        var h = await NewAsync();

        // No words in it once the punctuation is gone: "type epic" would be words, but no search vector is asked of
        // an empty query, so the whole list comes back - what it did before HQL.
        Assert.Equal(9, (await h.SearchAsync("= = =", mode: "text")).Total);
        Assert.Equal(9, (await h.SearchAsync("= = =", mode: null)).Total);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("hql2")]
    [InlineData("query")]
    public async Task AnyOtherMode_Is400(string mode)
    {
        var h = await NewAsync();

        Assert.Equal($"a mode is auto, text or hql - not \"{mode}\"", await h.RefusalAsync("type = epic", mode));
    }

    [Fact]
    public async Task AModeIsReadInAnyCase()
    {
        var h = await NewAsync();

        Assert.Equal(2, (await h.SearchAsync("type = epic", mode: "HQL")).Total);
        Assert.Equal(9, (await h.SearchAsync(null, mode: "TEXT")).Total);
    }

    // ---- Auto ----

    [Fact]
    public async Task NoMode_ReadsAQueryOfFieldsAsAQuery()
    {
        var h = await NewAsync();

        var result = await h.SearchAsync("type = epic", mode: null);

        Assert.Equal(["AER-6", "AER-1"], result.Hits.Select(x => x.Card.Key));
        Assert.Equal("hql", result.ReadAs);
        Assert.Null(result.HqlHint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("auto")]
    [InlineData("AUTO")]
    [InlineData("Auto")]
    public async Task Auto_IsTheDefault_InAnyCase(string? mode)
    {
        var h = await NewAsync();

        var result = await h.SearchAsync("TYPE = Epic AND project = aer", mode: mode);

        Assert.Equal(["AER-6", "AER-1"], result.Hits.Select(x => x.Card.Key));
        Assert.Equal("hql", result.ReadAs);
    }

    [Theory]
    [InlineData("type = epik", "column 8: an issue is one of ambition, epic, reflection, brainstorm, story, task, bug - not \"epik\"")]
    [InlineData("status = nowhere", "column 10: there is no column \"nowhere\" - the columns are inbox, To Do, In Progress, Done")]
    [InlineData("type < epic", "column 6: type does not take < - it takes =, !=, in, not in")]
    public async Task NoMode_RefusesAQueryOfFieldsWithABadValueOrOperator_AsHqlModeDoes(string q, string sentence)
    {
        var h = await NewAsync();

        Assert.Equal(sentence, await h.RefusalAsync(q, mode: null));
        Assert.Equal(sentence, await h.RefusalAsync(q, mode: "hql"));
    }

    [Fact]
    public async Task TheHintForAnUnknownField_IsTheSentenceHqlModeRefusesWith()
    {
        var h = await NewAsync();

        // No words match "typ" and "epic" in this in-memory board, and no search vector is asked here:
        // the route is shown to have left the HQL branch, which a refusal would not.
        var decided = HqlAuto.Decide("typ = epic");

        Assert.Null(decided.Tree);
        Assert.Equal(await h.RefusalAsync("typ = epic", mode: "hql"), decided.Hint);
    }

    [Fact]
    public async Task HqlMode_AndTextMode_SetReadAs_AndNoHint()
    {
        var h = await NewAsync();

        var hql = await h.SearchAsync("type = epic", mode: "hql");
        Assert.Equal("hql", hql.ReadAs);
        Assert.Null(hql.HqlHint);

        var text = await h.SearchAsync("= = =", mode: "text");
        Assert.Equal("text", text.ReadAs);
        Assert.Null(text.HqlHint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("auto")]
    [InlineData("hql")]
    [InlineData("text")]
    public async Task ABlankQuery_IsReadAsNeither_WhateverTheMode(string? mode)
    {
        var h = await NewAsync();

        foreach (var q in new[] { null, "", "   " })
        {
            var result = await h.SearchAsync(q, mode: mode);

            Assert.Null(result.ReadAs);
            Assert.Null(result.HqlHint);
            Assert.Equal(9, result.Total);
        }
    }

    // ---- What is refused ----

    [Theory]
    [InlineData("type =", "column 7: a value is missing after =")]
    [InlineData("drill garage", "column 7: an operator is missing after drill - use one of =, !=, <, <=, >, >=, ~, !~, in, not in, is empty, is not empty")]
    [InlineData("type = \"epic", "column 8: the \" opened here is never closed")]
    [InlineData("(type = epic", "column 13: a bracket is opened and never closed")]
    [InlineData("type = epic)", "column 12: this closing bracket has no opening bracket")]
    [InlineData("type in ()", "column 10: a list needs at least one value")]
    [InlineData("colour = red", "column 1: colour is not a field - the fields are key, project, type, status, column, parent, under, assignee, question, contribution, created, updated, closed, ready, due, text, title, creator, priority")]
    [InlineData("type = epik", "column 8: an issue is one of ambition, epic, reflection, brainstorm, story, task, bug - not \"epik\"")]
    [InlineData("type = todo", "column 8: an issue is one of ambition, epic, reflection, brainstorm, story, task, bug - not \"todo\"")]
    [InlineData("type in (epic, todo)", "column 16: an issue is one of ambition, epic, reflection, brainstorm, story, task, bug - not \"todo\"")]
    [InlineData("status = nowhere", "column 10: there is no column \"nowhere\" - the columns are inbox, To Do, In Progress, Done")]
    [InlineData("project = ZZZ", "column 11: there is no project ZZZ")]
    [InlineData("key = ZZZ-1", "column 7: there is no ZZZ-1")]
    [InlineData("parent = ZZZ-1", "column 10: there is no ZZZ-1")]
    [InlineData("under = ZZZ-1", "column 9: there is no ZZZ-1")]
    [InlineData("key = AER-99", "column 7: there is no AER-99")]
    [InlineData("key = nonsense", "column 7: there is no nonsense")]
    [InlineData("type < epic", "column 6: type does not take < - it takes =, !=, in, not in")]
    [InlineData("type is empty", "column 6: type does not take is empty - it takes =, !=, in, not in")]
    [InlineData("status ~ done", "column 8: status does not take ~ - it takes =, !=, in, not in")]
    [InlineData("project >= AER", "column 9: project does not take >= - it takes =, !=, in, not in")]
    [InlineData("key !~ AER", "column 5: key does not take !~ - it takes =, !=, in, not in")]
    [InlineData("under is not empty", "column 7: under does not take is not empty - it takes =, !=, in, not in")]
    [InlineData("parent < AER-1", "column 8: parent does not take < - it takes =, !=, in, not in, is empty, is not empty")]
    [InlineData("contribution = x", "column 14: contribution does not take = - it takes is empty, is not empty")]
    [InlineData("contribution ~ x", "column 14: contribution does not take ~ - it takes is empty, is not empty")]
    [InlineData("contribution in (x)", "column 14: contribution does not take in - it takes is empty, is not empty")]
    [InlineData("question = x", "column 10: question does not take = - it takes is empty, is not empty")]
    [InlineData("question ~ x", "column 10: question does not take ~ - it takes is empty, is not empty")]
    [InlineData("question in (x)", "column 10: question does not take in - it takes is empty, is not empty")]
    [InlineData("text = x", "column 6: text does not take = - it takes ~, !~")]
    [InlineData("title in (a)", "column 7: title does not take in - it takes ~, !~")]
    [InlineData("text ~ \"!!\"", "column 8: words need a letter or a digit - \"!!\" has none")]
    [InlineData("priority = urgent", "column 12: a priority is one of paused, economy, low, normal, expedited, emergency - not \"urgent\"")]
    [InlineData("priority = inherit", "column 12: inherit is a setting, not a level - an issue runs at one of paused, economy, low, normal, expedited, emergency")]
    [InlineData("priority in (low, inherit)", "column 19: inherit is a setting, not a level - an issue runs at one of paused, economy, low, normal, expedited, emergency")]
    [InlineData("priority is empty", "column 10: priority does not take is empty - it takes =, !=, <, <=, >, >=, in, not in")]
    [InlineData("priority is not empty", "column 10: priority does not take is not empty - it takes =, !=, <, <=, >, >=, in, not in")]
    [InlineData("priority ~ low", "column 10: priority does not take ~ - it takes =, !=, <, <=, >, >=, in, not in")]
    [InlineData("type = epic and status = nowhere", "column 26: there is no column \"nowhere\" - the columns are inbox, To Do, In Progress, Done")]
    [InlineData("type = epic or colour = red", "column 16: colour is not a field - the fields are key, project, type, status, column, parent, under, assignee, question, contribution, created, updated, closed, ready, due, text, title, creator, priority")]
    public async Task AQueryThatCannotBeRead_Is400WithOneSentenceNamingTheColumn(string q, string sentence)
    {
        var h = await NewAsync();

        Assert.Equal(sentence, await h.RefusalAsync(q));
    }

    // ---- The words a query ranks by ----

    [Theory]
    [InlineData("text ~ a or title ~ b", "(a:*) | (b:*)")]
    [InlineData("text ~ a or title ~ a", "a:*")]
    [InlineData("text ~ a", "a:*")]
    [InlineData("text ~ \"drill garage\"", "drill:* & garage:*")]
    [InlineData("text ~ a and not title ~ b", "a:*")]
    [InlineData("(text ~ a or title ~ b) and type = bug", "(a:*) | (b:*)")]
    [InlineData("type = bug", null)]
    [InlineData("not text ~ a", null)]
    [InlineData("text !~ a", null)]
    [InlineData("not (title ~ a)", null)]
    [InlineData("not (text ~ a or title ~ b)", null)]
    public async Task TheWordsOfAQuery_AreThoseOfTheTildeClausesNothingNegates(string q, string? words)
    {
        var h = await NewAsync();

        var parsed = HqlSyntax.Parse(q);
        Assert.Null(parsed.Refusal);

        var read = await HqlCheck.RunAsync(h.Db, TimeProvider.System, h.Actors, parsed, () => throw new InvalidOperationException("no priority clause here"), default);

        Assert.Null(read.Refusal);
        Assert.Equal(words, read.Words);
    }

    [Fact]
    public async Task ATypeThatIsRefused_IsRefusedAsTheTypeParameterIs()
    {
        var h = await NewAsync();

        var parameter = Assert.IsType<BadRequestObjectResult>(
            (await h.Search.GetSearch(null, null, "todo", null, null, null, null, null, 50, 0, default, null)).Result).Value!.ToString();
        var query = await h.RefusalAsync("type = todo");

        Assert.Equal(parameter, query["column 8: ".Length..]);
    }

    [Fact]
    public async Task AKeyThatIsRefused_IsRefusedAsParentKeyIs()
    {
        var h = await NewAsync();

        var parameter = Assert.IsType<BadRequestObjectResult>(
            (await h.Issues.SearchIssues(null, null, null, "ZZZ-1", null, null, null, default)).Result).Value!.ToString();
        var query = await h.RefusalAsync("parent = ZZZ-1");

        Assert.Equal(parameter, query["column 10: ".Length..]);
    }

    [Fact]
    public async Task AKeywordInQuotes_IsAValueAndNotAKeyword()
    {
        var h = await NewAsync();

        Assert.Equal("column 10: there is no column \"in\" - the columns are inbox, To Do, In Progress, Done", await h.RefusalAsync("status = \"in\""));
        Assert.StartsWith("column 10: in is a keyword", await h.RefusalAsync("status = in"));
    }

    [Fact]
    public async Task TheLimits_AreRefusedAndNameThemselves()
    {
        var h = await NewAsync();

        var long_ = "key = " + new string('A', 1000);
        Assert.Equal("column 1001: a query is at most 1000 characters - this one has 1006", await h.RefusalAsync(long_));

        var clauses = string.Join(" or ", Enumerable.Repeat("type = epic", 51));
        Assert.Equal("column 751: a query has at most 50 clauses", await h.RefusalAsync(clauses));
        Assert.Equal(2, (await h.SearchAsync(string.Join(" or ", Enumerable.Repeat("type = epic", 50)))).Total);

        var values = string.Join(", ", Enumerable.Repeat("epic", 101));
        Assert.StartsWith("column ", await h.RefusalAsync($"type in ({values})"));
        Assert.EndsWith("a list holds at most 100 values", await h.RefusalAsync($"type in ({values})"));
    }

    [Fact]
    public async Task DeeplyNestedBrackets_AreRefusedNotThrown()
    {
        var h = await NewAsync();

        var q = new string('(', 400) + "type = epic" + new string(')', 400);

        Assert.Equal("column 33: a query nests brackets and nots at most 32 deep", await h.RefusalAsync(q));
    }

    [Fact]
    public async Task ARefusedQuery_ListsNothingAndChangesNothing()
    {
        var h = await NewAsync();
        var before = await h.Db.Issues.CountAsync();

        await h.RefusalAsync("type = epik");

        Assert.Equal(before, await h.Db.Issues.CountAsync());
    }

    // ---- The reader's scope ----

    [Fact]
    public async Task AReaderScopedToOneProject_FindsNothingTheyCouldNotFindBefore()
    {
        var h = await NewAsync();
        var scoped = h.ScopedTo(h.AerId);

        Assert.Equal(["AER-4", "AER-6", "AER-5", "AER-3", "AER-2", "AER-1"], await scoped.KeysAsync("project = AER"));
        Assert.Empty(await scoped.KeysAsync("project != AER"));
        Assert.Equal(["AER-4", "AER-6", "AER-5", "AER-3", "AER-2", "AER-1"], await scoped.KeysAsync("type not in (ambition)"));
        Assert.Equal(["AER-4", "AER-3", "AER-2"], await scoped.KeysAsync("under = AER-1"));
        Assert.Equal(["AER-6", "AER-5", "AER-1"], await scoped.KeysAsync("type in (epic, bug)"));
        Assert.DoesNotContain(await scoped.KeysAsync("type in (epic, bug, story, task)"), k => k.StartsWith("OPS-"));
    }

    [Theory]
    [InlineData("project = OPS", "project = ZZZ", "there is no project OPS", "there is no project ZZZ")]
    [InlineData("key = OPS-1", "key = ZZZ-1", "there is no OPS-1", "there is no ZZZ-1")]
    [InlineData("parent = OPS-1", "parent = ZZZ-1", "there is no OPS-1", "there is no ZZZ-1")]
    [InlineData("under = OPS-1", "under = ZZZ-1", "there is no OPS-1", "there is no ZZZ-1")]
    [InlineData("key in (AER-1, OPS-1)", "key in (AER-1, ZZZ-1)", "there is no OPS-1", "there is no ZZZ-1")]
    public async Task AProjectOrAnIssueBeyondTheReader_GetsTheSentenceAMissingOneGets(
        string beyond, string absent, string beyondSentence, string absentSentence)
    {
        var h = await NewAsync();
        var scoped = h.ScopedTo(h.AerId);

        var seen = await scoped.RefusalAsync(beyond);
        var missing = await scoped.RefusalAsync(absent);

        Assert.EndsWith(beyondSentence, seen);
        Assert.EndsWith(absentSentence, missing);

        // The same sentence in the same shape: nothing in the answer tells the two apart.
        Assert.Equal(seen.Replace("OPS", "ZZZ"), missing);

        // And a reader who is not scoped sees the project and the issue.
        Assert.NotNull(await h.TryAsync(beyond));
    }

    [Fact]
    public async Task AColumn_IsNotScopedByProject()
    {
        var h = await NewAsync();
        var scoped = h.ScopedTo(h.AerId);

        Assert.Equal(["AER-3", "AER-2"], await scoped.KeysAsync("status = todo"));
    }

    // ---- Order by ----

    [Fact]
    public async Task OrderByKey_SortsByProjectKeyThenNumber()
    {
        var h = await NewAsync();

        // Perturbed so key order and created order diverge: AER-6 is now the oldest.
        await h.StampAsync("AER-6", Day.AddDays(-1));

        Assert.Equal(Everything, await h.KeysAsync("order by key asc"));
        Assert.Equal(Everything.Reverse().ToArray(), await h.KeysAsync("order by key desc"));
    }

    [Fact]
    public async Task OrderByCreated_SortsOldestOrNewestFirst()
    {
        var h = await NewAsync();

        Assert.Equal(Everything, await h.KeysAsync("order by created asc"));
        Assert.Equal(Everything.Reverse().ToArray(), await h.KeysAsync("order by created desc"));
    }

    [Fact]
    public async Task OrderByStatus_GroupsByColumnLeftToRight_TiesNewestFirst()
    {
        var h = await NewAsync();

        Assert.Equal(["OPS-2", "OPS-1", "AER-6", "AER-5", "AER-1", "AER-3", "AER-2", "OPS-3", "AER-4"], await h.KeysAsync("order by status asc"));
        Assert.Equal(["AER-4", "OPS-3", "AER-3", "AER-2", "OPS-2", "OPS-1", "AER-6", "AER-5", "AER-1"], await h.KeysAsync("order by status desc"));
        Assert.Equal(await h.KeysAsync("order by status asc"), await h.KeysAsync("order by status"));
    }

    [Fact]
    public async Task Column_IsTheSameSortFieldAsStatus()
    {
        var h = await NewAsync();

        Assert.Equal(await h.KeysAsync("order by status asc"), await h.KeysAsync("order by column asc"));
        Assert.Equal(await h.KeysAsync("order by status desc"), await h.KeysAsync("order by column desc"));
    }

    [Fact]
    public async Task AColumnAddedBetweenTwoOthers_SortsBetweenThem()
    {
        var h = await NewAsync();
        var stage2 = await h.AddColumnAsync("Stage 2", 25);
        await h.PutInAsync("OPS-1", stage2);

        var asc = await h.KeysAsync("order by status asc");

        Assert.True(Array.IndexOf(asc, "AER-2") < Array.IndexOf(asc, "OPS-1"));
        Assert.True(Array.IndexOf(asc, "OPS-1") < Array.IndexOf(asc, "OPS-3"));
    }

    [Fact]
    public async Task OrderByClosed_SortsByWhenClosed_EmptyLastBothWays()
    {
        var h = await NewAsync();
        await h.StampAsync("OPS-3", Day.AddDays(8), Day.AddDays(20));

        var asc = await h.KeysAsync("order by closed asc");
        var desc = await h.KeysAsync("order by closed desc");

        Assert.Equal(["OPS-3", "AER-4"], asc[..2]);
        Assert.Equal(["AER-4", "OPS-3"], desc[..2]);
        Assert.Equal(asc[2..], desc[2..]);
    }

    [Fact]
    public async Task OrderByReady_SortsByReadyDate_EmptyLastBothWays()
    {
        var h = await NewAsync();
        await h.SetDatesAsync("AER-2", readyAt: Day.AddDays(1));
        await h.SetDatesAsync("AER-5", readyAt: Day.AddDays(2));

        var asc = await h.KeysAsync("order by ready asc");
        var desc = await h.KeysAsync("order by ready desc");

        Assert.Equal(["AER-2", "AER-5"], asc[..2]);
        Assert.Equal(["AER-5", "AER-2"], desc[..2]);
        Assert.Equal(asc[2..], desc[2..]);
    }

    [Fact]
    public async Task OrderByDueAlone_ListsEveryIssue_SoonestDueFirst()
    {
        var h = await NewAsync();
        await h.SetDatesAsync("AER-5", dueAt: Day.AddDays(1));
        await h.SetDatesAsync("OPS-1", dueAt: Day.AddDays(-1));

        var asc = await h.KeysAsync("order by due");

        Assert.Equal(9, asc.Length);
        Assert.Equal(["OPS-1", "AER-5"], asc[..2]);
        Assert.Equal(["AER-5", "OPS-1"], (await h.KeysAsync("order by due desc"))[..2]);
    }

    [Fact]
    public async Task TiesBreakByNewestMadeThenById_RegardlessOfDirection()
    {
        var h = await NewAsync();

        // Every issue's UpdatedAt is the same instant, so the tie-break alone decides the order.
        var asc = await h.KeysAsync("order by updated asc");
        var desc = await h.KeysAsync("order by updated desc");

        Assert.Equal(Everything.Reverse().ToArray(), asc);
        Assert.Equal(asc, desc);
    }

    [Fact]
    public async Task TypeBugOrderByCreatedAsc_ListsBugsOldestFirst()
    {
        var h = await NewAsync();

        Assert.Equal(["AER-5", "OPS-3"], await h.KeysAsync("type = bug order by created asc"));
    }

    [Fact]
    public async Task LimitOffsetAndTotal_ApplyToAnOrderedQuery()
    {
        var h = await NewAsync();

        var page = await h.SearchAsync("order by key asc", limit: 2, offset: 2);

        Assert.Equal(9, page.Total);
        Assert.Equal(["AER-3", "AER-4"], page.Hits.Select(x => x.Card.Key));
    }

    [Fact]
    public async Task AnUnknownSortField_IsRefused_NamingTheSevenFields()
    {
        var h = await NewAsync();

        Assert.Equal(
            "column 10: colour is not a field that sorts - the fields that sort are key, created, updated, closed, ready, due and status (or column)",
            await h.RefusalAsync("order by colour"));
    }

    // ---- People ----

    [Theory]
    [InlineData("assignee = ada", "Ada")]
    [InlineData("ASSIGNEE = ADA", "Ada")]
    [InlineData("assignee = \"Ada\"", "Ada")]
    [InlineData("assignee = 'ada'", "Ada")]
    [InlineData("assignee = cron", "Cron")]
    [InlineData("assignee in (ada)", "Ada")]
    public async Task Assignee_ListsTheIssuesWhoseCardNamesThem(string q, string name)
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("AER-3", h.Ada);
        await h.GiveAsync("OPS-1", h.Bram);
        await h.GiveAsync("AER-5", h.Cron);

        var hits = (await h.SearchAsync(q)).Hits;

        Assert.NotEmpty(hits);
        Assert.All(hits, hit => Assert.Equal(name, hit.Card.Assignee?.Name));
        Assert.Equal(name == "Ada" ? 2 : 1, hits.Count);
    }

    [Fact]
    public async Task AssigneeIn_ListsEveryoneNamed_PeopleAndKeysAlike()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("OPS-1", h.Bram);
        await h.GiveAsync("AER-5", h.Cron);

        var hits = (await h.SearchAsync("assignee in (ada, Cron)")).Hits;

        Assert.Equal(["AER-5", "AER-1"], hits.Select(x => x.Card.Key));
        Assert.All(hits, hit => Assert.Contains(hit.Card.Assignee!.Name, new[] { "Ada", "Cron" }));
    }

    [Theory]
    [InlineData("assignee = ada", "assignee != ada")]
    [InlineData("assignee in (ada, cron)", "assignee not in (ada, cron)")]
    [InlineData("assignee is empty", "assignee is not empty")]
    [InlineData("creator = bram", "creator != bram")]
    [InlineData("creator in (bram, ada)", "creator not in (bram, ada)")]
    public async Task ThePeopleFields_NegativeOperatorsListExactlyWhatThePositiveLeavesOut(string positive, string negative)
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("AER-2", h.Cron);
        await h.GiveAsync("OPS-1", h.Bram);
        await h.GiveAsync("AER-4", new Actor(ActorKind.Person, Guid.NewGuid(), "Gone"));
        await h.FiledAsync("AER-2", "Bram");
        await h.FiledAsync("AER-3", "bram");
        await h.FiledAsync("OPS-2", "Ada");

        var yes = await h.KeysAsync(positive);
        var no = await h.KeysAsync(negative);

        Assert.NotEmpty(yes);
        Assert.Empty(yes.Intersect(no));
        Assert.Equal(Everything.Order(), yes.Concat(no).Order());
    }

    [Fact]
    public async Task AssigneeNotEqual_ListsTheUnassignedToo()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("OPS-1", h.Bram);

        var keys = await h.KeysAsync("assignee != ada");

        Assert.Equal(8, keys.Length);
        Assert.DoesNotContain("AER-1", keys);
        Assert.Contains("OPS-1", keys);
        Assert.Contains("AER-6", keys);
    }

    [Fact]
    public async Task AssigneeIsEmpty_IsWhatTheCardShowsNobodyFor()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("AER-2", new Actor(ActorKind.Person, Guid.NewGuid(), "Gone"));   // a person who has been deleted
        await h.GiveAsync("AER-3", new Actor(ActorKind.Key, Guid.NewGuid(), "Revoked"));   // a key that has been revoked
        await h.GiveAsync("AER-5", h.Cron);

        var empty = await h.SearchAsync("assignee is empty");
        var held = await h.SearchAsync("assignee is not empty");

        Assert.All(empty.Hits, hit => Assert.Null(hit.Card.Assignee));
        Assert.All(held.Hits, hit => Assert.NotNull(hit.Card.Assignee));
        Assert.Equal(["AER-1", "AER-5"], held.Hits.Select(x => x.Card.Key).Order());
        Assert.Equal(7, empty.Total);
        Assert.Contains("AER-2", empty.Hits.Select(x => x.Card.Key));
        Assert.Contains("AER-3", empty.Hits.Select(x => x.Card.Key));
        Assert.Contains("AER-4", empty.Hits.Select(x => x.Card.Key));
    }

    [Fact]
    public async Task AKeyOnAnIssueThatNamesAPerson_IsNotTheAssignee()
    {
        var h = await NewAsync();
        // The card reads the person first: a dead person is nobody, even with a live key beside them.
        await h.GiveAsync("AER-1", new Actor(ActorKind.Person, Guid.NewGuid(), "Gone"), h.Cron);

        Assert.Null((await h.SearchAsync("key = AER-1")).Hits.Single().Card.Assignee);
        Assert.Contains("AER-1", await h.KeysAsync("assignee is empty"));
        Assert.DoesNotContain("AER-1", await h.KeysAsync("assignee = cron"));
    }

    [Fact]
    public async Task APersonAndAKeyOfOneName_AreBothMeant()
    {
        var h = await NewAsync();
        var person = h.Actors.AddPerson("Dual");
        var key = h.Actors.AddKey("DUAL");
        await h.GiveAsync("AER-1", person);
        await h.GiveAsync("AER-5", key);

        var hits = (await h.SearchAsync("assignee = dual")).Hits;

        Assert.Equal(["AER-5", "AER-1"], hits.Select(x => x.Card.Key));
        Assert.Equal(["key", "person"], hits.Select(x => x.Card.Assignee!.Kind).Order());
    }

    [Theory]
    [InlineData("assignee = nobody", "column 12: nobody is called \"nobody\"")]
    [InlineData("assignee in (ada, \"Zed Zed\")", "column 19: nobody is called \"Zed Zed\"")]
    [InlineData("type = epic and assignee = zed", "column 28: nobody is called \"zed\"")]
    [InlineData("assignee < ada", "column 10: assignee does not take < - it takes =, !=, in, not in, is empty, is not empty")]
    [InlineData("assignee ~ ada", "column 10: assignee does not take ~ - it takes =, !=, in, not in, is empty, is not empty")]
    [InlineData("creator is empty", "column 9: creator does not take is empty - it takes =, !=, in, not in")]
    [InlineData("creator is not empty", "column 9: creator does not take is not empty - it takes =, !=, in, not in")]
    [InlineData("creator < ada", "column 9: creator does not take < - it takes =, !=, in, not in")]
    [InlineData("assignee = me", "column 12: there is nobody to be me")]
    [InlineData("creator = me", "column 11: there is nobody to be me")]
    public async Task APeopleQueryThatCannotBeRead_Is400WithOneSentenceNamingTheColumn(string q, string sentence)
    {
        var h = await NewAsync();

        Assert.Equal(sentence, await h.RefusalAsync(q));
    }

    [Fact]
    public async Task Me_IsTheCaller_AndOnlyWhileLive()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("AER-2", h.Bram);

        h.Actors.Me = h.Ada;
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee = me"));
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee = ME"));
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee = \"me\""));
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee in (me, ada)"));
        Assert.Equal(8, (await h.SearchAsync("assignee != me")).Total);
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee = me and type = epic"));

        // Signed in as somebody the directory has since lost: nobody to be.
        h.Actors.Me = new Actor(ActorKind.Person, Guid.NewGuid(), "Gone");
        Assert.Equal("column 12: there is nobody to be me", await h.RefusalAsync("assignee = me"));

        h.Actors.Me = null;
        Assert.Equal("column 12: there is nobody to be me", await h.RefusalAsync("assignee = me"));

        // A key is itself: the caller is the key, not its owner.
        h.Actors.Me = h.Cron;
        await h.GiveAsync("AER-6", h.Cron);
        Assert.Equal(["AER-6"], await h.KeysAsync("assignee = me"));
    }

    [Fact]
    public async Task Creator_ComparesTheNameTheIssueWasFiledUnder_InAnyCase()
    {
        var h = await NewAsync();
        await h.FiledAsync("AER-1", "Bram");
        await h.FiledAsync("AER-2", "BRAM");
        await h.FiledAsync("OPS-1", "Ada");

        Assert.Equal(["AER-2", "AER-1"], await h.KeysAsync("creator = bram"));
        Assert.Equal(["AER-2", "AER-1"], await h.KeysAsync("CREATOR = \"Bram\""));
        Assert.Equal(["OPS-1", "AER-2", "AER-1"], await h.KeysAsync("creator in (BRAM, ada)"));
        Assert.Equal(7, (await h.SearchAsync("creator != bram")).Total);
        Assert.DoesNotContain("AER-1", await h.KeysAsync("creator not in (bram)"));
    }

    [Fact]
    public async Task ACreatorThatFiledNothing_ListsNothingAndIsNotRefused()
    {
        var h = await NewAsync();

        Assert.Empty(await h.KeysAsync("creator = long-gone"));
        Assert.Equal(9, (await h.SearchAsync("creator != long-gone")).Total);
    }

    [Fact]
    public async Task CreatorMe_ComparesTheCallersName()
    {
        var h = await NewAsync();
        await h.FiledAsync("AER-1", "ada");
        await h.FiledAsync("AER-2", "Bram");

        h.Actors.Me = h.Ada;
        Assert.Equal(["AER-1"], await h.KeysAsync("creator = me"));
        Assert.Equal(8, (await h.SearchAsync("creator != me")).Total);

        // The caller's name, as filed, need not be a live actor.
        h.Actors.Me = new Actor(ActorKind.Person, Guid.NewGuid(), "BRAM");
        Assert.Equal(["AER-2"], await h.KeysAsync("creator = me"));
    }

    [Fact]
    public async Task EachPeopleField_WorksAlone_AndWithTheOthers()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Ada);
        await h.GiveAsync("AER-2", h.Ada);
        await h.FiledAsync("AER-2", "Bram");
        h.Actors.Me = h.Ada;

        Assert.Equal(["AER-2", "AER-1"], await h.KeysAsync("assignee = me"));
        Assert.Equal(["AER-2"], await h.KeysAsync("assignee = me and creator = bram"));
        Assert.Equal(["AER-2"], await h.KeysAsync("assignee = me and status = todo"));
        Assert.Equal(["AER-1"], await h.KeysAsync("assignee = ada and not creator = bram"));
    }

    [Fact]
    public async Task TheDirectory_IsReadOnceHoweverManyClausesNamePeople()
    {
        var h = await NewAsync();
        h.Actors.Me = h.Ada;

        // What the cards ask of the directory on their own, with no clause naming anybody.
        h.Actors.Reads = 0;
        await h.SearchAsync("type = epic");
        var cards = h.Actors.Reads;

        h.Actors.Reads = 0;
        h.Actors.MeReads = 0;
        await h.SearchAsync("assignee = ada or assignee in (bram, cron) or assignee = me or assignee is empty or creator = me");

        Assert.Equal(cards + 1, h.Actors.Reads);
        Assert.Equal(1, h.Actors.MeReads);
    }

    [Fact]
    public async Task ATodoHeldByAKeyThatNoLongerReachesItsList_ReadsAsNobody()
    {
        var h = await NewAsync();
        await h.GiveAsync("AER-1", h.Cron);

        var reached = await h.TodoAsync("LST", h.Cron, reaches: true);
        var unreached = await h.TodoAsync("LS2", h.Cron, reaches: false);
        var byPerson = await h.TodoAsync("LS3", h.Ada, reaches: false);

        h = h.HoldingLists("LST", "LS2", "LS3");

        var cards = (await h.SearchAsync("project in (LST, LS2, LS3)")).Hits.ToDictionary(x => x.Card.Key, x => x.Card.Assignee?.Name);
        Assert.Equal("Cron", cards[reached]);
        Assert.Null(cards[unreached]);
        Assert.Equal("Ada", cards[byPerson]);

        var cron = await h.KeysAsync("assignee = cron");
        Assert.Contains(reached, cron);
        Assert.Contains("AER-1", cron);
        Assert.DoesNotContain(unreached, cron);

        Assert.Contains(unreached, await h.KeysAsync("assignee is empty"));
        Assert.DoesNotContain(reached, await h.KeysAsync("assignee is empty"));
        Assert.DoesNotContain(byPerson, await h.KeysAsync("assignee is empty"));
        Assert.Contains(unreached, await h.KeysAsync("assignee != cron"));
        Assert.Equal([byPerson], await h.KeysAsync("assignee = ada and project = LS3"));
        Assert.Equal(Everything.Length + 3, (await h.KeysAsync("assignee = cron")).Length + (await h.KeysAsync("assignee != cron")).Length);
    }

    [Fact]
    public async Task TwoKeysNamedTogether_EachKeepsToItsOwnLists()
    {
        var h = await NewAsync();
        var other = h.Actors.AddKey("Sweep", owner: h.Ada.Id);

        var cronsTodo = await h.TodoAsync("LST", h.Cron, reaches: true);
        var sweepsTodo = await h.TodoAsync("LS2", other, reaches: true);
        // Sweep holds a todo in Cron's list but does not reach it.
        var strayed = await h.TodoAsync("LS3", other, reaches: false);
        await h.ReachAsync("LS3", h.Cron);

        h = h.HoldingLists("LST", "LS2", "LS3");
        var keys = await h.KeysAsync("assignee in (cron, sweep)");

        Assert.Contains(cronsTodo, keys);
        Assert.Contains(sweepsTodo, keys);
        Assert.DoesNotContain(strayed, keys);
    }

    // ---- The five dates ----

    private static readonly DateTimeOffset LastTick = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero).AddTicks(-1);

    private static string[] Except(params string[] keys) => Everything.Except(keys).Order().ToArray();

    private static string[] Only(params string[] keys) => keys.Order().ToArray();

    private static async Task<string[]> SortedAsync(Harness h, string q) => (await h.KeysAsync(q)).Order().ToArray();

    [Fact]
    public async Task ADay_IsItsWholeSpanInUtc_ForEachOfTheSixComparisons()
    {
        var h = await NewAsync();
        var first = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        // The 1st's first and last tick, the last tick of the 30th, and the 2nd's first.
        await h.StampAsync("AER-4", first);
        await h.StampAsync("AER-1", LastTick);
        await h.StampAsync("AER-3", first.AddTicks(-1));
        await h.StampAsync("AER-2", first.AddDays(1));

        // The rest were made in September.
        var september = new[] { "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };

        Assert.Equal(Only("AER-1", "AER-4"), await SortedAsync(h, "created = 2026-12-01"));
        Assert.Equal(Except("AER-1", "AER-4"), await SortedAsync(h, "created != 2026-12-01"));
        Assert.Equal(Only(["AER-3", .. september]), await SortedAsync(h, "created < 2026-12-01"));
        Assert.Equal(Only(["AER-1", "AER-3", "AER-4", .. september]), await SortedAsync(h, "created <= 2026-12-01"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "created > 2026-12-01"));
        Assert.Equal(Only("AER-1", "AER-2", "AER-4"), await SortedAsync(h, "created >= 2026-12-01"));
    }

    [Fact]
    public async Task AnInstant_IsComparedExactly_ForEachOfTheSixComparisons()
    {
        var h = await NewAsync();
        var noon = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        await h.StampAsync("AER-1", noon);
        await h.StampAsync("AER-2", noon.AddSeconds(1));
        await h.StampAsync("AER-3", noon.AddSeconds(-1));

        // The rest were made in September, before.
        var before = new[] { "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };

        Assert.Equal(Only("AER-1"), await SortedAsync(h, "created = 2026-12-01T12:00:00Z"));
        Assert.Equal(Except("AER-1"), await SortedAsync(h, "created != 2026-12-01T12:00:00Z"));
        Assert.Equal(Only(before), await SortedAsync(h, "created < 2026-12-01T12:00:00Z"));
        Assert.Equal(Only(["AER-1", .. before]), await SortedAsync(h, "created <= 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "created > 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-1", "AER-2"), await SortedAsync(h, "created >= 2026-12-01T12:00:00Z"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "created = '2026-12-01T12:00Z'"));
    }

    [Fact]
    public async Task CreatedFromAndToAsTwoClauses_ListWhatTheRouteBoundsList()
    {
        var h = await NewAsync();

        // Either side of the 16th's last tick and the 15th's first.
        await h.StampAsync("OPS-2", new DateTimeOffset(2026, 9, 17, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("OPS-3", new DateTimeOffset(2026, 9, 17, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("OPS-1", new DateTimeOffset(2026, 9, 15, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));

        var bounds = await h.KeysAsync(null, mode: null, createdFrom: "2026-09-15", createdTo: "2026-09-16");
        var query = await h.KeysAsync("created >= 2026-09-15 and created <= 2026-09-16");

        Assert.NotEmpty(bounds);
        Assert.Equal(bounds, query);
        Assert.Contains("OPS-3", query);
        Assert.DoesNotContain("OPS-2", query);
        Assert.DoesNotContain("OPS-1", query);
    }

    [Fact]
    public async Task ClosedFromAndToAsTwoClauses_ListWhatTheRouteBoundsList()
    {
        var h = await NewAsync();

        // AER-4 closed on the 12th. The 13th's last tick is in; the 14th's first is not; nor is the 11th's last.
        // AER-3 is in with AER-4.
        await h.StampAsync("AER-2", new DateTimeOffset(2026, 9, 13, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 14, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 14, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("AER-5", new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 12, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));

        var bounds = await h.KeysAsync(null, mode: null, closedFrom: "2026-10-12", closedTo: "2026-10-13");
        var query = await h.KeysAsync("closed >= 2026-10-12 and closed <= 2026-10-13");

        Assert.Equal(Only("AER-3", "AER-4"), query.Order());
        Assert.Equal(bounds, query);
    }

    [Fact]
    public async Task AnEmptyDate_MatchesNoComparisonButNotEqual()
    {
        var h = await NewAsync();
        var open = Except("AER-4");

        Assert.Equal(open, await SortedAsync(h, "closed is empty"));
        Assert.Equal(open, await SortedAsync(h, "not (closed >= 2026-09-01)"));
        Assert.Equal(open, await SortedAsync(h, "not closed > 2026-01-01"));
        Assert.Equal(Only("AER-4"), await SortedAsync(h, "closed is not empty"));

        // Every comparison of an open issue is false, so each negation lists it.
        foreach (var op in new[] { "=", "<", "<=", ">", ">=" })
        {
            var yes = await SortedAsync(h, $"closed {op} 2026-10-12");
            var no = await SortedAsync(h, $"not closed {op} 2026-10-12");

            Assert.Empty(yes.Except(["AER-4"]));
            Assert.Empty(yes.Intersect(no));
            Assert.Equal(Everything.Order(), yes.Concat(no).Order());
        }

        Assert.Equal(Except("AER-4"), await SortedAsync(h, "closed != 2026-10-12"));
        Assert.Empty(await h.KeysAsync("closed = 2026-10-12 and closed is empty"));
    }

    [Fact]
    public async Task DueBeforeToday_AndNotClosed_ListsTheOpenIssuesThatAreOverdue()
    {
        var h = await NewAsync();

        // Today is the 7th, by the route's clock.
        await h.StampAsync("AER-1", Day, readyAt: null, dueAt: new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-2", Day.AddDays(1), dueAt: new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", Day.AddDays(2), dueAt: new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-4", Day.AddDays(3), Day.AddDays(30), dueAt: new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-5", Day.AddDays(4), dueAt: new DateTimeOffset(2026, 9, 6, 23, 59, 59, TimeSpan.Zero));

        Assert.Equal(Only("AER-1", "AER-5"), await SortedAsync(h, "due < today and closed is empty"));
        Assert.Equal(Only("AER-1", "AER-4", "AER-5"), await SortedAsync(h, "due < today"));
        Assert.Equal(Only("AER-3"), await SortedAsync(h, "due = today"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "due > today"));
        Assert.Equal(Only("AER-3", "AER-2"), await SortedAsync(h, "due >= today"));
        Assert.Equal(Only("AER-1", "AER-4", "AER-5", "AER-3"), await SortedAsync(h, "due <= today"));
        Assert.Equal(Except("AER-1", "AER-2", "AER-3", "AER-4", "AER-5"), await SortedAsync(h, "due is empty"));
    }

    [Fact]
    public async Task UpdatedAndReady_AreReadAgainstWhatWasStamped()
    {
        var h = await NewAsync();
        await h.StampAsync("AER-1", Day, updatedAt: new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-2", Day.AddDays(1), updatedAt: new DateTimeOffset(2026, 11, 5, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-3", Day.AddDays(2), readyAt: new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        await h.StampAsync("AER-4", Day.AddDays(3), readyAt: new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(Only("AER-1", "AER-2"), await SortedAsync(h, "updated > 2026-10-01"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "updated = 2026-11-01"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, "updated <= 2026-11-01T10:00:00Z and updated > 2026-10-01"));
        Assert.Equal(Only("AER-2"), await SortedAsync(h, "updated >= 2026-11-02"));

        // Every other issue was last written at the route's own now.
        Assert.Equal(Except("AER-1", "AER-2"), await SortedAsync(h, "updated = today"));

        Assert.Equal(Only("AER-3"), await SortedAsync(h, "ready <= 2026-12-01"));
        Assert.Equal(Only("AER-3", "AER-4"), await SortedAsync(h, "ready >= 2026-12-01"));
        Assert.Equal(Except("AER-3"), await SortedAsync(h, "ready != 2026-12-01"));
        Assert.Equal(Except("AER-3", "AER-4"), await SortedAsync(h, "ready is empty"));
        Assert.Equal(Only("AER-3", "AER-4"), await SortedAsync(h, "ready is not empty"));
    }

    [Fact]
    public async Task CreatedAndUpdated_CanNeverBeEmpty()
    {
        var h = await NewAsync();

        Assert.Empty(await h.KeysAsync("created is empty"));
        Assert.Empty(await h.KeysAsync("updated is empty"));
        Assert.Equal(Everything.Order(), await SortedAsync(h, "created is not empty"));
        Assert.Equal(Everything.Order(), await SortedAsync(h, "updated is not empty"));
    }

    [Theory]
    [InlineData("-12h", 12)]
    [InlineData("-7d", 7 * 24)]
    [InlineData("-2w", 2 * 7 * 24)]
    [InlineData("-2W", 2 * 7 * 24)]
    public async Task ATimeBeforeNow_IsTheInstantThatFarBeforeTheRoutesClock(string ago, int hours)
    {
        var h = await NewAsync();
        var at = Now.AddHours(-hours);

        await h.StampAsync("AER-1", at);
        await h.StampAsync("AER-2", at.AddSeconds(1));
        await h.StampAsync("AER-3", at.AddSeconds(-1));

        Assert.Equal(Only("AER-1"), await SortedAsync(h, $"created = {ago}"));
        Assert.Equal(Only("AER-3"), await SortedAsync(h, $"created < {ago}"));
        Assert.Equal(Only("AER-1", "AER-3"), await SortedAsync(h, $"created <= {ago}"));
        Assert.Equal(Except("AER-1", "AER-3"), await SortedAsync(h, $"created > {ago}"));
        Assert.Equal(Except("AER-3"), await SortedAsync(h, $"created >= {ago}"));
    }

    [Theory]
    [InlineData("today")]
    [InlineData("TODAY")]
    [InlineData("Today")]
    public async Task Today_IsTheWholeCurrentDayInUtc_ByTheRoutesClock(string today)
    {
        var h = await NewAsync();

        await h.StampAsync("OPS-3", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero));
        await h.StampAsync("OPS-2", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero).AddDays(1).AddTicks(-1));
        await h.StampAsync("AER-1", new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero).AddTicks(-1));
        await h.StampAsync("AER-2", new DateTimeOffset(2026, 9, 8, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(Only("OPS-3", "OPS-2"), await SortedAsync(h, $"created = {today}"));
        Assert.Equal(Only("AER-1"), await SortedAsync(h, $"created < {today}"));
        Assert.Equal(Except("AER-1", "OPS-3", "OPS-2"), await SortedAsync(h, $"created > {today}"));
    }

    [Theory]
    [InlineData("in (2026-09-01)")]
    [InlineData("not in (2026-09-01)")]
    [InlineData("~ 2026")]
    [InlineData("!~ 2026")]
    public async Task ASetOrALikeness_IsRefusedOnADate(string rest)
    {
        var h = await NewAsync();

        foreach (var field in new[] { "created", "updated", "closed", "ready", "due" })
        {
            var sentence = await h.RefusalAsync($"{field} {rest}");

            Assert.StartsWith($"column {field.Length + 2}: {field} does not take ", sentence);
            Assert.Contains("it takes =, !=, <, <=, >, >=, is empty, is not empty", sentence);
        }
    }

    [Theory]
    [InlineData("banana")]
    [InlineData("-7")]
    [InlineData("7d")]
    [InlineData("--7d")]
    [InlineData("-7x")]
    [InlineData("-1.5d")]
    [InlineData("2026-13-45")]
    [InlineData("-99999999999999999999d")]
    [InlineData("-9999999999d")]
    public async Task ANonDate_IsRefusedWithOneSentence_OnEachOfTheFive(string value)
    {
        var h = await NewAsync();

        foreach (var field in new[] { "created", "updated", "closed", "ready", "due" })
        {
            Assert.Equal(
                $"column {field.Length + 4}: \"{value}\" is not a date - give {IssueMoment.Expected}, today, or a time before now (-12h, -7d, -2w)",
                await h.RefusalAsync($"{field} = {value}"));
        }

        Assert.StartsWith("column 7: \"", await h.RefusalAsync($"due < {value}"));
    }

    // ---- The route ----

    [Fact]
    public void TheRoute_StillTakesTheSameParameters_ByPosition()
    {
        var parameters = typeof(SearchController).GetMethod(nameof(SearchController.GetSearch))!.GetParameters();

        // Callers - the old tests among them - pass these by position, so a new one goes last.
        Assert.Equal(
            ["q", "projectId", "type", "statusId", "createdFrom", "createdTo", "closedFrom", "closedTo", "limit", "offset", "ct", "mode"],
            parameters.Select(p => p.Name));
    }

    // ---- Harness ----

    private sealed class Harness
    {
        public required SearchController Search { get; init; }

        public required IssuesController Issues { get; init; }

        public required HatchContext Db { get; init; }

        public required DbContextOptions<HatchContext> Options { get; init; }

        /// <summary>Who the directory knows - Ada and Bram, people, and Cron, a key - and who is calling.</summary>
        public required CountingActorDirectory Actors { get; init; }

        public Actor Ada => Actors.Live.Single(a => a.Name == "Ada");

        public Actor Bram => Actors.Live.Single(a => a.Name == "Bram");

        public Actor Cron => Actors.Live.Single(a => a.Name == "Cron");

        public required int AerId { get; init; }

        public required int OpsId { get; init; }

        public required int ToDoId { get; init; }

        /// <summary>The same board, read as a caller who can see only <paramref name="projectId"/>.</summary>
        public Harness ScopedTo(int projectId)
        {
            var db = ScopeSeed.Request(Options, ScopeSeed.Only(projectId));
            var actors = new CountingActorDirectory();
            return new Harness
            {
                Search = new SearchController(db, actors, TestClaims.With(), new FakeTimeProvider(Now)),
                Issues = Issues,
                Actors = actors,
                Db = db,
                Options = Options,
                AerId = AerId,
                OpsId = OpsId,
                ToDoId = ToDoId,
            };
        }

        /// <summary>The same board, read by somebody let through to these lists - the only way a todo is found.</summary>
        public Harness HoldingLists(params string[] lists)
        {
            var ids = Db.Projects.IgnoreQueryFilters().Where(p => lists.Contains(p.Key)).Select(p => p.Id).ToList();
            var db = ScopeSeed.Request(Options, VisibleProjects.Everything, ids);
            return new Harness
            {
                Search = new SearchController(db, Actors, TestClaims.With(), new FakeTimeProvider(Now)),
                Issues = Issues,
                Actors = Actors,
                Db = db,
                Options = Options,
                AerId = AerId,
                OpsId = OpsId,
                ToDoId = ToDoId,
            };
        }

        public Task<SearchDto> SearchAsync(
            string? q, string? mode = "hql", List<int>? projectId = null, string? type = null, int? statusId = null,
            string? createdFrom = null, string? createdTo = null, string? closedFrom = null, string? closedTo = null,
            int limit = 50, int offset = 0) =>
            SearchCoreAsync(q, mode, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, limit, offset);

        private async Task<SearchDto> SearchCoreAsync(
            string? q, string? mode, List<int>? projectId, string? type, int? statusId,
            string? createdFrom, string? createdTo, string? closedFrom, string? closedTo, int limit, int offset) =>
            Value(await Search.GetSearch(q, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo, limit, offset, default, mode));

        /// <summary>The keys a query lists, in the order the route gives them.</summary>
        public async Task<string[]> KeysAsync(
            string? q, string? mode = "hql", List<int>? projectId = null, string? type = null, int? statusId = null,
            string? createdFrom = null, string? createdTo = null, string? closedFrom = null, string? closedTo = null) =>
            (await SearchAsync(q, mode, projectId, type, statusId, createdFrom, createdTo, closedFrom, closedTo))
                .Hits.Select(x => x.Card.Key).ToArray();

        /// <summary>The sentence of a 400.</summary>
        public async Task<string> RefusalAsync(string? q, string? mode = "hql")
        {
            var result = await Search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, mode);
            return Assert.IsType<BadRequestObjectResult>(result.Result).Value?.ToString() ?? "";
        }

        /// <summary>Null where the query is refused, else the keys.</summary>
        public async Task<string[]?> TryAsync(string q)
        {
            var result = await Search.GetSearch(q, null, null, null, null, null, null, null, 50, 0, default, "hql");
            return result.Value?.Hits.Select(x => x.Card.Key).ToArray();
        }

        public async Task<IssueDto> FileAsync(int projectId, string type, string title, string? parentKey = null) =>
            Created(await Issues.CreateIssue(new IssueCreateRequest(projectId, type, title, null, parentKey, null, null), default));

        public async Task<int> AddColumnAsync(string name, int sortOrder)
        {
            var status = new EfHatchStatus { Name = name, SortOrder = sortOrder };
            Db.Add(status);
            await Db.SaveChangesAsync();
            return status.Id;
        }

        public async Task PutInAsync(string key, int statusId)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.StatusId = statusId;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Gives an issue to somebody - or to nobody the directory knows, which is how a deleted one is written.</summary>
        public async Task GiveAsync(string key, Actor to, Actor? alsoKey = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.AssigneePersonId = to.Kind == ActorKind.Person ? to.Id : null;
            row.AssigneeApiKeyId = to.Kind == ActorKind.Key ? to.Id : alsoKey?.Id;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Sets the name an issue was filed under.</summary>
        public async Task FiledAsync(string key, string by)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.CreatedBy = by;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>
        /// A todo in a list of its own (<paramref name="list"/>), held by <paramref name="holder"/>. A key holder
        /// reaches the list where <paramref name="reaches"/>: its owner is a member and has let it in.
        /// </summary>
        public async Task<string> TodoAsync(string list, Actor holder, bool reaches)
        {
            var project = new EfHatchProject { Key = list, Name = list, Kind = ProjectKinds.List, CreatedAt = Now, NextIssueNumber = 2 };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();

            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project.Id, Number = 1, Type = EfHatchIssue.Todo, Title = "a todo", StatusId = ToDoId, Rank = 1000,
                CreatedBy = "test", CreatedAt = Now, UpdatedAt = Now,
                AssigneePersonId = holder.Kind == ActorKind.Person ? holder.Id : null,
                AssigneeApiKeyId = holder.Kind == ActorKind.Key ? holder.Id : null,
            });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();

            if (reaches) await ReachAsync(list, holder);
            return $"{list}-1";
        }

        /// <summary>Lets a key into a list: its owner joins the list and lets the key in.</summary>
        public async Task ReachAsync(string list, Actor key)
        {
            var project = await Db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Key == list);
            var owner = key.OwnerId ?? Ada.Id;
            if (!await Db.ProjectMembers.IgnoreQueryFilters().AnyAsync(m => m.ProjectId == project.Id && m.PersonId == owner))
                Db.ProjectMembers.Add(new EfHatchProjectMember { ProjectId = project.Id, PersonId = owner, Role = "owner", CreatedAt = Now });
            Db.ListAgents.Add(new EfHatchListAgent { ProjectId = project.Id, PersonId = owner, ApiKeyId = key.Id, CreatedAt = Now });
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>
        /// AER-1 emergency, AER-4 expedited, AER-3 paused, OPS-1 low; the rest inherit. So AER-2 runs at
        /// emergency (from AER-1), OPS-2 at low (from OPS-1), and AER-5, AER-6 and OPS-3 at normal.
        /// </summary>
        public async Task SetPrioritiesAsync()
        {
            await SetPriorityAsync("AER-1", PriorityLevels.Emergency);
            await SetPriorityAsync("AER-4", PriorityLevels.Expedited);
            await SetPriorityAsync("AER-3", PriorityLevels.Paused);
            await SetPriorityAsync("OPS-1", PriorityLevels.Low);
        }

        public async Task SetPriorityAsync(string key, int? level)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.Priority = level;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        /// <summary>Sets what an issue was made and closed at; the other dates change only when one is given.</summary>
        public async Task StampAsync(
            string key, DateTimeOffset createdAt, DateTimeOffset? closedAt = null, int? statusId = null,
            DateTimeOffset? updatedAt = null, DateTimeOffset? readyAt = null, DateTimeOffset? dueAt = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.CreatedAt = createdAt;
            row.ClosedAt = closedAt;
            if (statusId is { } status) row.StatusId = status;
            if (updatedAt is { } updated) row.UpdatedAt = updated;
            if (readyAt is { } ready) row.ReadyAt = ready;
            if (dueAt is { } due) row.DueAt = due;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }

        public async Task SetDatesAsync(string key, DateTimeOffset? readyAt = null, DateTimeOffset? dueAt = null)
        {
            IssueKey.TryParse(key, out var projectKey, out var number);
            var row = await Db.Issues.WithKey(projectKey, number).FirstAsync();
            row.ReadyAt = readyAt;
            row.DueAt = dueAt;
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
        }
    }

    private static async Task<Harness> NewAsync()
    {
        var options = new DbContextOptionsBuilder<HatchContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new HatchContext(options);

        var aer = new EfHatchProject { Key = "AER", Name = "Aerie", CreatedAt = Now };
        var ops = new EfHatchProject { Key = "OPS", Name = "Ops", CreatedAt = Now };
        var inbox = new EfHatchStatus { Name = "inbox", SortOrder = 10 };
        var todo = new EfHatchStatus { Name = "To Do", SortOrder = 20 };
        var doing = new EfHatchStatus { Name = "In Progress", SortOrder = 30 };
        var done = new EfHatchStatus { Name = "Done", SortOrder = 40, IsTerminal = true };
        db.AddRange(aer, ops, inbox, todo, doing, done);
        await db.SaveChangesAsync();

        var time = new FakeTimeProvider(Now);
        var caller = new StubCallerIdentity
        {
            Key = new EfApiKey { Name = "hatch", Hash = [1], Prefix = "hatch_ak_x", CreatedAt = Now },
        };
        var actors = new CountingActorDirectory();
        var ada = actors.AddPerson("Ada");
        actors.AddPerson("Bram");
        actors.AddKey("Cron", owner: ada.Id);

        var h = new Harness
        {
            Search = new SearchController(db, actors, TestClaims.With(), time),
            Issues = new IssuesController(db, new RankService(db), actors, TestClaims.With(), caller, time, new ProjectAccess(db, actors)),
            Actors = actors,
            Db = db,
            Options = options,
            AerId = aer.Id,
            OpsId = ops.Id,
            ToDoId = todo.Id,
        };

        await h.FileAsync(aer.Id, "epic", "the plan");
        await h.FileAsync(aer.Id, "story", "phase 0", "AER-1");
        await h.FileAsync(aer.Id, "task", "a checkbox", "AER-2");
        await h.FileAsync(aer.Id, "task", "another checkbox", "AER-2");
        await h.FileAsync(aer.Id, "bug", "it leaks");
        await h.FileAsync(aer.Id, "epic", "the other plan");
        await h.FileAsync(ops.Id, "story", "a chore");
        await h.FileAsync(ops.Id, "task", "a part of it", "OPS-1");
        await h.FileAsync(ops.Id, "bug", "it drips");

        // Issue n was made n days after the first, in the order above, and the
        // fourth was closed on October 12th - after the last was made, so it lists first.
        var order = new[] { "AER-1", "AER-2", "AER-3", "AER-4", "AER-5", "AER-6", "OPS-1", "OPS-2", "OPS-3" };
        for (var n = 0; n < order.Length; n++)
        {
            var status = order[n] switch
            {
                "AER-2" or "AER-3" => todo.Id,
                "AER-4" => done.Id,
                "OPS-3" => doing.Id,
                _ => (int?)null,
            };
            await h.StampAsync(order[n], Day.AddDays(n), order[n] == "AER-4" ? Day.AddDays(30) : null, status);
        }

        return h;
    }

    /// <summary>The stub directory, counting how often it is asked who is live and who is calling.</summary>
    private sealed class CountingActorDirectory : IActorDirectory
    {
        private readonly StubActorDirectory _inner = new();

        public int Reads { get; set; }

        public int MeReads { get; set; }

        public List<Actor> Live => _inner.Live;

        public Actor? Me { get => _inner.Me; set => _inner.Me = value; }

        public Actor AddPerson(string name) => _inner.AddPerson(name);

        public Actor AddKey(string name, Guid? owner = null)
        {
            var key = new Actor(ActorKind.Key, Guid.NewGuid(), name, owner);
            _inner.Live.Add(key);
            return key;
        }

        public Task<IReadOnlyList<Actor>> LiveAsync(CancellationToken ct)
        {
            Reads++;
            return _inner.LiveAsync(ct);
        }

        public Task<Actor?> ResolveAsync(string? kind, Guid? id, CancellationToken ct) => _inner.ResolveAsync(kind, id, ct);

        public Task<Actor?> MeAsync(CancellationToken ct)
        {
            MeReads++;
            return _inner.MeAsync(ct);
        }

        public Task<Actor?> PrincipalAsync(CancellationToken ct) => _inner.PrincipalAsync(ct);
    }

    private sealed class StubCallerIdentity : ICallerIdentity
    {
        public EfPerson? Person { get; set; }

        public EfApiKey? Key { get; set; }

        public Task<EfAuthGrant?> GrantAsync(CancellationToken ct) => Task.FromResult<EfAuthGrant?>(null);

        public Task<Guid?> PersonIdAsync(CancellationToken ct) => Task.FromResult(Person?.Id);

        public Task<EfPerson?> PersonAsync(CancellationToken ct) => Task.FromResult(Person);

        public Task<EfApiKey?> ApiKeyAsync(CancellationToken ct) => Task.FromResult(Key);

        public Actor? Local { get; set; }

        public Task<Actor?> LocalAsync(CancellationToken ct) => Task.FromResult(Local);

        public Task<bool> IsProgramAsync(CancellationToken ct) =>
            Task.FromResult(Key is not null || Local is { Kind: ActorKind.Key });

        public Task<string> ActorNameAsync(CancellationToken ct) =>
            Task.FromResult(Person?.Name ?? Key?.Name ?? Local?.Name ?? CallerIdentity.Unattributed);
    }

    private static T Value<T>(ActionResult<T> result) =>
        result.Value ?? throw new InvalidOperationException($"expected a value, got {Reason(result.Result)}");

    private static T Created<T>(ActionResult<T> result) =>
        result.Result is CreatedAtActionResult created
            ? (T)created.Value!
            : result.Value ?? throw new InvalidOperationException($"expected a created value, got {Reason(result.Result)}");

    private static string Reason(IActionResult? result) => result switch
    {
        ObjectResult o => o.Value?.ToString() ?? $"{o.StatusCode}",
        StatusCodeResult s => s.StatusCode.ToString(),
        null => "no result",
        _ => result.GetType().Name,
    };
}
