using System.Globalization;
using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A person asked about a clash picks which value to keep: their own (<c>"mine"</c>) or the other one (<c>"theirs"</c>).
/// Keeping their own writes it, as long as the field still holds what the clash named; keeping the other leaves the field
/// alone. Either way, a comment goes on the todo naming the value not kept, whose it was and when it was made.
/// </summary>
public class TodoChangePickTests
{
    [Fact]
    public async Task TheWalk_MineOnOneField_TheirsOnAnother_WithTheRightCommentAuthorNamesTimeAndValue()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();

        var maryTitleAt = TodoTestClock.Now.AddHours(-2);
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A", maryTitleAt)), "TODO-1");

        var titleClashId = Guid.NewGuid();
        var titleClash = Assert.Single(await Send(joe, new
        {
            id = titleClashId, kind = "edit", todo = "TODO-1", happenedAt = TodoTestClock.Now.AddMinutes(-30).ToString("O"),
            fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", titleClash.Outcome);

        var joeNotesAt = TodoTestClock.Now.AddMinutes(-20);
        var notesClashId = Guid.NewGuid();
        var notesClash = Assert.Single(await Send(joe, new
        {
            id = notesClashId, kind = "edit", todo = "TODO-1", happenedAt = joeNotesAt.ToString("O"),
            fields = new { description = new { was = (string?)null, to = "notes J" } },
        }));
        Assert.Equal("written", notesClash.Outcome);

        // Mary takes the notes too, after Joe's send: her change is the one held.
        var maryNotesAt = TodoTestClock.Now.AddMinutes(-10);
        var maryNotesClashId = Guid.NewGuid();
        var maryNotesClash = Assert.Single(await Send(mary, new
        {
            id = maryNotesClashId, kind = "edit", todo = "TODO-1", happenedAt = maryNotesAt.ToString("O"),
            fields = new { description = new { was = (string?)null, to = "notes M" } },
        }));
        Assert.Equal("clash", maryNotesClash.Outcome);

        // Joe keeps his own title - it still holds what the clash named, so it is written.
        Written(await Send(joe, Pick(titleClashId, "title", "mine")), "TODO-1");
        Assert.Equal("Sweep J", (await w.RowAsync("TODO-1")).Title);

        var titleComment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal("Joe", titleComment.Author);
        Assert.Equal($"Mary's title, set {Formatted(maryTitleAt)}, was not kept:\n\nSweep A", titleComment.Body);

        // Mary keeps her own notes.
        Written(await Send(mary, Pick(maryNotesClashId, "description", "mine")), "TODO-1");
        Assert.Equal("notes M", (await w.RowAsync("TODO-1")).Description);

        var comments = await w.CommentsAsync("TODO-1");
        Assert.Equal(2, comments.Count);
        var notesComment = comments[1];
        Assert.Equal("Mary", notesComment.Author);
        Assert.Equal($"Joe's notes, set {Formatted(joeNotesAt)}, was not kept:\n\nnotes J", notesComment.Body);

        Assert.Equal(2, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.Retitled));
        Assert.Equal(2, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.Redescribed));
    }

