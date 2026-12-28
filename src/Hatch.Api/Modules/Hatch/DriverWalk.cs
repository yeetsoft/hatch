using Hatch.Api.Ef;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// One thing a runner has said about itself: a heartbeat, or one session of
/// its key. A runner may have several, with different first-seen times,
/// checkouts and owners, so the walk judges each row and then speaks for the
/// name.
/// </summary>
/// <param name="Heard">Heard from within the horizon, and a session not yet ended.</param>
/// <param name="Loop">A loop, not a <c>once</c> runner.</param>
/// <param name="Retired">A retired heartbeat. Never true of a session.</param>
/// <param name="AgentUp">The agent is not paused.</param>
/// <param name="ForgeFails">
/// A heard, unended loop session says the forge fails, whatever its agent
/// state. A heartbeat has no forge column, so it is never true of one.
/// </param>
/// <param name="LimitedUntil">
/// A heard, unended loop session says its forge account is rate limited until this
/// time, and the time has not passed. Null for a heartbeat, and for anything else.
/// It fails no test: the pass-over reads it.
/// </param>
/// <param name="ForPersonId">Who the row works for: the beat's own, or the key's owner for a session.</param>
public sealed record DriverRow(
    string Name,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    bool Heard,
    bool Loop,
    bool Retired,
    bool AgentUp,
    bool ForgeFails,
    DateTimeOffset? LimitedUntil,
    Guid? ForPersonId,
    RepositoryDeclaration Repos,
    bool FromSession);

/// <summary>Where a runner stands on one test of the walk.</summary>
public enum WalkResult
{
    Passed,
    Failed,
    NotReached,
}

/// <summary>
/// What a test is asked of one row: the project, the row, every row under the
/// same name (for a test that is the name's and not the row's), who a merge
/// belongs to per project, what each owner may see, and which runners a person
/// has set aside from this project.
/// </summary>
public sealed record WalkAsk(
    EfHatchProject Project,
    DriverRow Row,
    IReadOnlyList<DriverRow> NameRows,
    IReadOnlyDictionary<int, HashSet<Guid>> People,
    IReadOnlyDictionary<Guid, VisibleProjects> Scopes,
    IReadOnlySet<string> Aside);

/// <summary>
/// One test of the walk. <see cref="Check"/> answers null when the row passes,
/// and otherwise the cause it failed for.
/// </summary>
public sealed record DriverTest(string Id, string Name, string Ask, Func<WalkAsk, string?> Check);

/// <summary>
/// Where one runner stood on one project. <see cref="Results"/> has one entry
/// for each of <see cref="DriverWalk.TestIds"/>, in that order.
/// </summary>
/// <param name="Lead">The oldest row that survived tests 1 to 7; null unless <see cref="Eligible"/>.</param>
/// <param name="Eligible">Passed tests 1 to 7, whether or not the project's train has passed it over.</param>
/// <param name="Bound">The repositories bound to the project, set only when <see cref="FailedTest"/> is the checkout test.</param>
/// <param name="LimitedUntil">The latest time any of its rows says its forge account is rate limited until; null where none does.</param>
public sealed record RunnerWalk(
    string Name,
    DateTimeOffset? RunningSince,
    IReadOnlyList<WalkResult> Results,
    string? FailedTest,
    string? Cause,
    int? Bound,
    bool Eligible,
    DriverRow? Lead,
    bool Drives,
    DateTimeOffset? LimitedUntil = null)
{
    /// <summary>The result of the test with this id.</summary>
    public WalkResult At(string testId) => Results[DriverWalk.TestIds.ToList().IndexOf(testId)];
}

/// <summary>One test and where a runner stood on it, as <see cref="Runners.ElectionAsync"/> answers.</summary>
public sealed record WalkStep(string Id, WalkResult Result);

/// <summary>
/// One runner on one project, as <see cref="Runners.ElectionAsync"/> answers.
/// </summary>
/// <param name="RunningSince">
/// The oldest first-seen time among the rows that survived the last test it
/// passed, or among all its rows if it passed none; null with no rows.
/// </param>
/// <param name="LastHeardAt">Newest of its heartbeat and every session, <see cref="Runner.LastSeenAt"/>.</param>
/// <param name="Tests">Each of <see cref="DriverWalk.TestIds"/>, in order, with where it stood.</param>
/// <param name="FailedTest">The id of the first test it failed; null if it drives or may.</param>
/// <param name="Cause">Why: <c>not-heard</c> or <c>never-heard</c>, <c>retired</c> or <c>not-loop</c>, <c>sees</c> or <c>owns</c>, and so on.</param>
/// <param name="Bound">The repositories bound to the project, when it failed for want of a checkout.</param>
/// <param name="LimitedUntil">When its forge account's rate limit lifts, where it says it is limited; null otherwise.</param>
public sealed record ElectedRunner(
    string Name,
    DateTimeOffset? RunningSince,
    DateTimeOffset? LastHeardAt,
    IReadOnlyList<WalkStep> Tests,
    string? FailedTest,
    string? Cause,
    int? Bound,
    bool Drives,
    DateTimeOffset? LimitedUntil = null);

