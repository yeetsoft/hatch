using Xunit.Abstractions;

namespace Hatch.Api.Tests.E2e;

/// <summary>
/// HA-4038's ornament across the swept widths: the bar folds and lays out as it does with no look, and the picture
/// shows only where the room holds it. This case takes long enough alone to have its class to itself.
/// </summary>
public class HolidayBarFoldTests : HolidayOrnamentCases
{
    public HolidayBarFoldTests(ITestOutputHelper output) : base(output) { }

    [SkippableFact(Timeout = CaseTimeoutMs)]
    public Task TheBar_FoldsAndLaysOutAsWithNoLook_AtEveryWidth() => FoldAsync("HolidayOrnamentFold", Looks);
}
