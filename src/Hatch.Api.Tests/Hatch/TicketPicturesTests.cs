using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// Which pictures a ticket has. The sample and its expected list are the same,
/// line for line, as <c>lib/ticketPictures.test.ts</c> pins in the browser:
/// change one and change the other.
/// </summary>
public class TicketPicturesTests
{
    private const string Id = "00000000-0000-4000-8000-0000000000";

    private static readonly string Specification = string.Join('\n',
        $"Intro ![Board](/api/images/{Id}01) and [Card](https://hatch.example/api/images/{Id}02).",
        $"![](/api/images/{Id}03)",
        $"![Board again](/api/images/{Id}01)",
        "![Upper](/api/images/0000000A-0000-4000-8000-00000000000B?w=400)",
        $"[report.pdf](/api/attachments/{Id}99) and bare /api/images/{Id}98");

    private static readonly string Description = string.Join('\n',
        $"![Again](/api/images/{Id}02)",
        $"![Titled](/api/images/{Id}04 \"a title\")",
        $"![a \\[b\\]](/api/images/{Id}05#top)",
        $"![](/api/images/{Id}06)",
        $"![](/api/images/{Id}07)",
        $"![](/api/images/{Id}08)",
        $"![](/api/images/{Id}09)",
        $"![](/api/images/{Id}10)",
        $"![](/api/images/{Id}11)",
        $"![thirteenth](/api/images/{Id}12)");

    [Fact]
    public void TheSample_GivesThePinnedList() =>
        Assert.Equal(
            [
                new PictureDto($"{Id}01", "Board"),
                new PictureDto($"{Id}02", "Card"),
                new PictureDto($"{Id}03", "Picture 3"),
                new PictureDto("0000000a-0000-4000-8000-00000000000b", "Upper"),
                new PictureDto($"{Id}04", "Titled"),
                new PictureDto($"{Id}05", "a [b]"),
                new PictureDto($"{Id}06", "Picture 7"),
                new PictureDto($"{Id}07", "Picture 8"),
                new PictureDto($"{Id}08", "Picture 9"),
                new PictureDto($"{Id}09", "Picture 10"),
                new PictureDto($"{Id}10", "Picture 11"),
                new PictureDto($"{Id}11", "Picture 12"),
            ],
            TicketPictures.Of(Specification, Description));

    [Fact]
    public void NoText_IsNoPicture()
    {
        Assert.Empty(TicketPictures.Of(null, null));
        Assert.Empty(TicketPictures.Of("", "words, and a [link](/issues/AER-1)"));
    }
}
