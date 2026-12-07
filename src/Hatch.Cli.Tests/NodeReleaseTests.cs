namespace Hatch.Cli.Tests;

/// <summary><see cref="NodeRelease"/>: which release a request means, out of the vendor's index text.</summary>
public sealed class NodeReleaseTests
{
    // Newest first, the way nodejs.org lists them, with a prerelease on top and 22.10 beside 22.9.
    private const string Index = """
        [
          {"version":"v27.0.0-alpha.0.1.1","lts":false},
          {"version":"v26.1.0","lts":false},
          {"version":"v24.2.0","lts":"Krypton"},
          {"version":"v24.1.0","lts":"Krypton"},
          {"version":"v22.10.0","lts":"Jod"},
          {"version":"v22.9.1","lts":"Jod"},
          {"version":"v22.9.0","lts":"Jod"},
          {"version":"v22.1.3","lts":"Jod"},
          {"version":"v22.1.0","lts":"Jod"},
          {"version":"v22.0.0","lts":"Jod"},
          {"version":"v21.7.3","lts":false}
        ]
        """;

    [Theory]
    [InlineData("22", "22.10.0")]
    [InlineData("22.1", "22.1.3")]
    [InlineData("22.9", "22.9.1")]
    [InlineData("26", "26.1.0")]
    [InlineData("21.7", "21.7.3")]
    public void A_channel_gets_its_highest_release_compared_as_numbers(string wanted, string expected)
    {
        Assert.Equal(expected, NodeRelease.Choose(Index, wanted));
    }

    [Fact]
    public void A_bare_request_gets_the_newest_long_term_support_release()
    {
        Assert.Equal("24.2.0", NodeRelease.Choose(Index, null));
    }

    [Fact]
    public void A_prerelease_is_never_chosen()
    {
        Assert.Null(NodeRelease.Choose(Index, "27"));
    }

    [Theory]
    [InlineData("23")]
    [InlineData("22.2")]
    public void A_channel_the_index_does_not_hold_is_null(string wanted)
    {
        Assert.Null(NodeRelease.Choose(Index, wanted));
    }

    [Fact]
    public void An_index_with_no_long_term_support_release_gives_null_for_a_bare_request()
    {
        Assert.Null(NodeRelease.Choose("""[{"version":"v26.1.0","lts":false}]""", null));
    }

    [Theory]
    [InlineData("22.1.0", true)]
    [InlineData("22.1", false)]
    [InlineData("22", false)]
    public void Only_three_components_are_exact(string version, bool exact)
    {
        Assert.Equal(exact, NodeRelease.IsExact(version));
    }

    [Theory]
    [InlineData("linux", "x64", "node-v22.1.0-linux-x64.tar.gz")]
    [InlineData("macos", "arm64", "node-v22.1.0-darwin-arm64.tar.gz")]
    [InlineData("windows", "x64", "node-v22.1.0-win-x64.zip")]
    public void The_archive_is_named_for_the_platform(string os, string arch, string expected)
    {
        Assert.Equal(expected, NodeRelease.ArchiveName("22.1.0", os, arch));
    }

    [Fact]
    public void An_operating_system_with_no_build_has_no_archive_name()
    {
        Assert.Null(NodeRelease.ArchiveName("22.1.0", "plan9", "x64"));
    }

    [Fact]
    public void The_checksum_is_the_one_on_the_files_own_line()
    {
        const string list = """
            aaaa  node-v22.1.0-linux-arm64.tar.gz
            bbbb  node-v22.1.0-linux-x64.tar.gz
            cccc  node-v22.1.0-win-x64.zip
            """;

        Assert.Equal("bbbb", NodeRelease.Checksum(list, "node-v22.1.0-linux-x64.tar.gz"));
        Assert.Null(NodeRelease.Checksum(list, "node-v22.1.0-darwin-x64.tar.gz"));
    }
}
