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
/// The people fields of a query: who made, holds and closed an issue.
/// </summary>
/// <remarks>The board is the one <see cref="SearchHqlTests"/> describes.</remarks>
public class SearchHqlPeopleTests : SearchHqlTestBase
{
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
}
