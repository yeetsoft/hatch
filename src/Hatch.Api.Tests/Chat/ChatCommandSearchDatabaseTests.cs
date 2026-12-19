using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Hatch.Api.Tests.Hatch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>
/// <c>/hatch search</c> against the Postgres that ships: the title match is a text search, which the
/// in-memory provider cannot run. What needs no words (the usage sentence) is in
/// <see cref="ChatCommandHandlerTests"/>. Skipped without <c>HATCH_TEST_DATABASE_URL</c>;
/// <c>make test-api-db</c> sets it.
/// </summary>
public class ChatCommandSearchDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private const string ReplyUrl = "https://reply.example/secret-command-address";

    private sealed class World(
        HatchContext db, FakeChatProvider provider, ChatCommandHandler handler, int workspace, int ha, int other, int open, int closed)
    {
        public HatchContext Db { get; } = db;
        public FakeChatProvider Provider { get; } = provider;
        public int Ha { get; } = ha;
        public int Other { get; } = other;
        public int Open { get; } = open;
        public int Closed { get; } = closed;
        private int next = 1;

        public Task Type(string text) =>
            handler.HandleAsync(workspace, new ChatCommand("U9", "C1", text, ReplyUrl), default);

        public ChatMessageContent Said => Provider.Replies.Last().Content;

        public string Text => SlackChatProvider.Format(Said);

        /// <summary>Files a ticket, in id order, in the bound project unless told otherwise.</summary>
        public async Task FileAsync(string title, string type = "task", bool isClosed = false, int? project = null)
        {
            var number = next++;
            Db.Issues.Add(new EfHatchIssue
            {
                ProjectId = project ?? Ha, Number = number, Type = type, Title = title, Description = "",
                StatusId = isClosed ? Closed : Open, Rank = number, CreatedBy = "Ada", CreatedAt = Now, UpdatedAt = Now,
                ClosedAt = isClosed ? Now : null,
            });
            await Db.SaveChangesAsync();
        }

        /// <summary>The key of each ticket listed, in the order drawn.</summary>
        public IEnumerable<string> Keys() =>
            Said.Rich!.Select(line => line[1].Text.Trim()).Where(t => t.StartsWith("HA-", StringComparison.Ordinal));
    }

    private static async Task<World> NewAsync()
    {
        Skip.IfNot(
            HatchDatabase.Available,
            "HATCH_TEST_DATABASE_URL is unset - the title match is a Postgres text search. " +
            "Run `make test-api-db`, or point the variable at a scratch database.");

        var connectionString = await HatchDatabase.PrepareAsync();
        var options = new DbContextOptionsBuilder<HatchContext>().UseNpgsql(connectionString).Options;
        var db = new HatchContext(options);

        var seed = new ChatOutboxSeed(db, Now);
        var ha = await seed.ProjectAsync("HA");
        var other = await seed.ProjectAsync("ELSE");
        var workspace = await seed.WorkspaceAsync("TACME", ha);
        var open = new EfHatchStatus { Name = "In Progress", SortOrder = 20 };
        var closed = new EfHatchStatus { Name = "Done", SortOrder = 90, IsTerminal = true };
        db.Statuses.AddRange(open, closed);
        await db.SaveChangesAsync();

        var provider = new FakeChatProvider();
        var links = new ChatLinks(Options.Create(new HatchOptions { PublicBaseUrl = "https://hatch.example" }));
        var handler = new ChatCommandHandler(db, null!, provider, links, NullLogger<ChatCommandHandler>.Instance);
        return new World(db, provider, handler, workspace, ha, other, open.Id, closed.Id);
    }

    [SkippableFact]
    public async Task EveryWord_MustBeInTheTitle()
    {
        var w = await NewAsync();
        await w.FileAsync("The export page will not load");
        await w.FileAsync("The export button is blue");
        await w.FileAsync("A page of settings");

        await w.Type("search export page");

        Assert.Equal(ChatCommandHandler.SearchTitle, w.Said.Title);
        Assert.Equal(["HA-1"], w.Keys());
    }

    [SkippableFact]
    public async Task AWord_FindsALongerOneItStarts()
    {
        var w = await NewAsync();
        await w.FileAsync("Exporting the page");

        await w.Type("search expor");

        Assert.Equal(["HA-1"], w.Keys());
    }

    [SkippableFact]
    public async Task Lights_FindsLight()
    {
        var w = await NewAsync();
        await w.FileAsync("A light that will not switch off");

        await w.Type("search lights");

        Assert.Equal(["HA-1"], w.Keys());
    }

    [SkippableFact]
    public async Task Search_InAnyCase_Lists()
    {
        var w = await NewAsync();
        await w.FileAsync("The export page");

        await w.Type("SeArCh Export");

        Assert.Equal(["HA-1"], w.Keys());
        Assert.Equal(1, await w.Db.Issues.CountAsync());
    }

    [SkippableFact]
    public async Task ClosedTickets_AreListed()
    {
        var w = await NewAsync();
        await w.FileAsync("The export page", isClosed: true);
        await w.FileAsync("The export button");

        await w.Type("search export");

        Assert.Equal(["HA-2", "HA-1"], w.Keys());
        Assert.Contains("Done", w.Text);
        Assert.Contains("In Progress", w.Text);
    }

    [SkippableFact]
    public async Task Tickets_AreListedNewestFirst_ById()
    {
        var w = await NewAsync();
        await w.FileAsync("Export one");
        await w.FileAsync("Export two");
        await w.FileAsync("Export three");

        await w.Type("search export");

        Assert.Equal(["HA-3", "HA-2", "HA-1"], w.Keys());
    }

    [SkippableFact]
    public async Task AProjectNotBound_AndATodo_AreLeftOut()
    {
        var w = await NewAsync();
        await w.FileAsync("Export here");
        await w.FileAsync("Export elsewhere", project: w.Other);
        await w.FileAsync("Export private", type: EfHatchIssue.Todo);

        await w.Type("search export");

        Assert.Equal(["HA-1"], w.Keys());
        Assert.DoesNotContain("ELSE-", w.Text);
    }

    [SkippableFact]
    public async Task AMatchOverTheLimit_ListsTwenty_AndSaysHowManyMore_WithALinkToSearch()
    {
        var w = await NewAsync();
        for (var i = 0; i < ChatCommandHandler.SearchLimit + 1; i++) await w.FileAsync($"Export number {i}");

        await w.Type("search export");

        Assert.Equal(ChatCommandHandler.SearchLimit, w.Keys().Count());
        var last = w.Said.Rich![^1];
        Assert.Equal("1 more - ", last[0].Text);
        var address = Assert.IsType<string>(last[1].Url);
        Assert.StartsWith("https://hatch.example/search?q=", address);
        var query = Uri.UnescapeDataString(address["https://hatch.example/search?q=".Length..address.IndexOf("&mode=hql", StringComparison.Ordinal)]);
        Assert.StartsWith("title ~ \"export\" and type in (", query);
        Assert.Contains("and project in (\"HA\") order by created desc", query);
    }

    [SkippableFact]
    public async Task ExactlyTheLimit_HasNoMoreLine()
    {
        var w = await NewAsync();
        for (var i = 0; i < ChatCommandHandler.SearchLimit; i++) await w.FileAsync($"Export number {i}");

        await w.Type("search export");

        Assert.Equal(ChatCommandHandler.SearchLimit, w.Keys().Count());
        Assert.DoesNotContain("more", w.Text);
    }

    [SkippableFact]
    public async Task NoMatch_NamesTheWords()
    {
        var w = await NewAsync();
        await w.FileAsync("Something else");

        await w.Type("search export, page!");

        Assert.Equal("No ticket here has \"export page\" in its title.", w.Said.Title);
    }

    [SkippableFact]
    public async Task Punctuation_OnlyNeverReachesTheDatabase()
    {
        var w = await NewAsync();
        await w.FileAsync("Something");
        // Closed: any query now would throw, so the sentence below can only come from the handler alone.
        await w.Db.DisposeAsync();

        await w.Type("search !! ?");

        Assert.StartsWith("Type /hatch search", w.Said.Title);
    }
}
