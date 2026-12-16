using System.Text;
using System.Text.RegularExpressions;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What keeps <see cref="HatchDatabase"/>'s scratch databases one per class,
/// with no Postgres: a database is named for the <i>file</i> that asks for it,
/// so a file whose two classes both reach the database would have them share
/// one and truncate each other's rows mid-test - the failure the one shared
/// collection used to prevent. A file with two classes where only one reaches
/// the database is fine.
/// </summary>
public partial class HatchDatabaseKeyTests
{
    [Fact]
    public void NoFileHoldsTwoClassesThatReachTheDatabase()
    {
        var project = Path.Combine(MinimalDatabases.RepositoryRoot(), "src", "Hatch.Api.Tests");
        var sep = Path.DirectorySeparatorChar;

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}bin{sep}")) continue;

            var reaching = TypesThatReachTheDatabase(File.ReadAllText(file));
            if (reaching.Count > 1)
                offenders.Add($"{Path.GetRelativePath(project, file)}: {string.Join(", ", reaching)}");
        }

        Assert.True(offenders.Count == 0,
            "A scratch database is named for the file that asks for it, so two classes in one file would share one. "
            + "Move one into a file of its own:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void TheCheck_SeesTwoClassesThatCallTheDatabase_AndLeavesOneThatDoesNot()
    {
        const string both = """
            namespace X;
            public class A { void F() => HatchDatabase.PrepareAsync(); }
            public class B { void G() => ReadCostSeed.SeedAsync(null, default); }
            """;
        const string one = """
            namespace X;
            public class A { void F() => HatchDatabase.PrepareAsync(); }
            // PrepareAsync( named in a comment is not a call
            internal sealed record B(int Id)
            {
                // HatchDatabase.PrepareAsync() in a comment
            }
            """;

        Assert.Equal(["A", "B"], TypesThatReachTheDatabase(both));
        Assert.Equal(["A"], TypesThatReachTheDatabase(one));
    }

    [Fact]
    public void TheName_IsShortEnough_Stable_AndTellsPathsApart()
    {
        var a = HatchDatabase.ScratchName("hatch_test", "/repo/src/Hatch.Api.Tests/Hatch/ParentPullsTests.cs");
        var again = HatchDatabase.ScratchName("hatch_test", "/repo/src/Hatch.Api.Tests/Hatch/ParentPullsTests.cs");
        var sameFileElsewhere = HatchDatabase.ScratchName("hatch_test", "/repo/src/Hatch.Api.Tests/Chat/ParentPullsTests.cs");
        var windows = HatchDatabase.ScratchName("hatch_test", @"C:\git\hatch\src\Hatch.Api.Tests\Hatch\ParentPullsTests.cs");

        Assert.Equal(a, again);
        Assert.NotEqual(a, sameFileElsewhere);
        Assert.NotEqual(a, windows);
        Assert.StartsWith("hatch_test_cls_ParentPullsTests_", a);

        foreach (var name in new[] { a, sameFileElsewhere, windows })
            Assert.True(Encoding.UTF8.GetByteCount(name) <= HatchDatabase.MaxNameBytes, name);
    }

    [Fact]
    public void TheName_OfAVeryLongFile_StaysUnderTheLimit_AndKeepsTheHash()
    {
        var one = HatchDatabase.ScratchName("hatch_test", "/r/" + new string('a', 120) + "One.cs");
        var two = HatchDatabase.ScratchName("hatch_test", "/r/" + new string('a', 120) + "Two.cs");

        Assert.True(Encoding.UTF8.GetByteCount(one) <= HatchDatabase.MaxNameBytes, one);
        Assert.NotEqual(one, two);
    }

    [Fact]
    public void TheName_OfADatabaseTooLongToHangOneOff_IsRefusedRatherThanTruncatedBySomeoneElse()
    {
        Assert.Throws<InvalidOperationException>(() => HatchDatabase.ScratchName(new string('d', 60), "/r/AnyTests.cs"));
    }

    /// <summary>
    /// The top-level types in <paramref name="source"/> whose bodies call
    /// <c>PrepareAsync(</c> or <c>ReadCostSeed.SeedAsync</c>. A type runs from its
    /// declaration at the left margin to the next one; comment lines are not read.
    /// </summary>
    private static List<string> TypesThatReachTheDatabase(string source)
    {
        var declarations = TopLevelType().Matches(source);
        var reaching = new List<string>();

        for (var i = 0; i < declarations.Count; i++)
        {
            var start = declarations[i].Index;
            var end = i + 1 < declarations.Count ? declarations[i + 1].Index : source.Length;

            var body = string.Join('\n', source[start..end].Split('\n')
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

            if (body.Contains("PrepareAsync(", StringComparison.Ordinal) || body.Contains("ReadCostSeed.SeedAsync", StringComparison.Ordinal))
                reaching.Add(declarations[i].Groups["name"].Value);
        }

        return reaching;
    }

    [GeneratedRegex(@"^(?:(?:public|internal|private|file|sealed|static|abstract|partial|readonly|unsafe)\s+)*(?:class|record|struct|interface)\s+(?<name>\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();
}