    [Fact]
    public async Task Theirs_LeavesTheFieldAlone_AndNamesTheSendersOwnValueAndWhenTheySentIt()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var sentAt = TodoTestClock.Now.AddMinutes(-5);
        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new
        {
            id = clashId, kind = "edit", todo = "TODO-1", happenedAt = sentAt.ToString("O"),
            fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", clash.Outcome);

        Written(await Send(joe, Pick(clashId, "title", "theirs")), "TODO-1");
        Assert.Equal("Sweep A", (await w.RowAsync("TODO-1")).Title);

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal("Joe", comment.Author);
        Assert.Equal($"Joe's title, set {Formatted(sentAt)}, was not kept:\n\nSweep J", comment.Body);
        Assert.Equal(1, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.Retitled));
    }

    [Fact]
    public async Task AFieldChangedAgain_GivesANewClash_AndNoComment_AndItsResendRepeatsIt_AndItCanItselfBePicked()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new
        {
            id = clashId, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", clash.Outcome);

        // The field moves on again before Joe picks.
        Written(await Send(mary, Edit("title", "Sweep A", "Sweep B")), "TODO-1");

        var pickId = Guid.NewGuid();
        var picked = Assert.Single(await Send(joe, new { id = pickId, kind = "pick", change = clashId, field = "title", keep = "mine" }));
        Assert.Equal("clash", picked.Outcome);
        Assert.Equal("TODO-1", picked.Key);

        var held = Assert.Single(picked.Held!);
        Assert.Equal("title", held.Field);
        Assert.Equal("\"Sweep J\"", held.Sent!.Value.GetRawText());
        Assert.Equal("\"Sweep B\"", held.Now!.Value.GetRawText());
        Assert.Equal("Mary", held.By);

        Assert.Empty(await w.CommentsAsync("TODO-1"));
        Assert.Equal("Sweep B", (await w.RowAsync("TODO-1")).Title);

        // Sent again, it is the same clash and is not judged a second time.
        var again = Assert.Single(await Send(joe, new { id = pickId, kind = "pick", change = clashId, field = "title", keep = "mine" }));
        Assert.Equal("clash", again.Outcome);
        Assert.Equal("title", Assert.Single(again.Held!).Field);
        Assert.Empty(await w.CommentsAsync("TODO-1"));

        // That new clash is itself a held change, pickable by the first pick's own id.
        Written(await Send(joe, new { id = Guid.NewGuid(), kind = "pick", change = pickId, field = "title", keep = "theirs" }), "TODO-1");
        Assert.Equal("Sweep B", (await w.RowAsync("TODO-1")).Title);
        Assert.Single(await w.CommentsAsync("TODO-1"));
    }

    [Fact]
    public async Task AFieldThatAlreadyHoldsTheSendersOwnValue_IsKeptWithNoWrite_ButStillComments()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        var firstAt = TodoTestClock.Now.AddHours(-3);
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A", firstAt)), "TODO-1");

        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new
        {
            id = clashId, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", clash.Outcome);

        // Somebody else has since written exactly what Joe wanted.
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { to = "Sweep J" } },
        }), "TODO-1");
        var events = (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.Retitled);

        Written(await Send(joe, Pick(clashId, "title", "mine")), "TODO-1");

        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.Retitled));
        Assert.Equal("Sweep J", (await w.RowAsync("TODO-1")).Title);

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal($"Mary's title, set {Formatted(firstAt)}, was not kept:\n\nSweep A", comment.Body);
    }

    [Fact]
    public async Task ASecondPickWithANewId_AndAResendOfTheFirst_AreBothAlreadyWritten_WithNoSecondComment()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new
        {
            id = clashId, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", clash.Outcome);

        var firstPickId = Guid.NewGuid();
        Written(await Send(joe, new { id = firstPickId, kind = "pick", change = clashId, field = "title", keep = "mine" }), "TODO-1");
        Assert.Equal("Sweep J", (await w.RowAsync("TODO-1")).Title);
        var commentsAfterFirst = (await w.CommentsAsync("TODO-1")).Count;

        // A resend of the first pick's own id.
        var resend = Assert.Single(await Send(joe, new { id = firstPickId, kind = "pick", change = clashId, field = "title", keep = "mine" }));
        Assert.Equal("already_written", resend.Outcome);
        Assert.Equal("TODO-1", resend.Key);

        // A second pick, under a new id, of the same clash and the same field.
        var second = Assert.Single(await Send(joe, Pick(clashId, "title", "theirs")));
        Assert.Equal("already_written", second.Outcome);

        Assert.Equal("Sweep J", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal(commentsAfterFirst, (await w.CommentsAsync("TODO-1")).Count);
        Assert.Equal(2, (await w.RecordsAsync()).Count(r => r.Kind == "pick"));
    }

    [Fact]
    public async Task Refusals_AnotherSendersChange_AnUnknownId_AFieldNotHeld_AndABadKeep()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();

        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");
        var joeClashId = Guid.NewGuid();
        var joeClash = Assert.Single(await Send(joe, new
        {
            id = joeClashId, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep J" } },
        }));
        Assert.Equal("clash", joeClash.Outcome);

        Written(await Send(joe, Edit("description", null, "joe's notes")), "TODO-1");
        var maryClashId = Guid.NewGuid();
        var maryClash = Assert.Single(await Send(mary, new
        {
            id = maryClashId, kind = "edit", todo = "TODO-1", fields = new { description = new { was = (string?)null, to = "mary's notes" } },
        }));
        Assert.Equal("clash", maryClash.Outcome);

        var results = await Send(joe,
            Pick(maryClashId, "description", "mine"), // another sender's held change
            Pick(Guid.NewGuid(), "title", "mine"), // an unknown id
            Pick(joeClashId, "description", "mine"), // a field that change did not hold
            Pick(joeClashId, "title", "sideways")); // a bad keep

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.Contains("no held change", results[0].Reason);
        Assert.Contains("no held change", results[1].Reason);
        Assert.Contains("no held change", results[2].Reason);
        Assert.Contains("\"mine\" or \"theirs\"", results[3].Reason);

        Assert.Equal("Sweep A", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal("joe's notes", (await w.RowAsync("TODO-1")).Description);
        Assert.Empty(await w.CommentsAsync("TODO-1"));
    }

    [Fact]
    public async Task ATheirsPick_WhoseSentValueIsOver100000Characters_GivesTwoCommentsThatRejoinToTheValue()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, Edit("description", null, "short")), "TODO-1");

        var longValue = new string('x', EfHatchComment.MaxBodyLength + 500);
        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new
        {
            id = clashId, kind = "edit", todo = "TODO-1", fields = new { description = new { was = (string?)null, to = longValue } },
        }));
        Assert.Equal("clash", clash.Outcome);

        Written(await Send(joe, Pick(clashId, "description", "theirs")), "TODO-1");
        Assert.Equal("short", (await w.RowAsync("TODO-1")).Description);

        var comments = await w.CommentsAsync("TODO-1");
        Assert.Equal(2, comments.Count);
        Assert.True(comments[0].Body.Length <= EfHatchComment.MaxBodyLength);
        Assert.True(comments[1].Body.Length <= EfHatchComment.MaxBodyLength);
        Assert.StartsWith("(continued)\n\n", comments[1].Body);

        var seam = comments[0].Body.IndexOf("\n\n", StringComparison.Ordinal);
        var rejoined = comments[0].Body[(seam + 2)..] + comments[1].Body["(continued)\n\n".Length..];
        Assert.Equal(longValue, rejoined);
    }

    [Fact]
    public async Task AStateClash_IsPicked()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = "open" }), "TODO-1");

        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, new { id = clashId, kind = "state", todo = "TODO-1", state = "dropped", was = "open" }));
        Assert.Equal("clash", clash.Outcome);
        Assert.Equal(w.Done.Id, (await w.RowAsync("TODO-1")).StatusId);

        Written(await Send(joe, Pick(clashId, "state", "mine")), "TODO-1");
        Assert.Equal(w.Parked.Id, (await w.RowAsync("TODO-1")).StatusId);

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal("Joe", comment.Author);
        Assert.StartsWith("Mary's state, set ", comment.Body);
        Assert.EndsWith("\n\ndone", comment.Body);
    }

    [Fact]
    public async Task ALeftOutOfReportClash_IsPicked_OnEitherSide()
    {
        var (w, mary, joe) = await WorldWithATodoAndJoeAsync();
        Written(await Send(mary, Edit("leftOutOfReport", false, true)), "TODO-1");

        var clashId = Guid.NewGuid();
        var clash = Assert.Single(await Send(joe, Edit("leftOutOfReport", false, false, id: clashId)));
        Assert.Equal("clash", clash.Outcome);
        Assert.Equal("leftOutOfReport", Assert.Single(clash.Held!).Field);
        Assert.True((await w.RowAsync("TODO-1")).LeftOutOfReport);

        // Joe keeps his own: it still holds what the clash named, so it is written.
        Written(await Send(joe, Pick(clashId, "leftOutOfReport", "mine")), "TODO-1");
        Assert.False((await w.RowAsync("TODO-1")).LeftOutOfReport);
        Assert.Equal(2, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged));

        var comment = Assert.Single(await w.CommentsAsync("TODO-1"));
        Assert.Equal("Joe", comment.Author);
        Assert.EndsWith("\n\ntrue", comment.Body);

        // And the other side: Mary's send is held, and she lets Joe's stand.
        var maryId = Guid.NewGuid();
        var held = Assert.Single(await Send(mary, Edit("leftOutOfReport", true, true, id: maryId)));
        Assert.Equal("clash", held.Outcome);
        Written(await Send(mary, Pick(maryId, "leftOutOfReport", "theirs")), "TODO-1");
        Assert.False((await w.RowAsync("TODO-1")).LeftOutOfReport);
        Assert.Equal(2, (await w.EventsAsync("TODO-1")).Count(e => e.Kind == EfHatchIssueEvent.LeftOutOfReportChanged));
    }

    // ---- Helpers ----

    private static async Task<(TodoWorld World, TodoSession Mary, TodoSession Joe)> WorldWithATodoAndJoeAsync()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var joe = await w.OpenAsync(w.Joe);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" },
            happenedAt = TodoTestClock.Now.AddDays(-1).ToString("O"),
        }), "TODO-1");
        return (w, mary, joe);
    }

    private static object Edit(string field, object? was, object? to, DateTimeOffset? happenedAt = null, Guid? id = null) => new
    {
        id = id ?? Guid.NewGuid(), kind = "edit", todo = "TODO-1",
        fields = new Dictionary<string, object?> { [field] = new Dictionary<string, object?> { ["was"] = was, ["to"] = to } },
        happenedAt = happenedAt?.ToString("O"),
    };

    private static object Pick(Guid change, string field, string keep) => new { id = Guid.NewGuid(), kind = "pick", change, field, keep };

    private static string Formatted(DateTimeOffset at) => at.ToString("d MMM yyyy 'at' HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static Task<IReadOnlyList<TodoChangeResult>> Send(TodoSession s, params object[] changes) =>
        TodoChangesControllerTests.Send(s.Changes, changes);

    private static void Written(IReadOnlyList<TodoChangeResult> results, string key)
    {
        var only = Assert.Single(results);
        Assert.True(only.Outcome == "written", only.Reason ?? only.Outcome);
        Assert.Equal(key, only.Key);
        Assert.Null(only.Reason);
        Assert.Null(only.Held);
    }
}