/// <summary>
/// One project's walk. <see cref="Runners"/> is every runner the read knows:
/// those that passed all eight tests first, in election order, so the driver
/// leads; then a runner its train passed over; then the rest by name.
/// </summary>
public sealed record ProjectWalk(EfHatchProject Project, IReadOnlyList<RunnerWalk> Runners)
{
    /// <summary>Passed 1 to 7, in election order - who could drive the project were its train never to pass anyone over.</summary>
    public IEnumerable<RunnerWalk> Eligible => Runners
        .Where(r => r.Eligible)
        .OrderBy(r => r.Lead!.FirstSeenAt).ThenBy(r => r.Name, StringComparer.Ordinal);

    /// <summary>Passed all eight, in election order: the driver first.</summary>
    public IEnumerable<RunnerWalk> Roster => Runners.Where(r => r.Eligible && r.FailedTest is null);
}

/// <summary>
/// The board's choice of driver, as one ordered walk of named tests. A runner
/// is asked each in turn, stops at the first it fails, and the walk keeps
/// which. Four reads of <see cref="Runners"/> - who drives, the roster, the
/// eligible names and the election record - are all this one walk, so none can
/// disagree about who is able to drive.
/// </summary>
/// <remarks>
/// A runner is several rows, one for each heartbeat and each session of its
/// key. Tests 1 to 7 are run on each row, cumulatively, and a name has passed
/// a test when any of its rows survived up to it - the forge test alone is the
/// name's: one heard loop session saying the forge fails fails every row under
/// the name, since every session of a key is told the same answer. Test 8
/// needs the other runners, so it is applied once the rest are walked.
///
/// The election order is the oldest first-seen time among a name's rows that
/// survived 1 to 7, then the name ordinally: the longest-running able runner
/// keeps a project for as long as it keeps heartbeating.
///
/// A later test is one more entry in <see cref="Tests"/>; its id joins
/// <see cref="TestIds"/> and every result the walk answers grows by one.
/// </remarks>
public static class DriverWalk
{
    public const string Heard = "heard";
    public const string Loop = "loop";
    public const string Agent = "agent";
    public const string Forge = "forge";
    public const string Checkout = "checkout";
    public const string Merge = "merge";
    public const string SetAside = "set-aside";
    public const string PassedOver = "passed-over";

    /// <summary>The causes a failed test gives, beside the test's own id.</summary>
    public const string NotHeard = "not-heard";
    public const string NeverHeard = "never-heard";
    public const string Retired = "retired";
    public const string NotLoop = "not-loop";
    public const string AgentDown = "agent-down";
    public const string ForgeFails = "forge-fails";
    public const string NoCheckout = "no-checkout";
    public const string Sees = "sees";
    public const string Owns = "owns";
    public const string TrainStalled = "train-stalled";
    public const string ForgeLimited = "forge-limited";

    /// <summary>
    /// Tests 1 to 7, in the order they are asked. Only a loop ever starts a
    /// merge train - a <c>once</c> runner's own beat throws its instruction
    /// away - and a runner whose agent is down is not counted as a peer or
    /// elected, unlike exhaustion, which stays electable.
    /// </summary>
    public static readonly IReadOnlyList<DriverTest> Tests =
    [
        new(Heard, "Heard from", "Has the board heard from it lately?",
            a => a.Row.Heard ? null : NotHeard),

        new(Loop, "A loop", "Is it a loop, and not retired?",
            a => !a.Row.Loop ? NotLoop : a.Row.Retired ? Retired : null),

        new(Agent, "Agent up", "Is its agent running, not paused?",
            a => a.Row.AgentUp ? null : AgentDown),

        // By name, not by row: it can merge nothing, and electing it would hold
        // the project up until the stall watch passed it over, again for every
        // pull request. A beat row has no forge column, so a beat is left out
        // only through a session under the same key name. No word at all is no
        // objection.
        new(Forge, "Forge works", "Is its forge sign-in working?",
            a => a.NameRows.Any(r => r.ForgeFails) ? ForgeFails : null),

        new(Checkout, "Has a checkout", "Does it hold a checkout of this project's repository?",
            a => Dispatch.HoldsCheckout(a.Project.Repositories, a.Row.Repos) ? null : NoCheckout),

        // A runner whose owner is scoped out of a project never sees it to be
        // told it drives it. With the wall up, a project that has an owner is
        // driven only by a runner working for one of its owners or approvers -
        // the people a merge belongs to. No owner, no scope row and a wall that
        // is down are unbounded.
        new(Merge, "May merge", "May its owner see this project and merge in it?",
            a => MergeCause(a.Project.Id, a.Row.ForPersonId, a.People, a.Scopes)),

        // A person's word, kept until a person takes it back. It sits before the
        // pass-over because it must hold when nobody else can drive, where the
        // pass-over hands the train straight back; and it is a test of its own
        // because a runner set aside is not eligible, so the pass-over's "is
        // somebody else able" never counts it.
        new(SetAside, "Not set aside", "Has a person set it aside from this project?",
            a => a.Aside.Contains(a.Row.Name) ? SetAside : null),
    ];

