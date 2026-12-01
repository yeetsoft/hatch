using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// The draft ambition's title and description - pure and synchronous, so every case
/// here is hand-built values and no database.
/// </summary>
public class AmbitionShapeTests
{
    private static readonly Guid ImageId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid VideoId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    // ---- Title ----

    [Fact]
    public void Title_IsTheFirstLineOfTheWords_OnOneLine()
    {
        Assert.Equal("a board for ideas", AmbitionShape.Title("a board for ideas\nand a second line\r\nand a third"));
        Assert.Equal("a board for ideas", AmbitionShape.Title("   a   board\tfor ideas   \nmore"));
    }

    [Fact]
    public void Title_SkipsLeadingBlankLines()
    {
        Assert.Equal("the real first line", AmbitionShape.Title("\n  \r\n\nthe real first line\nnext"));
    }

    [Fact]
    public void Title_IsCutToTheTitleLength()
    {
        var title = AmbitionShape.Title(new string('a', EfHatchIssue.MaxTitleLength + 50) + "\nsecond");

        Assert.Equal(EfHatchIssue.MaxTitleLength, title.Length);
    }

    [Fact]
    public void Title_NeverCutsThroughASurrogatePair()
    {
        var words = new string('a', EfHatchIssue.MaxTitleLength - 1) + "\U0001F600" + "tail";

        var title = AmbitionShape.Title(words);

        Assert.Equal(EfHatchIssue.MaxTitleLength - 1, title.Length);
        Assert.False(char.IsHighSurrogate(title[^1]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n \r\n ")]
    public void Title_WithNoWords_IsDraftAmbition(string? words)
    {
        Assert.Equal("Draft ambition", AmbitionShape.Title(words));
    }

    [Fact]
    public void Title_CarriesNoPrefix()
    {
        Assert.DoesNotContain(":", AmbitionShape.Title("a board for ideas"));
    }

    // ---- Description ----

    [Fact]
    public void Description_IsTheWordsAsTyped_WithNoSentenceHeadingOrQuoteOfTheBoards()
    {
        var text = AmbitionShape.Describe("  first line\n\nthird line  ", []);

        Assert.Equal("first line\n\nthird line", text);
        Assert.DoesNotContain("draft", text);
        Assert.DoesNotContain("##", text);
        Assert.DoesNotContain(">", text);
    }

    [Fact]
    public void Description_WithNoWordsAndNoFiles_IsEmpty()
    {
        Assert.Equal("", AmbitionShape.Describe(null, []));
        Assert.Equal("", AmbitionShape.Describe("   ", []));
    }

    [Fact]
    public void Description_WithOnlyFiles_IsTheLinksAlone()
    {
        var text = AmbitionShape.Describe(null, [new ShapeFile(ImageId, "a.png", "image/png")]);

        Assert.Equal($"![a.png](/api/images/{ImageId})", text);
    }

    [Fact]
    public void Description_LinksAnImageAsAnImage_AndAVideoAsALink_AfterTheWords()
    {
        var text = AmbitionShape.Describe("words",
        [
            new ShapeFile(ImageId, "sketch.png", "image/png"),
            new ShapeFile(VideoId, "walkthrough.mp4", "video/mp4"),
        ]);

        Assert.Equal(
            $"words\n\n![sketch.png](/api/images/{ImageId})\n\n[walkthrough.mp4](/api/attachments/{VideoId})", text);
    }

    [Fact]
    public void Description_EscapesBracketsAndBackslashesInAFileName_AndNamesANamelessOne()
    {
        var text = AmbitionShape.Describe(null,
        [
            new ShapeFile(ImageId, @"a[1]\b.png", "image/png"),
            new ShapeFile(VideoId, "", "video/mp4"),
        ]);

        Assert.Contains($@"![a\[1\]\\b.png](/api/images/{ImageId})", text);
        Assert.Contains($"[attachment](/api/attachments/{VideoId})", text);
    }

    [Fact]
    public void Description_CopiesNoDreamIn()
    {
        // The text takes no dream at all: they are recorded on the issue instead.
        Assert.DoesNotContain("dream", AmbitionShape.Describe("words", []), StringComparison.OrdinalIgnoreCase);
    }
}
