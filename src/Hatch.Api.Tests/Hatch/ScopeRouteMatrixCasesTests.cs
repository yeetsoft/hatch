namespace Hatch.Api.Tests.Hatch;

// The cases of ScopeRouteMatrixTests, one to a class. xUnit runs the cases of
// a class one after another and different classes side by side, and each case
// here starts a host on a database of its own, so five classes let the five
// hosts overlap where one class ran them in a row (HA-3595). The probes and
// the lists they are held to stay in ScopeRouteMatrixTests; these only call it.
// None of them reaches the scratch database through HatchDatabase.PrepareAsync,
// so the one-class-to-a-file rule that guards it does not apply.

/// <summary>The matrix for a person scoped to no project.</summary>
public class ScopeRouteMatrixPersonNoneTests
{
    [SkippableFact(Timeout = ScopeRouteMatrixTests.CaseTimeoutMs)]
    public Task EveryProjectBearingRoute_ReadsAsAbsent_ToACallerWhoCannotSeeTheProject() =>
        ScopeRouteMatrixTests.RunMatrixAsync("person", "none");
}

/// <summary>The matrix for a person scoped to project A.</summary>
public class ScopeRouteMatrixPersonSomeTests
{
    [SkippableFact(Timeout = ScopeRouteMatrixTests.CaseTimeoutMs)]
    public Task EveryProjectBearingRoute_ReadsAsAbsent_ToACallerWhoCannotSeeTheProject() =>
        ScopeRouteMatrixTests.RunMatrixAsync("person", "some");
}

/// <summary>The matrix for a key owned by someone scoped to no project.</summary>
public class ScopeRouteMatrixKeyNoneTests
{
    [SkippableFact(Timeout = ScopeRouteMatrixTests.CaseTimeoutMs)]
    public Task EveryProjectBearingRoute_ReadsAsAbsent_ToACallerWhoCannotSeeTheProject() =>
        ScopeRouteMatrixTests.RunMatrixAsync("key", "none");
}

/// <summary>The matrix for a key owned by someone scoped to project A.</summary>
public class ScopeRouteMatrixKeySomeTests
{
    [SkippableFact(Timeout = ScopeRouteMatrixTests.CaseTimeoutMs)]
    public Task EveryProjectBearingRoute_ReadsAsAbsent_ToACallerWhoCannotSeeTheProject() =>
        ScopeRouteMatrixTests.RunMatrixAsync("key", "some");
}

/// <summary>The control: an unbounded caller does read the hidden project's issue.</summary>
public class ScopeRouteMatrixControlTests
{
    [SkippableFact(Timeout = ScopeRouteMatrixTests.CaseTimeoutMs)]
    public Task AnUnboundedCaller_ReadsTheHiddenProjectsIssue() =>
        ScopeRouteMatrixTests.RunUnboundedControlAsync();
}
