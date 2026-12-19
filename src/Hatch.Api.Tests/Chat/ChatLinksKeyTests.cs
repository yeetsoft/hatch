using Hatch.Api.Modules.Hatch;
using Hatch.Api.Services.Chat;
using Microsoft.Extensions.Options;

namespace Hatch.Api.Tests.Chat;

/// <summary>Which pasted addresses are a link to a ticket on this install, and which ticket.</summary>
public class ChatLinksKeyTests
{
    private static ChatLinks On(string? baseUrl) => new(Options.Create(new HatchOptions { PublicBaseUrl = baseUrl }));

    public static TheoryData<string, string, string> Tickets() => new()
    {
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12", "DEMO-12" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12?tab=1", "DEMO-12" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12#c-4", "DEMO-12" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12?a=1#b", "DEMO-12" },
        { "https://hatch.example", "https://HATCH.example/issues/DEMO-12", "DEMO-12" },
        { "https://hatch.example", "https://hatch.example:443/issues/DEMO-12", "DEMO-12" },
        { "https://hatch.example", "https://hatch.example/issues/demo-12", "DEMO-12" },
        { "https://hatch.example:8443", "https://hatch.example:8443/issues/DEMO-12", "DEMO-12" },
        { "https://hatch.example:8443", "https://hatch.example:8443/issues/demo-12?x=1#y", "DEMO-12" },
        { "https://hatch.example/", "https://hatch.example/issues/HA-3", "HA-3" },
    };

    [Theory]
    [MemberData(nameof(Tickets))]
    public void AnAddressOfATicketOnThisInstall_GivesItsKey(string baseUrl, string address, string key) =>
        Assert.Equal(key, On(baseUrl).KeyOf(address));

    public static TheoryData<string, string> NotTickets() => new()
    {
        { "https://hatch.example", "https://hatch.example:8443/issues/DEMO-12" },
        { "https://hatch.example:8443", "https://hatch.example/issues/DEMO-12" },
        { "https://hatch.example", "http://hatch.example/issues/DEMO-12" },
        { "https://hatch.example", "https://other.example/issues/DEMO-12" },
        { "https://hatch.example", "https://www.hatch.example/issues/DEMO-12" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12/" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-12/edit" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-0" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-+5" },
        { "https://hatch.example", "https://hatch.example/issues/DEMO-05" },
        { "https://hatch.example", "https://hatch.example/issues/" },
        { "https://hatch.example", "https://hatch.example/board" },
        { "https://hatch.example", "https://user:secret@hatch.example/issues/DEMO-12" },
        { "https://hatch.example", "not a url" },
        { "https://hatch.example", "" },
    };

    [Theory]
    [MemberData(nameof(NotTickets))]
    public void AnyOtherAddress_GivesNoKey(string baseUrl, string address) =>
        Assert.Null(On(baseUrl).KeyOf(address));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hatch.example")]
    public void WithNoUsableAddressForTheInstall_GivesNoKey(string? baseUrl) =>
        Assert.Null(On(baseUrl).KeyOf("https://hatch.example/issues/DEMO-12"));

    [Fact]
    public void ANullAddress_GivesNoKey() => Assert.Null(On("https://hatch.example").KeyOf(null));

    [Fact]
    public void ASearch_IsTheSearchPageOnTheQuery_EscapedAndInTheQueryLanguage() =>
        Assert.Equal(
            "https://hatch.example/search?q=assignee%20%3D%20me%20and%20status%20in%20%28%22To%20Do%22%29&mode=hql",
            On("https://hatch.example").Search("assignee = me and status in (\"To Do\")"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithNoAddressForTheInstall_ThereIsNoSearch(string? baseUrl) =>
        Assert.Null(On(baseUrl).Search("assignee = me"));
}
