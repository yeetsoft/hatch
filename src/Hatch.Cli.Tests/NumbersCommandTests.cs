using System.Net;
using System.Text;
using System.Text.Json;

namespace Hatch.Cli.Tests;

/// <summary><c>numbers</c>: read, history, post one, post a file, remove.</summary>
public sealed class NumbersCommandTests : IDisposable
{
    private const string ReadinessRoute = "/api/readiness";
    private const string AreasRoute = "/api/projects/3/areas";
    private const string BatchRoute = "/api/projects/3/numbers";

    private readonly string _temp = Directory.CreateTempSubdirectory("hatch-numbers-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    private static ProjectDto AProject(int id, string key) =>
        new(id, key, key, 0, DateTimeOffset.UtcNow, null, null, [], null, [], false, false);

    private static AreaDto AnArea(long id, string name) =>
        new(id, 3, null, (int)id, name, name, null, null, null, [], "ada", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    private static ReadinessAreaDto AReadinessArea(long id, string name, params ReadinessNumberDto[] numbers) =>
        new(id, 3, null, name, null, null, null, null, null, [], Numbers: numbers);

    private static ReadinessNumberDto ANumber(string name, string day, decimal value, decimal? seven = null, decimal? twentyEight = null) =>
        new(name, DateOnly.Parse(day), value, seven, twentyEight);

    private static void WireProject(CliHarness h)
    {
        h.Wire.Json("GET", "/api/projects", new List<ProjectDto> { AProject(3, "HA") });
        h.Wire.Json("GET", AreasRoute, new List<AreaDto> { AnArea(10, "Pricing"), AnArea(11, "Alerts") });
    }

    private static void WireReadiness(CliHarness h, params ReadinessAreaDto[] areas) =>
        h.Wire.Json("GET", ReadinessRoute, new ReadinessDto(
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "week", [], [],
            [new ReadinessProjectDto(3, "HA", "Hatch", areas)]));

    private static Task<int> Numbers(CliHarness h, params string[] args) =>
        new NumbersCommand(h.Cli).RunAsync(args, default);

    private string AFile(string text)
    {
        var path = Path.Combine(_temp, "numbers.csv");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static string Stored(string name, string day, decimal value) =>
        JsonSerializer.Serialize(new AreaNumberDto(10, name, DateOnly.Parse(day), value, "ada", DateTimeOffset.UnixEpoch), Fixtures.Json);

    // ---- the read ----

    [Fact]
    public async Task The_read_prints_a_line_for_each_area_and_name_with_the_values_before()
    {
        using var h = new CliHarness();
        WireProject(h);
        WireReadiness(h,
            AReadinessArea(10, "Pricing",
                ANumber("sign-ups", "2026-12-22", 9.50m),
                ANumber("visits", "2026-12-22", 412m, 380m, 301m)),
            AReadinessArea(11, "Alerts"),
            AReadinessArea(12, "Search", ANumber("visits", "2026-12-20", 1234567.5m, null, 1000m)));

        Assert.Equal(0, await Numbers(h));

        Assert.Equal(
            "Pricing  sign-ups  9.5 on 2026-12-22\n"
            + "Pricing  visits  412 on 2026-12-22  7 days before: 380  28 days before: 301\n"
            + "Search  visits  1234567.5 on 2026-12-20  28 days before: 1000",
            h.Said);
        Assert.Single(h.Wire.To("GET", ReadinessRoute));
        Assert.Contains("projectId=3", h.Wire.To("GET", ReadinessRoute)[0].Query);
    }

    [Fact]
    public async Task A_project_with_no_numbers_says_so_in_one_line()
    {
        using var h = new CliHarness();
        WireProject(h);
        WireReadiness(h, AReadinessArea(10, "Pricing"), AReadinessArea(11, "Alerts"));

        Assert.Equal(0, await Numbers(h));

        Assert.Equal("HA has no numbers", h.Said);
    }

    [Fact]
    public async Task A_word_that_is_not_a_verb_is_refused_before_anything_is_asked()
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "list"));

        Assert.Contains("numbers does not take \"list\"", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_flag_of_another_verb_is_refused()
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "remove", "visits", "--day", "2026-12-22"));

        Assert.Contains("numbers remove does not take \"--day\"", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task Help_works_after_a_verb()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await Numbers(h, "post", "-h"));

        Assert.StartsWith("usage: hatch numbers", h.Said);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- history ----

