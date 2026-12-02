using System.Diagnostics;
using System.Text;

namespace Hatch.Cli.Tests;

/// <summary>The routine that compares two texts, word by word.</summary>
public sealed class TextChangeTests
{
    private static string Lines(params string[] lines) => string.Join('\n', lines);

    [Fact]
    public void One_word_replaced_is_one_removed_and_one_added_word()
    {
        var change = TextChange.Compare("Make the button blue.", "Make the button green.");

        Assert.Equal(["Make the button [-blue.-] {+green.+}"], change);
    }

    [Fact]
    public void Neighbouring_removed_words_and_added_words_each_share_one_mark()
    {
        var change = TextChange.Compare("one two three four", "one 2 3 four");

        Assert.Equal(["one [-two three-] {+2 3+} four"], change);
    }

    [Fact]
    public void A_paragraph_added_is_every_line_of_it_added()
    {
        var before = Lines("First.", "", "Last.");
        var after = Lines("First.", "", "A new line.", "And another.", "", "Last.");

        var change = TextChange.Compare(before, after);

        Assert.Equal(["First.", "{+A new line.+}", "{+And another.+}", "Last."], change);
    }

    [Fact]
    public void A_paragraph_removed_is_every_line_of_it_removed()
    {
        var before = Lines("First.", "", "Gone one.", "Gone two.", "", "Last.");
        var after = Lines("First.", "", "Last.");

        var change = TextChange.Compare(before, after);

        Assert.Equal(["First.", "[-Gone one.-]", "[-Gone two.-]", "Last."], change);
    }

    [Fact]
    public void Two_changes_far_apart_leave_out_and_count_the_unchanged_lines_between_them()
    {
        var before = Lines(Enumerable.Range(1, 20).Select(i => $"line {i}").ToArray());
        var after = Lines(Enumerable.Range(1, 20).Select(i => i is 2 or 19 ? $"line {i} changed" : $"line {i}").ToArray());

        var change = TextChange.Compare(before, after)!;

        Assert.Equal(
        [
            "line 1",
            "line 2 {+changed+}",
            "line 3", "line 4", "line 5",
            "... 10 unchanged lines left out ...",
            "line 16", "line 17", "line 18",
            "line 19 {+changed+}",
            "line 20",
        ], change);
    }

    [Fact]
    public void Unchanged_lines_left_out_at_either_end_are_counted_too()
    {
        var before = Lines(Enumerable.Range(1, 20).Select(i => $"line {i}").ToArray());
        var after = Lines(Enumerable.Range(1, 20).Select(i => i == 10 ? "line ten" : $"line {i}").ToArray());

        var change = TextChange.Compare(before, after)!;

        Assert.Equal("... 6 unchanged lines left out ...", change[0]);
        Assert.Equal("... 7 unchanged lines left out ...", change[^1]);
        Assert.Contains("[-10-] {+ten+}", change[4]);
    }

    [Fact]
    public void One_unchanged_line_left_out_is_said_in_the_singular()
    {
        var before = Lines("a", "b", "c", "d", "e", "f", "g", "h", "i");
        var after = Lines("A", "b", "c", "d", "e", "f", "g", "h", "I");

        Assert.Contains("... 1 unchanged line left out ...", TextChange.Compare(before, after)!);
    }

    [Fact]
    public void A_change_in_spacing_alone_is_no_change()
    {
        Assert.Null(TextChange.Compare("one two\n\nthree", "one   two\n\n\n\nthree  \n"));
        Assert.Null(TextChange.Compare("one two three", "one\ntwo\nthree"));
        Assert.Null(TextChange.Compare("  indented\tword", "indented word"));
    }

    [Fact]
    public void Carriage_return_and_line_feed_read_the_same_as_line_feed()
    {
        Assert.Null(TextChange.Compare("one\r\ntwo\r\nthree", "one\ntwo\nthree"));

        var change = TextChange.Compare("one\r\ntwo\r\nthree", "one\ntwo changed\nthree");

        Assert.Equal(["one", "two {+changed+}", "three"], change);
    }

    [Fact]
    public void Two_empty_texts_are_no_change()
    {
        Assert.Null(TextChange.Compare("", ""));
        Assert.Null(TextChange.Compare("", " \r\n\t"));
    }

    [Fact]
    public void A_text_that_was_empty_before_reads_as_all_added()
    {
        var change = TextChange.Compare("", Lines("One thing.", "", "Another thing."));

        Assert.Equal(["{+One thing.+}", "{+Another thing.+}"], change);
    }

    [Fact]
    public void A_text_that_is_empty_now_reads_as_all_removed()
    {
        var change = TextChange.Compare(Lines("One thing.", "", "Another thing."), "");

        Assert.Equal(["[-One thing.-]", "[-Another thing.-]"], change);
    }

    [Fact]
    public void Words_outside_ascii_are_compared_whole()
    {
        var change = TextChange.Compare("Le café est ouvert 日本語 テスト", "Le café est fermé 日本語 テスト 🙂");

        Assert.Equal(["Le café est [-ouvert-] {+fermé+} 日本語 テスト {+🙂+}"], change);
    }

    [Fact]
    public void A_no_break_space_is_spacing_not_a_word()
    {
        Assert.Null(TextChange.Compare("one two", "one two"));
    }

    [Fact]
    public void The_context_kept_around_a_change_can_be_set()
    {
        var before = Lines("a", "b", "c", "d", "e");
        var after = Lines("a", "b", "C", "d", "e");

        Assert.Equal(
            ["... 2 unchanged lines left out ...", "[-c-] {+C+}", "... 2 unchanged lines left out ..."],
            TextChange.Compare(before, after, context: 0));
    }

    [Fact]
    public void Two_texts_of_200000_characters_that_differ_throughout_compare_inside_five_seconds()
    {
        var before = Text("old", lines: 4000, wordsPerLine: 5);
        var after = Text("new", lines: 4000, wordsPerLine: 5);
        Assert.InRange(before.Length, 190_000, 210_000);

        var clock = Stopwatch.StartNew();
        var change = TextChange.Compare(before, after);
        clock.Stop();

        Assert.NotNull(change);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    [Fact]
    public void Two_single_line_texts_of_200000_characters_that_differ_throughout_compare_inside_five_seconds()
    {
        var before = Text("old", lines: 1, wordsPerLine: 20_000);
        var after = Text("new", lines: 1, wordsPerLine: 20_000);
        Assert.InRange(before.Length, 190_000, 210_000);

        var clock = Stopwatch.StartNew();
        var change = TextChange.Compare(before, after);
        clock.Stop();

        Assert.NotNull(change);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    [Fact]
    public void A_small_edit_in_a_text_of_200000_characters_is_found_and_fast()
    {
        var before = Text("same", lines: 4000, wordsPerLine: 5);
        var after = before.Replace("same2000w3", "edited", StringComparison.Ordinal);

        var clock = Stopwatch.StartNew();
        var change = TextChange.Compare(before, after)!;
        clock.Stop();

        Assert.Contains(change, l => l.Contains("[-same2000w3-] {+edited+}", StringComparison.Ordinal));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    private static string Text(string stem, int lines, int wordsPerLine)
    {
        var text = new StringBuilder();
        for (var l = 0; l < lines; l++)
        {
            if (l > 0) text.Append('\n');
            for (var w = 0; w < wordsPerLine; w++)
            {
                if (w > 0) text.Append(' ');
                text.Append(stem).Append(l).Append('w').Append(w);
            }
        }

        return text.ToString();
    }
}
