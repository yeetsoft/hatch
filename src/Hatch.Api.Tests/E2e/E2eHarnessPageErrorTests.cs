namespace Hatch.Api.Tests.E2e;

/// <summary><see cref="E2eHarness.IsCancelledRead"/>: only WebKit's words for a cancelled read of the page's own host are forgiven.</summary>
public class E2eHarnessPageErrorTests
{
    private const string Own = "http://127.0.0.1:43863";

    [Theory]
    [InlineData("Fetch API cannot load http://127.0.0.1:43863/api/attention due to access control checks.", true)]
    [InlineData("Fetch API cannot load http://127.0.0.1:43863/api/board/cards?keys=CLO-2 due to access control checks.\n    at q (http://127.0.0.1:43863/assets/client.js:1:11588)", true)]
    [InlineData("Fetch API cannot load http://127.0.0.1:4386/api/attention due to access control checks.", false)]
    [InlineData("Fetch API cannot load http://127.0.0.1:438631/api/attention due to access control checks.", false)]
    [InlineData("Fetch API cannot load https://example.com/api/attention due to access control checks.", false)]
    [InlineData("TypeError: undefined is not an object", false)]
    [InlineData("TypeError: x\nFetch API cannot load http://127.0.0.1:43863/api/attention due to access control checks.", false)]
    public void OnlyACancelledReadOfThePagesOwnHost_IsForgiven(string message, bool forgiven) =>
        Assert.Equal(forgiven, E2eHarness.IsCancelledRead(message, Own));

    [Theory]
    [InlineData(null)]
    [InlineData("about:blank")]
    public void WithNoHostOfItsOwn_NothingIsForgiven(string? baseUrl) =>
        Assert.False(E2eHarness.IsCancelledRead("Fetch API cannot load http://127.0.0.1:43863/api/attention due to access control checks.", baseUrl));
}