    [Fact]
    public async Task History_prints_each_value_oldest_first_and_who_posted_it()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("GET", "/api/areas/10/numbers", HttpStatusCode.OK,
            $"[{Stored("visits", "2026-12-21", 380)},{Stored("visits", "2026-12-22", 412.0m)}]");

        Assert.Equal(0, await Numbers(h, "history", "pricing"));

        Assert.Equal("2026-12-21  visits  380  by ada\n2026-12-22  visits  412  by ada", h.Said);
        Assert.Equal("", Assert.Single(h.Wire.To("GET", "/api/areas/10/numbers")).Query);
    }

    [Fact]
    public async Task History_sends_each_narrowing_in_the_query()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("GET", "/api/areas/10/numbers", HttpStatusCode.OK, "[]");

        Assert.Equal(0, await Numbers(h, "history", "Pricing", "--name", "sign-ups", "--from", "2026-12-01", "--to", "2026-12-22"));

        Assert.Equal("?name=sign-ups&from=2026-12-01&to=2026-12-22", Assert.Single(h.Wire.To("GET", "/api/areas/10/numbers")).Query);
        Assert.Equal("Pricing has no numbers that match", h.Said);
    }

    [Fact]
    public async Task History_of_an_area_with_none_says_so()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("GET", "/api/areas/10/numbers", HttpStatusCode.OK, "[]");

        Assert.Equal(0, await Numbers(h, "history", "Pricing"));

        Assert.Equal("Pricing has no numbers", h.Said);
    }

    [Fact]
    public async Task History_of_an_area_that_is_not_there_says_which_project_and_name()
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "history", "Billing"));

        Assert.Equal("hatch: HA has no area named \"Billing\"", h.Complained);
        Assert.Empty(h.Wire.To("GET", "/api/areas/10/numbers"));
    }

    [Fact]
    public async Task History_prints_the_APIs_sentence_for_a_day_it_refuses()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("GET", "/api/areas/10/numbers", HttpStatusCode.BadRequest, "\"from is after to\"");

        Assert.Equal(1, await Numbers(h, "history", "Pricing", "--from", "2026-12-22", "--to", "2026-12-01"));

        Assert.Equal("hatch: from is after to", h.Complained);
    }

    // ---- post one ----

    [Fact]
    public async Task A_post_with_a_day_sends_the_value_as_typed_for_that_day()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("PUT", "/api/areas/10/numbers/visits/2026-12-22", HttpStatusCode.OK, Stored("visits", "2026-12-22", 412));

        Assert.Equal(0, await Numbers(h, "post", "pricing", "visits", "412", "--day", "2026-12-22"));

        Assert.Equal("posted visits 412 on Pricing for 2026-12-22", h.Said);
        Assert.Equal("{\"value\":412}", Assert.Single(h.Wire.To("PUT", "/api/areas/10/numbers/visits/2026-12-22")).Body);
    }

    [Fact]
    public async Task A_post_with_no_day_is_for_today_on_the_machines_clock_not_UTCs()
    {
        // 23:30 at UTC-5 on the 23rd is already the 24th in UTC.
        var clock = new FrozenClock(new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.FromHours(-5)));
        using var h = new CliHarness(clock: clock);
        WireProject(h);
        h.Wire.Reply("PUT", "/api/areas/10/numbers/visits/2026-12-23", HttpStatusCode.OK, Stored("visits", "2026-12-23", 7));

        Assert.Equal(0, await Numbers(h, "post", "Pricing", "visits", "7"));

        Assert.Equal("posted visits 7 on Pricing for 2026-12-23", h.Said);
    }

    [Fact]
    public async Task A_negative_value_is_a_value_and_not_a_flag_and_is_never_rounded()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("PUT", "/api/areas/10/numbers/delta/2026-12-22", HttpStatusCode.OK, Stored("delta", "2026-12-22", -3.5m));

        Assert.Equal(0, await Numbers(h, "post", "Pricing", "delta", "-3.5000", "--day", "2026-12-22"));

        Assert.Equal("posted delta -3.5 on Pricing for 2026-12-22", h.Said);
        Assert.Equal("{\"value\":-3.5000}", Assert.Single(h.Wire.To("PUT", "/api/areas/10/numbers/delta/2026-12-22")).Body);
    }

    [Fact]
    public async Task A_value_that_is_not_a_number_goes_to_the_API_to_be_refused_in_its_words()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("PUT", "/api/areas/10/numbers/visits/2026-12-22", HttpStatusCode.BadRequest, "\"a value is a number\"");

        Assert.Equal(1, await Numbers(h, "post", "Pricing", "visits", "lots", "--day", "2026-12-22"));

        Assert.Equal("hatch: a value is a number", h.Complained);
        Assert.Equal("{\"value\":\"lots\"}", Assert.Single(h.Wire.To("PUT", "/api/areas/10/numbers/visits/2026-12-22")).Body);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" ")]
    public async Task A_name_that_would_change_the_route_sends_nothing(string name)
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "post", "Pricing", name, "1", "--day", "2026-12-22"));

        Assert.Equal("hatch: a name is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("22/12/2026")]
    [InlineData("..")]
    public async Task A_day_that_is_not_a_day_sends_nothing(string day)
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "post", "Pricing", "visits", "1", "--day", day));

        Assert.Equal("hatch: a day is written YYYY-MM-DD", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_post_needs_three_words_or_a_file()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Numbers(h, "post", "Pricing", "visits"));

        Assert.Contains("numbers post takes an area, a name and a value, or --file", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    // ---- post a file ----

    private const string Header = "area,name,day,value\n";

    [Fact]
    public async Task A_file_by_path_is_sent_whole_with_the_area_by_name()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("POST", BatchRoute, new AreaNumberBatchDto(1, 1));

        var code = await Numbers(h, "post", "--file", AFile("﻿" + "Area,Name,Day,Value\r\nPricing,visits,2026-12-22,412\r\n\r\n\"Pricing\", sign-ups ,2026-12-22,\"9.50\"\r\n"));

        Assert.Equal(0, code);
        Assert.Equal("posted 2 numbers on HA: 1 added, 1 replaced", h.Said);
        var sent = Assert.Single(h.Wire.To("POST", BatchRoute)).Read<AreaNumberBatchRequest>();
        Assert.Equal(2, sent.Numbers!.Count);
        Assert.Equal(("Pricing", "visits", "2026-12-22", "412"), (sent.Numbers[0]!.Area, sent.Numbers[0]!.Name, sent.Numbers[0]!.Day, sent.Numbers[0]!.Value.GetRawText()));
        Assert.Equal(("sign-ups", "9.50"), (sent.Numbers[1]!.Name, sent.Numbers[1]!.Value.GetRawText()));
        Assert.Null(sent.Numbers[0]!.AreaId);
    }

    [Fact]
    public async Task A_file_from_standard_input_with_the_area_by_id_is_sent()
    {
        using var h = new CliHarness(replies: ["value,areaId,day,name", "-2,10,2026-12-22,visits"]);
        WireProject(h);
        h.Wire.Json("POST", BatchRoute, new AreaNumberBatchDto(1, 0));

        Assert.Equal(0, await Numbers(h, "post", "--file", "-"));

        Assert.Equal("posted 1 number on HA: 1 added, 0 replaced", h.Said);
        var entry = Assert.Single(Assert.Single(h.Wire.To("POST", BatchRoute)).Read<AreaNumberBatchRequest>().Numbers!)!;
        Assert.Equal(10, entry.AreaId);
        Assert.Null(entry.Area);
        Assert.Equal("-2", entry.Value.GetRawText());
    }

    [Fact]
    public async Task More_than_a_thousand_rows_are_refused_before_any_request()
    {
        using var h = new CliHarness();
        WireProject(h);
        var text = new StringBuilder(Header);
        for (var i = 0; i < 1001; i++) text.Append("Pricing,visits,2026-12-22,").Append(i).Append('\n');

        Assert.Equal(1, await Numbers(h, "post", "--file", AFile(text.ToString())));

        Assert.Contains("the file holds 1001 rows and one post takes at most 1,000 - split the file", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_thousand_rows_are_sent()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("POST", BatchRoute, new AreaNumberBatchDto(1000, 0));
        var text = new StringBuilder(Header);
        for (var i = 0; i < 1000; i++) text.Append("Pricing,visits,2026-12-22,").Append(i).Append('\n');

        Assert.Equal(0, await Numbers(h, "post", "--file", AFile(text.ToString())));

        Assert.Equal("posted 1000 numbers on HA: 1000 added, 0 replaced", h.Said);
    }

    [Theory]
    [InlineData("", "the file holds no numbers")]
    [InlineData("area,name,day,value\n", "the file holds no numbers")]
    [InlineData("name,day,value\nvisits,2026-12-22,1\n", "line 1: the header must name")]
    [InlineData("area,areaId,name,day,value\nPricing,1,visits,2026-12-22,1\n", "line 1: the header must name")]
    [InlineData("area,name,day,value,value\n", "line 1: the header must name")]
    [InlineData("area,name,day,value\nPricing,visits,2026-12-22\n", "line 2: 3 fields where the header has 4")]
    [InlineData("area,name,day,value\nPricing,\"visits,2026-12-22,1\n", "line 2: a quote is opened and never closed")]
    [InlineData("areaId,name,day,value\nten,visits,2026-12-22,1\n", "line 2: areaId \"ten\" is not a whole number")]
    [InlineData("area,name,day,value\n\"Pricing\"x,visits,2026-12-22,1\n", "line 2: text follows a closing quote")]
    public async Task A_file_the_server_could_not_read_is_refused_naming_its_line_and_sends_nothing(string text, string said)
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "post", "--file", AFile(text)));

        Assert.Contains(said, h.Complained);
        Assert.EndsWith("hatch: nothing was written", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_quoted_field_with_a_newline_keeps_the_lines_after_it_true()
    {
        using var h = new CliHarness();
        WireProject(h);

        var code = await Numbers(h, "post", "--file", AFile(Header + "\"Pri\ncing\",visits,2026-12-22,1\nPricing,visits\n"));

        Assert.Equal(1, code);
        Assert.Contains("line 4: 2 fields where the header has 4", h.Complained);
    }

    [Fact]
    public async Task Refused_entries_are_printed_with_their_lines_and_nothing_was_written()
    {
        using var h = new CliHarness();
        WireProject(h);
        var refused = new AreaNumbersRefusedDto(
        [
            new AreaNumberRefusalDto(2, "a day is written YYYY-MM-DD"),
            new AreaNumberRefusalDto(3, "a value is a number"),
        ]);
        h.Wire.Reply("POST", BatchRoute, HttpStatusCode.BadRequest, JsonSerializer.Serialize(refused, Fixtures.Json));
        var file = AFile(Header + "Pricing,visits,2026-12-20,1\n\nPricing,visits,soon,2\n\nPricing,visits,2026-12-22,lots\n");

        Assert.Equal(1, await Numbers(h, "post", "--file", file));

        Assert.Equal(
            "hatch: line 4 (position 2): a day is written YYYY-MM-DD\n"
            + "hatch: line 6 (position 3): a value is a number\n"
            + "hatch: nothing was written",
            h.Complained);
        Assert.Equal("", h.Said);
    }

    [Fact]
    public async Task Any_other_refusal_of_a_file_is_the_sentence()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("POST", BatchRoute, HttpStatusCode.BadRequest, "\"a project holds at most 10 names\"");

        Assert.Equal(1, await Numbers(h, "post", "--file", AFile(Header + "Pricing,visits,2026-12-22,1\n")));

        Assert.Equal("hatch: a project holds at most 10 names", h.Complained);
    }

    [Fact]
    public async Task A_file_takes_no_day_and_no_words()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await Numbers(h, "post", "--file", AFile(Header), "--day", "2026-12-22"));
        Assert.Equal(1, await Numbers(h, "post", "--file", AFile(Header), "Pricing"));

        Assert.Empty(h.Wire.Calls);
    }

    // ---- remove ----

    [Theory]
    [InlineData(3, "removed 3 values of visits from HA")]
    [InlineData(1, "removed 1 value of visits from HA")]
    [InlineData(0, "removed 0 values of visits from HA")]
    public async Task Remove_says_how_many_values_went(int removed, string said)
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Json("DELETE", "/api/projects/3/numbers/visits", new AreaNumbersRemovedDto(removed));

        Assert.Equal(0, await Numbers(h, "remove", "visits"));

        Assert.Equal(said, h.Said);
    }

    [Fact]
    public async Task Remove_of_a_name_that_would_change_the_route_sends_nothing()
    {
        using var h = new CliHarness();
        WireProject(h);

        Assert.Equal(1, await Numbers(h, "remove", ".."));

        Assert.Contains("a name is 1 to 40 lower-case letters", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_refusal_that_is_not_a_bad_request_is_the_clients_sentence_and_an_exception()
    {
        using var h = new CliHarness();
        WireProject(h);
        h.Wire.Reply("DELETE", "/api/projects/3/numbers/visits", HttpStatusCode.Forbidden, "");

        var e = await Assert.ThrowsAsync<HatchException>(() => Numbers(h, "remove", "visits"));

        Assert.Contains("403", e.Message);
    }
}
