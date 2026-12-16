using System.Reflection;
using Hatch.Api.Tests.Hatch;
using Hatch.Api.Tests.Jobs;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Hatch.Api.Tests;

/// <summary>
/// <see cref="NamedCollectionsFirst"/>, with no test host and no Postgres:
/// HA-3292's two promises about it, that the collections with a definition
/// class start before any other, and that xUnit is told to use it by a name it
/// can find.
/// </summary>
public class NamedCollectionsFirstTests
{
    private static readonly Assembly Tests = typeof(NamedCollectionsFirstTests).Assembly;

    private static readonly TestAssembly TestAssembly = new(Reflector.Wrap(Tests));

    /// <summary>
    /// A second definition class for the test to order, standing in for any
    /// collection that has one. It is not a <c>[CollectionDefinition]</c> xUnit
    /// would find: nothing in the assembly names it, so it is only ever the type a
    /// <see cref="TestCollection"/> is built around here. Its name sorts before the
    /// Quartz one, as the orderer's by-name rule is about.
    /// </summary>
    private sealed class AnotherCollection
    {
        public const string Name = "A named collection";
    }

    [Fact]
    public void TheNamedCollectionsComeFirst_AndNothingIsLostOrRepeated()
    {
        // The ids are chosen, not drawn: xUnit's own order would put both named collections last.
        var quartz = Collection(5, QuartzSchedulerCollection.Name, typeof(QuartzSchedulerCollection));
        var hatch = Collection(6, AnotherCollection.Name, typeof(AnotherCollection));
        TestCollection[] given =
        [
            Collection(3, "Test collection for A"), quartz, Collection(1, "Test collection for B"),
            Collection(4, "Test collection for C"), hatch, Collection(2, "Test collection for D"),
        ];

        var ordered = new NamedCollectionsFirst().OrderTestCollections(given).ToList();

        Assert.Same(hatch, ordered[0]);
        Assert.Same(quartz, ordered[1]);

        // The rest are left as xUnit orders them.
        var rest = given.Where(c => c.CollectionDefinition is null).ToList();
        Assert.Equal(new DefaultTestCollectionOrderer().OrderTestCollections(rest), ordered.Skip(2));

        Assert.Equal(given.Length, ordered.Count);
        foreach (var collection in given) Assert.Single(ordered, c => ReferenceEquals(c, collection));
    }

    [Fact]
    public void TheAssemblyAttribute_NamesThisOrdererAndThisAssembly()
    {
        var attribute = Assert.Single(Tests.GetCustomAttributesData(), a => a.AttributeType == typeof(TestCollectionOrdererAttribute));

        Assert.Equal(
            [typeof(NamedCollectionsFirst).FullName, Tests.GetName().Name],
            attribute.ConstructorArguments.Select(a => (string?)a.Value));

        // And xUnit, asked the way its runner asks, finds it. It answers null for a name it cannot load, and says nothing.
        Assert.IsType<NamedCollectionsFirst>(ExtensibilityPointFactory.GetTestCollectionOrderer(new NullMessageSink(), Reflector.Wrap(attribute)));
    }

    /// <summary>A collection with an id of the test's choosing, where xUnit would draw one, so that where xUnit's own order puts it is known.</summary>
    private static TestCollection Collection(int id, string name, Type? definition = null) =>
        new(TestAssembly, definition is null ? null : Reflector.Wrap(definition), name, new Guid(id, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
}
