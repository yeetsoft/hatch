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
/// <c>mode=hql</c> and <c>mode=auto</c>, what is refused, the words a query
/// ranks by, the reader's scope, and the order by clause.
/// </summary>
/// <remarks>The board is the one <see cref="SearchHqlTests"/> describes.</remarks>
public class SearchHqlModesTests : SearchHqlTestBase
{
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

    [Fact]
    public async Task AWorkTicket_IsFoundByTypeEqualsWork_AndByTypeIn()
    {
        var h = await NewAsync();
        var work = await h.FileAsync(h.AerId, "work", "a size of work");
        await h.FileAsync(h.AerId, "work", "a part of it", parentKey: work.Key);

        var key = work.Key;
        Assert.Equal(2, (await h.SearchAsync("type = work", mode: "hql")).Total);
        Assert.Equal(2, (await h.SearchAsync("type in (work, bug)", mode: "hql")).Hits.Count(x => x.Card.Type == "work"));
        Assert.Equal(2, (await h.SearchAsync("type = work", mode: null)).Total);
        Assert.Contains(key, await h.KeysAsync("type = work"));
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
    [InlineData("type = epik", "column 8: an issue is one of ambition, epic, reflection, brainstorm, screening, shaping, work, story, task, bug - not \"epik\"")]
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
    [InlineData("colour = red", "column 1: colour is not a field - the fields are key, project, type, category, status, column, parent, under, assignee, question, contribution, created, updated, closed, ready, due, text, title, creator, priority")]
    [InlineData("type = epik", "column 8: an issue is one of ambition, epic, reflection, brainstorm, screening, shaping, work, story, task, bug - not \"epik\"")]
    [InlineData("category = chore", "column 12: \"chore\" is not a category - feature, bug or none")]
    [InlineData("type = todo", "column 8: an issue is one of ambition, epic, reflection, brainstorm, screening, shaping, work, story, task, bug - not \"todo\"")]
    [InlineData("type in (epic, todo)", "column 16: an issue is one of ambition, epic, reflection, brainstorm, screening, shaping, work, story, task, bug - not \"todo\"")]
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
    [InlineData("type = epic or colour = red", "column 16: colour is not a field - the fields are key, project, type, category, status, column, parent, under, assignee, question, contribution, created, updated, closed, ready, due, text, title, creator, priority")]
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
}
