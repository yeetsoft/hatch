using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// Under the ornament of each of HA-4038's looks, every menu opens over the page and every control of the bar takes
/// its click.
/// </summary>
public class HolidayBarMenuTests : HolidayOrnamentCases
{
    public HolidayBarMenuTests(ITestOutputHelper output) : base(output) { }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryMenuOpensOverThePage_AndEveryControlTakesItsClick() => MenusAsync("HolidayOrnamentMenus", Looks);
}