    /// <summary>
    /// Why <paramref name="owner"/> may not merge in the project, or null when
    /// they may: <see cref="Sees"/> when their scope leaves the project out,
    /// <see cref="Owns"/> when the project has an owner and they are neither
    /// an owner nor an approver. The election's person rule, shared with the
    /// contribution write, which asks it of a key's owner.
    /// </summary>
    /// <param name="projectId">The project asked about.</param>
    /// <param name="owner">The person the key or runner works for, or null for none.</param>
    /// <param name="people">Per project with an owner, who a merge belongs to. Empty with the wall down.</param>
    /// <param name="scopes">What each person may see. A person missing from it is unbounded.</param>
    internal static string? MergeCause(
        int projectId, Guid? owner,
        IReadOnlyDictionary<int, HashSet<Guid>> people,
        IReadOnlyDictionary<Guid, VisibleProjects> scopes)
    {
        if (owner is { } seer && scopes.TryGetValue(seer, out var scope) && !scope.Sees(projectId)) return Sees;

        var owned = people.TryGetValue(projectId, out var qualifying);
        return !owned || (owner is { } person && qualifying!.Contains(person)) ? null : Owns;
    }

    /// <summary>
    /// Every test's id, in order, the last being the one that needs the other
    /// runners: a runner its train has just passed over stands aside, but only
    /// while another could take the head. With nobody else it passes and drives.
    /// </summary>
    public static IReadOnlyList<string> TestIds { get; } = [.. Tests.Select(t => t.Id), PassedOver];

    /// <summary>The name and question of each of <see cref="TestIds"/>, the last being the pass-over.</summary>
    public static IReadOnlyList<(string Id, string Name, string Ask)> Describe { get; } =
    [
        .. Tests.Select(t => (t.Id, t.Name, t.Ask)),
        (PassedOver, "Not passed over", "Has this project's train passed it over, or is its forge rate limited, with somebody else able to drive?"),
    ];

    /// <summary>
    /// Walk every runner on one project.
    /// </summary>
    /// <param name="rows">Every row the read holds, of every name.</param>
    /// <param name="names">
    /// Every runner the read knows, so one with no row at all - a key that
    /// never beat - still gets an answer. A name with rows is known whether
    /// listed or not.
    /// </param>
    /// <param name="people">
    /// Who a merge belongs to per project, for the projects that have an owner.
    /// Empty with the wall down, where a role means nothing.
    /// </param>
    /// <param name="scopes">
    /// What each owner may see. Empty with the wall down, and an owner missing
    /// from it is unbounded.
    /// </param>
    /// <param name="aside">The names a person has set aside from this project.</param>
    /// <param name="chosen">
    /// The runner a person chose to drive this project, if any. It drives ahead of
    /// the one running longest while it passes every test, the pass-over and
    /// being set aside included; failing any, the usual rule fills in.
    /// </param>
    public static ProjectWalk Walk(
        EfHatchProject project,
        IReadOnlyList<DriverRow> rows,
        IEnumerable<string> names,
        IReadOnlyDictionary<int, HashSet<Guid>> people,
        IReadOnlyDictionary<Guid, VisibleProjects> scopes,
        IReadOnlySet<string> aside,
        string? chosen = null)
    {
        var byName = rows
            .GroupBy(r => r.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DriverRow>)g.ToList(), StringComparer.Ordinal);

        var every = names.Concat(byName.Keys).Distinct(StringComparer.Ordinal);
        var walked = every
            .Select(name => WalkRunner(project, name, byName.GetValueOrDefault(name, []), people, scopes, aside))
            .ToList();

