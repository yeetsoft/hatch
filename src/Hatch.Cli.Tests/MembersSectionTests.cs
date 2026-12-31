using Hatch.Contracts;

namespace Hatch.Cli.Tests;

/// <summary>The section of a pull request's body a merge leaves on its ticket.</summary>
public sealed class MembersSectionTests
{
    private const string Heading = "## What members will see";

    [Theory]
    [InlineData("## What members will see")]
    [InlineData("## WHAT MEMBERS WILL SEE")]
    [InlineData("## What members will see   ")]
    public void The_heading_is_read_in_any_case_and_left_out(string heading)
    {
        Assert.Equal("One thing.", MembersSection.Read($"Summary.\n\n{heading}\n\nOne thing.\n"));
    }

    [Theory]
    [InlineData("### What members will see")]
    [InlineData("# What members will see")]
    [InlineData("##What members will see")]
    [InlineData("What members will see")]
    [InlineData("## What members will see next")]
    public void Only_that_level_2_heading_starts_the_section(string line)
    {
        Assert.Null(MembersSection.Read($"{line}\n\nOne thing."));
    }

    [Fact]
    public void The_first_heading_counts()
    {
        Assert.Equal("One.", MembersSection.Read($"{Heading}\nOne.\n{Heading}\nTwo."));
    }

    [Theory]
    [InlineData("```")]
    [InlineData("~~~")]
    public void A_heading_inside_a_fence_is_not_one(string fence)
    {
        Assert.Null(MembersSection.Read($"{fence}md\n{Heading}\nOne.\n{fence}"));
        Assert.Equal(
            $"Before.\n{fence}\n## Shown\n{fence}\nAfter.",
            MembersSection.Read($"{Heading}\nBefore.\n{fence}\n## Shown\n{fence}\nAfter.\n## Next"));
    }

    [Fact]
    public void A_shorter_run_does_not_close_a_fence()
    {
        Assert.Null(MembersSection.Read($"````\n```\n{Heading}\nOne.\n````"));
    }

    [Theory]
    [InlineData("# Next")]
    [InlineData("## Next")]
    [InlineData(PullRequestEnvelopeMarkers.Start)]
    [InlineData("🤖 Generated with [Claude Code](https://claude.com/claude-code)")]
    public void The_section_ends_there(string end)
    {
        Assert.Equal("One.", MembersSection.Read($"{Heading}\nOne.\n\n{end}\nTwo."));
    }

    [Fact]
    public void A_lower_heading_stays_in_the_section()
    {
        Assert.Equal("### Look for\nOne.", MembersSection.Read($"{Heading}\n### Look for\nOne."));
    }

    [Fact]
    public void A_fence_left_open_does_not_take_the_footer_and_the_envelope()
    {
        var body = $"{Heading}\n```\nOne.\n\n🤖 Generated with something\n\n{PullRequestEnvelopeMarkers.Start}\nx";

        Assert.Equal("```\nOne.", MembersSection.Read(body));
    }

    [Fact]
    public void Line_endings_become_LF_and_a_NUL_is_removed()
    {
        Assert.Equal("One.\nTwo.\nThree.", MembersSection.Read($"{Heading}\r\n\r\nOne.\r\nTw\0o.\rThree.\r\n\r\n## Next\r\n"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("## What members will see")]
    [InlineData("## What members will see\n\n \n## Next\nOne.")]
    [InlineData("## What members will see\n<!-- why -->\n\n<!--\nwhat improves\n-->")]
    [InlineData("## What members will see\n<!-- never closed")]
    public void Nothing_to_read_is_none(string? body)
    {
        Assert.Null(MembersSection.Read(body));
    }

    [Fact]
    public void Words_beside_an_HTML_comment_are_kept_whole()
    {
        Assert.Equal("<!-- why -->\nOne.", MembersSection.Read($"{Heading}\n<!-- why -->\nOne."));
    }

    [Fact]
    public void A_body_longer_than_a_forge_takes_is_none()
    {
        var body = $"{Heading}\n";

        Assert.NotNull(MembersSection.Read(body + new string('a', PullRequestEnvelopeWriter.GitHubBodyLimit - body.Length)));
        Assert.Null(MembersSection.Read(body + new string('a', PullRequestEnvelopeWriter.GitHubBodyLimit)));
    }

    [Fact]
    public void A_section_at_the_limit_is_not_cut()
    {
        var section = new string('a', MembersSection.CommentLimit);

        Assert.Equal(section, MembersSection.Cut(section));
    }

    [Fact]
    public void A_longer_one_is_cut_and_says_where_the_rest_is()
    {
        var kept = new string('a', MembersSection.CommentLimit);

        Assert.Equal($"{kept}\n\n{MembersSection.CutNote}", MembersSection.Cut(kept + "b"));
    }

    [Fact]
    public void A_cut_does_not_split_an_emoji_on_the_last_character()
    {
        var kept = new string('a', MembersSection.CommentLimit - 1);

        Assert.Equal($"{kept}\n\n{MembersSection.CutNote}", MembersSection.Cut(kept + "🤖 more"));
    }

    [Fact]
    public void A_fence_the_cut_leaves_open_is_closed_before_the_note()
    {
        var cut = MembersSection.Cut("```\n" + new string('a', MembersSection.CommentLimit));

        Assert.EndsWith($"a\n```\n\n{MembersSection.CutNote}", cut);
    }

    [Theory]
    [InlineData("Intro.\r\n\r\nOne.  \r\nTwo.\r\nEnd.", true)]
    [InlineData("One.\nTwo, mostly.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_text_holds_the_section_word_for_word_whatever_ends_its_lines(string? text, bool holds)
    {
        Assert.Equal(holds, MembersSection.IsIn("One. \nTwo.", text));
    }
}
