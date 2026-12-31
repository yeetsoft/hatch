using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4046's three under the same two checks: the bar folds and lays out as it does with no look, and every menu and
/// control stays on top.
/// </summary>
public class HolidayOtherBarTests : HolidayOrnamentCases
{
    public HolidayOtherBarTests(ITestOutputHelper output) : base(output) { }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBar_FoldsAndLaysOutAsWithNoLook_AtEveryWidth_OnJuly4Halloween_AndThanksgiving() => FoldAsync("HolidayOrnamentFoldOther", OtherLooks);

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task EveryMenuOpensOverThePage_AndEveryControlTakesItsClick_OnJuly4Halloween_AndThanksgiving() => MenusAsync("HolidayOrnamentMenusOther", OtherLooks);
}