        // Election order: the oldest surviving row, then the name.
        var eligible = walked
            .Where(w => w.Eligible)
            .OrderBy(w => w.Lead!.FirstSeenAt).ThenBy(w => w.Name, StringComparer.Ordinal)
            .ToList();

        // A runner this project's train has just passed over stays eligible for
        // every other project - see TrainWatch.Observe - so being stuck driving
        // one merge column never costs it its place on the rest of the board.
        // On this project it stands aside only while somebody else could take
        // the head: a runner elected in its place that stops beating - a laptop
        // that sleeps - hands the train straight back, on this read, rather
        // than leaving the project with no driver until the passed-over
        // runner's own next beat at the top of a pass.
        //
        // A runner whose forge account is rate limited is passed over the same
        // way, while another eligible runner is not limited. Between a stalled
        // runner and a limited one the stalled one is the one that drives; a
        // runner both stalled and limited gives way to one that is neither.
        // With every eligible runner limited the limit tells nothing, and the
        // stall pass-over reads as it always did.
        var stalled = project.TrainStalledDriver;
        bool LimitedOut(RunnerWalk w) => w.LimitedUntil is not null && eligible.Any(o => o.Name != w.Name && o.LimitedUntil is null);
        bool StalledOut(RunnerWalk w) => w.Name == stalled && eligible.Any(o => o.Name != w.Name && !LimitedOut(o));

        var last = TestIds.Count - 1;
        var judged = eligible.Select(w => !LimitedOut(w) && !StalledOut(w)
            ? w with { Results = [.. w.Results.Take(last), WalkResult.Passed] }
            : w with
            {
                Results = [.. w.Results.Take(last), WalkResult.Failed],
                FailedTest = PassedOver,
                Cause = LimitedOut(w) ? ForgeLimited : TrainStalled,
            }).ToList();

        // A person's choice leads, but only a runner that passes every test: the
        // set-aside and the pass-over are tests, so both still win over it.
        var pick = chosen is null ? -1 : judged.FindIndex(w => w.Name == chosen && w.FailedTest is null);
        if (pick > 0)
        {
            judged = [judged[pick], .. judged.Where((_, i) => i != pick)];
        }

        var driver = judged.FirstOrDefault(w => w.FailedTest is null)?.Name;
        judged = [.. judged.Select(w => w with { Drives = w.Name == driver })];

        var rest = walked.Where(w => !w.Eligible).OrderBy(w => w.Name, StringComparer.Ordinal);
        return new ProjectWalk(project, [.. judged.Where(w => w.FailedTest is null), .. judged.Where(w => w.FailedTest is not null), .. rest]);
    }

    private static RunnerWalk WalkRunner(
        EfHatchProject project,
        string name,
        IReadOnlyList<DriverRow> nameRows,
        IReadOnlyDictionary<int, HashSet<Guid>> people,
        IReadOnlyDictionary<Guid, VisibleProjects> scopes,
        IReadOnlySet<string> aside)
    {
        var results = Enumerable.Repeat(WalkResult.NotReached, TestIds.Count).ToArray();

        if (nameRows.Count == 0)
        {
            results[0] = WalkResult.Failed;
            return new RunnerWalk(name, null, results, Heard, NeverHeard, null, false, null, false);
        }

        // The rows that survived every test passed so far; and those that
        // survived the last test the name did pass, which is the span it has
        // been running for.
        IReadOnlyList<DriverRow> alive = nameRows;
        IReadOnlyList<DriverRow> survived = nameRows;
        string? failed = null;
        string? cause = null;
        int? bound = null;

        for (var i = 0; i < Tests.Count; i++)
        {
            var judged = alive.Select(row => (Row: row, Cause: Tests[i].Check(new WalkAsk(project, row, nameRows, people, scopes, aside)))).ToList();
            var passed = judged.Where(j => j.Cause is null).Select(j => j.Row).ToList();

            if (passed.Count > 0)
            {
                results[i] = WalkResult.Passed;
                alive = survived = passed;
                continue;
            }

            // The cause is the oldest row's that got this far.
            results[i] = WalkResult.Failed;
            failed = Tests[i].Id;
            cause = judged.OrderBy(j => j.Row.FirstSeenAt).First().Cause;
            if (failed == Checkout) bound = project.Repositories.Count;
            alive = [];
            break;
        }

        var eligible = failed is null;
        return new RunnerWalk(
            name,
            survived.Min(r => r.FirstSeenAt),
            results,
            failed,
            cause,
            bound,
            eligible,
            eligible ? alive.OrderBy(r => r.FirstSeenAt).First() : null,
            Drives: false,
            LimitedUntil: nameRows.Max(r => r.LimitedUntil));
    }
}
