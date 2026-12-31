using System.Collections.Concurrent;
using System.Reflection;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Every static field of the API that can change, listed with the reason every
/// app in one process may share it, the way <c>QueryFilterAuditTests</c> lists
/// the opt-outs. A field anywhere else fails the build until somebody writes
/// the sentence.
/// </summary>
/// <remarks>
/// <para>A static belongs to the process, and the tests boot many apps in one,
/// so what one app writes another reads. A field is listed when it is not
/// <c>readonly</c>; when it is <c>readonly</c> and holds an instance of a class
/// of the API that has a field which is not; or when it is <c>readonly</c> and
/// its type is in <c>System.Collections.Concurrent</c>.</para>
///
/// <para>Lookup tables filled once at load (a <c>HashSet</c>, a
/// <c>Dictionary</c>, an array, <c>JsonSerializerOptions</c>, a <c>Regex</c>)
/// are not listed, although the type would let somebody change one. Code the
/// compiler or a generator wrote is not read.</para>
/// </remarks>
public class StaticFieldAuditTests
{
    /// <summary><c>Type.Field</c>, and why every app in one process may share it.</summary>
    private static readonly Dictionary<string, string> Fields = new()
    {
        ["BoardVersion.Instance"] =
            "Its two counters only ever go up, and a share keeps an answer only while its counter has not moved, so a "
            + "write by another app ends a share or a tree early and it is read again, never a wrong answer. What it "
            + "holds for a save or a transaction is keyed on that app's own context.",
        ["FamilyGate.None"] =
            "The gate that folds nothing. It is built once over empty maps, what is not readonly on it is set only on "
            + "a gate ForAsync or WithPullsHonoured has just made, and no code adds to a map after a gate is built.",
        ["HatchRevisionMiddleware.LastReported"] =
            "It throttles the client revision drift warning, so one app's report can quiet another's for five "
            + "minutes. It decides one log line, and no header, answer or count reads it.",
    };

    [Fact]
    public void EveryFieldFound_IsListed()
    {
        var unlisted = Find(typeof(Program).Assembly).Where(k => !Fields.ContainsKey(k)).ToList();

        Assert.True(
            unlisted.Count == 0,
            "Hatch.Api has a static field that can change: " + string.Join(", ", unlisted)
            + ", which StaticFieldAuditTests.Fields does not list. Every app in one process shares it: write why they "
            + "all may, or move it onto a singleton the app registers, as ConnectionTimer's count is now.");
    }

    [Fact]
    public void EveryListedField_StillExists()
    {
        var found = Find(typeof(Program).Assembly);

        foreach (var field in Fields.Keys)
            Assert.True(found.Contains(field), $"{field} is listed and is no longer a static field that can change - take it off the list");
    }

    [Fact]
    public void EveryListedField_SaysWhy()
    {
        foreach (var (field, why) in Fields)
            Assert.True(why.Length > 40, $"{field} needs a sentence saying why every app in one process may share it");
    }

    [Fact]
    public void TheRule_ListsWhatCanChange_AndNothingElse()
    {
        var found = Find(
            typeof(StaticFieldAuditTests).Assembly,
            type => type == typeof(Fixtures) || type.DeclaringType == typeof(Fixtures));

        Assert.Equal(
            [
                "StaticFieldAuditTests.Fixtures.Concurrent",
                "StaticFieldAuditTests.Fixtures.Settable",
                "StaticFieldAuditTests.Fixtures.Singleton",
                "StaticFieldAuditTests.Fixtures.waiting",
            ],
            found);
    }

#pragma warning disable CS0169, CS0414, CS0649 // The fixtures are read by reflection alone.
    private static class Fixtures
    {
        private const int Constant = 1;
        private static long waiting;
        private static readonly string[] Table = ["a"];
        private static readonly Fixed Unchanging = new();
        private static readonly Counter Singleton = new();
        private static readonly ConcurrentDictionary<string, int> Concurrent = new();

        public static int Settable { get; set; }

        private sealed class Fixed
        {
            private readonly long count;
        }

        private class Counted
        {
            private long count;
        }

        private sealed class Counter : Counted;
    }
#pragma warning restore CS0169, CS0414, CS0649

    /// <summary>
    /// The key of every static field of <paramref name="assembly"/> the rule lists, in order: the type's name
    /// without its namespace, nested types joined by dots, then the field. An auto-property's backing field goes
    /// by the property. <paramref name="within"/> narrows the types read.
    /// </summary>
    private static List<string> Find(Assembly assembly, Func<Type, bool>? within = null) =>
        assembly.GetTypes()
            .Where(type => (within?.Invoke(type) ?? true) && !IsGenerated(type))
            .SelectMany(type => type
                .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(field => !field.IsLiteral && CanChange(field))
                .Select(field => $"{NameOf(type)}.{NameOf(field)}"))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static bool CanChange(FieldInfo field) =>
        !field.IsInitOnly
        || field.FieldType.Namespace == typeof(ConcurrentDictionary<,>).Namespace
        || HoldsAWritableField(field.FieldType, field.DeclaringType!.Assembly);

    /// <summary>
    /// Whether a class of <paramref name="assembly"/> has an instance field that is not <c>readonly</c>, on itself
    /// or on a base class that is also in the assembly.
    /// </summary>
    private static bool HoldsAWritableField(Type type, Assembly assembly)
    {
        for (var at = type; at is { IsClass: true } && at.Assembly == assembly; at = at.BaseType)
            if (at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Any(field => !field.IsInitOnly))
                return true;

        return false;
    }

    /// <summary>
    /// Whether the type, or one enclosing it, was written by the compiler or a generator: the lambda caches, the
    /// generated regular expressions, the OpenAPI comment cache. The type is asked and never the field, since a
    /// property's backing field is marked as the compiler's too.
    /// </summary>
    private static bool IsGenerated(Type type)
    {
        for (var at = type; at is not null; at = at.DeclaringType)
            if (at.GetCustomAttributesData().Any(a => a.AttributeType.Name is "CompilerGeneratedAttribute" or "GeneratedCodeAttribute"))
                return true;

        return false;
    }

    private static string NameOf(Type type) =>
        type.DeclaringType is { } outer ? $"{NameOf(outer)}.{type.Name}" : type.Name;

    private static string NameOf(FieldInfo field) =>
        field.Name.StartsWith('<') && field.Name.EndsWith(">k__BackingField", StringComparison.Ordinal)
            ? field.Name[1..field.Name.IndexOf('>')]
            : field.Name;
}
