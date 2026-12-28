using System.Text.Json;
using System.Web;

namespace Hatch.Cli.Tests;

/// <summary>
/// The issue list answers a page at a time (HA-3884), so the three board reads that mean every match
/// read pages until one is short - and stop on a page that adds nothing, since an older Hatch ignores
/// <c>limit</c> and <c>offset</c> and answers everything every time.
/// </summary>
public sealed class BoardPagingTests
{
    private const string Route = "/api/issues";

    private static List<IssueCardDto> Cards(int count) =>
        [.. Enumerable.Range(1, count).Select(n => Fixtures.Card($"AER-{n}"))];

    /// <summary>A server that pages: the slice of <paramref name="all"/> the call's <c>limit</c> and <c>offset</c> name.</summary>
    private static void Pages(Harness h, IReadOnlyList<IssueCardDto> all) =>
        h.Wire.Serve("GET", Route, call =>
        {
            var query = HttpUtility.ParseQueryString(call.Query);
            var limit = int.Parse(query["limit"]!);
            var offset = int.Parse(query["offset"]!);
            return JsonSerializer.Serialize(all.Skip(offset).Take(limit).ToList(), Fixtures.Json);
        });

    private static List<int> Offsets(Harness h) =>
        [.. h.Wire.To("GET", Route).Select(c => int.Parse(HttpUtility.ParseQueryString(c.Query)["offset"]!))];

    [Fact]
    public async Task A_filter_matching_more_than_a_page_is_read_to_the_end_in_order()
    {
        using var h = new Harness();
        var all = Cards(1200);
        Pages(h, all);

        var found = await h.Board.UnderAsync("AER-9", CancellationToken.None);

        Assert.Equal(all.Select(c => c.Key), found.Select(c => c.Key));
        Assert.Equal([0, 500, 1000], Offsets(h));
        Assert.All(h.Wire.To("GET", Route), c =>
        {
            var query = HttpUtility.ParseQueryString(c.Query);
            Assert.Equal("AER-9", query["ancestorKey"]);
            Assert.Equal("500", query["limit"]);
        });
    }

    [Fact]
    public async Task A_filter_matching_exactly_two_pages_ends_on_an_empty_third()
    {
        using var h = new Harness();
        Pages(h, Cards(1000));

        var found = await h.Board.UnderAsync("AER-9", CancellationToken.None);

        Assert.Equal(1000, found.Count);
        Assert.Equal([0, 500, 1000], Offsets(h));
    }

    [Fact]
    public async Task A_short_first_page_is_the_only_call()
    {
        using var h = new Harness();
        Pages(h, Cards(3));

        var found = await h.Board.UnderAsync("AER-9", CancellationToken.None);

        Assert.Equal(3, found.Count);
        Assert.Equal([0], Offsets(h));
    }

    [Fact]
    public async Task A_hatch_that_ignores_the_paging_is_read_once_and_the_read_ends()
    {
        using var h = new Harness();
        var everything = Cards(600);
        h.Wire.Serve("GET", Route, _ => JsonSerializer.Serialize(everything, Fixtures.Json));

        var found = await h.Board.UnderAsync("AER-9", CancellationToken.None);

        Assert.Equal(600, found.Count);
        Assert.Equal(everything.Select(c => c.Key), found.Select(c => c.Key));
        Assert.Equal([0, 500], Offsets(h));
    }

    [Fact]
    public async Task The_pull_request_read_pages_with_its_url_on_every_call()
    {
        using var h = new Harness();
        var all = Cards(1100);
        Pages(h, all);

        var found = await h.Board.PullRequestRecordedAsync("https://forge.example/pull/7", CancellationToken.None);

        Assert.Equal(1100, found.Count);
        Assert.Equal([0, 500, 1000], Offsets(h));
        Assert.All(h.Wire.To("GET", Route), c =>
            Assert.Equal("https://forge.example/pull/7", HttpUtility.ParseQueryString(c.Query)["pullRequestUrl"]));
    }

    [Fact]
    public async Task The_origin_read_pages_with_its_filter_on_every_call()
    {
        using var h = new Harness();
        var all = Cards(1100);
        Pages(h, all);

        var found = await h.Board.OriginRecordedAsync(4, "https://home.example", "AER-5", CancellationToken.None);

        Assert.Equal(1100, found.Count);
        Assert.Equal([0, 500, 1000], Offsets(h));
        Assert.All(h.Wire.To("GET", Route), c =>
        {
            var query = HttpUtility.ParseQueryString(c.Query);
            Assert.Equal("4", query["projectId"]);
            Assert.Equal("https://home.example", query["originInstance"]);
            Assert.Equal("AER-5", query["originKey"]);
        });
    }
}
