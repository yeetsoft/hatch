using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestCollectionOrderer("Hatch.Api.Tests.NamedCollectionsFirst", "Hatch.Api.Tests")]

namespace Hatch.Api.Tests;

/// <summary>
/// Starts the collections that have a definition class before any other -
/// part of the fix for HA-3292's build failure, which was not a hang: the api
/// job's Test step ran out of its time. The one there is today,
/// <see cref="Jobs.QuartzSchedulerCollection"/>, runs its tests one at a time,
/// so the step cannot end before it does. (There were two: the database
/// classes shared a collection too, until each took a database of its own.
/// Measured on four processors, every other class was done at 73 seconds and
/// the two ran on alone until 238.)
///
/// <para>xUnit's own orderer puts collections in an order that changes from
/// run to run, by its own account (<see cref="DefaultTestCollectionOrderer"/>),
/// and only as many collections run at once as the machine has processors. So
/// each started wherever that order put it - the database one at 10, 11 and 33
/// seconds across three runs - and however long it waited was added to the end
/// of the step. First in the order, it starts as the run does. Every other
/// collection keeps the order xUnit gives it.</para>
///
/// <para>The attribute above names this class and its assembly as two strings.
/// xUnit falls back to its own orderer in silence when either is wrong, so
/// <see cref="NamedCollectionsFirstTests"/> reads the attribute back.</para>
/// </summary>
public sealed class NamedCollectionsFirst : ITestCollectionOrderer
{
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections)
    {
        var all = testCollections.ToList();

        // By name, so the named ones start in the same order in every run.
        var named = all.Where(c => c.CollectionDefinition is not null).OrderBy(c => c.DisplayName, StringComparer.Ordinal);
        var rest = new DefaultTestCollectionOrderer().OrderTestCollections(all.Where(c => c.CollectionDefinition is null));

        return [.. named, .. rest];
    }
}
