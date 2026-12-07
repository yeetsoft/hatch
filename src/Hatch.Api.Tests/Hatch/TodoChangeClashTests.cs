using System.Text.Json;
using Hatch.Api.Ef;
using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// A change that edits or closes a todo may say what each field held when the sender last saw it (<c>was</c>). The field is written
/// where it still holds that, left alone where it already holds the new value, and held back for a person where it holds anything
/// else. The other fields of the change are written as they always were, and a change with a held field is answered <c>clash</c>.
/// </summary>
public class TodoChangeClashTests
{
    /// <summary>One field with a value it can hold: what it held, two values it can become, how the second reads back, and its event.</summary>
    private sealed record FieldCase(string Field, object? Was, object A, object B, string ReadA, string EventKind);

    private static readonly FieldCase[] Cases =
    [
        new("title", "Sweep", "Sweep A", "Sweep B", "\"Sweep A\"", EfHatchIssueEvent.Retitled),
        new("description", null, "notes A", "notes B", "\"notes A\"", EfHatchIssueEvent.Redescribed),
        new("specification", null, "spec A", "spec B", "\"spec A\"", EfHatchIssueEvent.Respecified),
        new("dueAt", null, "2026-12-10", "2026-12-11", "\"2026-12-10\"", EfHatchIssueEvent.DueChanged),
        new("askedBy", null, new { name = "Ann" }, new { name = "Bob" }, "{\"name\":\"Ann\",\"personId\":null}", EfHatchIssueEvent.AskedByChanged),
        new("source", null, new { kind = "email", quote = "hi" }, new { kind = "slack" },
            "{\"kind\":\"email\",\"quote\":\"hi\",\"link\":null,\"name\":null}", EfHatchIssueEvent.SourceChanged),
        new("source", null, new { kind = "meeting", name = "Fernhill weekly" }, new { kind = "meeting", name = "Standup" },
            "{\"kind\":\"meeting\",\"quote\":null,\"link\":null,\"name\":\"Fernhill weekly\"}", EfHatchIssueEvent.SourceChanged),
        new("leftOutOfReport", false, true, false, "true", EfHatchIssueEvent.LeftOutOfReportChanged),
    ];

    [Fact]
    public async Task EachField_IsWrittenWhereItHoldsTheWas_LeftAloneWhereItHoldsTheNewValue_AndHeldWhereItHoldsAnythingElse()
    {
        foreach (var c in Cases)
        {
            var (w, mary) = await WorldWithATodoAsync();

            // It holds the was: written, with its event.
            Written(await Send(mary, Edit(c.Field, c.Was, c.A)), "TODO-1");
            Assert.True(1 == await CountAsync(w, c.EventKind), c.Field);

            // It already holds the new value: nothing is written, and it is no clash.
            Written(await Send(mary, Edit(c.Field, c.Was, c.A)), "TODO-1");
            Assert.True(1 == await CountAsync(w, c.EventKind), c.Field);

            // It holds something else: held, with the value sent, the value there, who and when.
            var clash = Assert.Single(await Send(mary, Edit(c.Field, c.Was, c.B)));
            Assert.True("clash" == clash.Outcome, c.Field);
            Assert.Equal("TODO-1", clash.Key);
            Assert.Null(clash.Reason);

            var held = Assert.Single(clash.Held!);
            Assert.Equal(c.Field, held.Field);
            Assert.Equal(JsonSerializer.Serialize(c.B), held.Sent!.Value.GetRawText());
            Assert.Equal(c.ReadA, held.Now!.Value.GetRawText());
            Assert.Equal("Mary", held.By);
            Assert.Equal(TodoTestClock.Now, held.At);

            Assert.True(1 == await CountAsync(w, c.EventKind), c.Field);
            Assert.Equal(1, (await w.RecordsAsync()).Count(r => r.Answer is not null));
        }
    }

    [Fact]
    public async Task AHeldTitle_LeavesTheOtherFieldsOfTheChangeWritten_EachWithItsEvent()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var result = Assert.Single(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1",
            fields = new
            {
                title = new { was = "Sweep", to = "Sweep B" },
                description = new { was = (string?)null, to = "some notes" },
                dueAt = new { to = "2026-12-20" },
            },
        }));

        Assert.Equal("clash", result.Outcome);
        Assert.Equal("title", Assert.Single(result.Held!).Field);

        var row = await w.RowAsync("TODO-1");
        Assert.Equal("Sweep A", row.Title);
        Assert.Equal("some notes", row.Description);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero), row.DueAt);

        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.Retitled));
        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.Redescribed));
        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.DueChanged));
    }

    [Fact]
    public async Task AFieldWithNoWas_IsWrittenAsItAlwaysWas_EvenBesideAHeldOne()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { to = "Sweep B" } },
        }), "TODO-1");
        Assert.Equal("Sweep B", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal(2, await CountAsync(w, EfHatchIssueEvent.Retitled));
    }

    [Fact]
    public async Task AStaleWas_ThatEqualsTheNewValue_WritesNothing_AddsNoEvent_AndIsNoClash()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");
        var before = (await w.EventsAsync("TODO-1")).Count;

        Written(await Send(mary, Edit("title", "Sweep long ago", "  Sweep A  ")), "TODO-1");

        Assert.Equal(before, (await w.EventsAsync("TODO-1")).Count);
        Assert.Equal("Sweep A", (await w.RowAsync("TODO-1")).Title);
    }

    [Fact]
    public async Task PaddedTitles_AndADueDateWrittenTwoWays_AreNotClashes()
    {
        var (w, mary) = await WorldWithATodoAsync();

        // The sender's padded view of the title is the title.
        Written(await Send(mary, Edit("title", "  Sweep  ", "Sweep A")), "TODO-1");
        Assert.Equal("Sweep A", (await w.RowAsync("TODO-1")).Title);

        // An instant with no offset is the same instant as one with it.
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { dueAt = new { to = "2026-12-10T17:00:00Z" } },
        }), "TODO-1");
        Written(await Send(mary, Edit("dueAt", "2026-12-10T17:00", "2026-12-12")), "TODO-1");
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero), (await w.RowAsync("TODO-1")).DueAt);
        Assert.Equal(2, await CountAsync(w, EfHatchIssueEvent.DueChanged));
    }

    [Fact]
    public async Task ADifferenceInSpacingInTheNotes_IsAClash_Because_NotesAreStoredAsSent()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { description = new { to = "notes" } },
        }), "TODO-1");

        var clash = Assert.Single(await Send(mary, Edit("description", "notes ", "other")));
        Assert.Equal("clash", clash.Outcome);
        Assert.Equal("\"notes\"", Assert.Single(clash.Held!).Now!.Value.GetRawText());
        Assert.Equal("notes", (await w.RowAsync("TODO-1")).Description);
    }

    [Fact]
    public async Task AnEmptyObjectIsNothing_ForWhoAskedAndWhereFrom_AndANullWasIsNothingToo()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Written(await Send(mary, Edit("askedBy", new { }, new { name = "Ann" })), "TODO-1");
        Written(await Send(mary, Edit("source", new { }, new { kind = "email" })), "TODO-1");

        Assert.Equal("Ann", (await w.RowAsync("TODO-1")).AskedByName);
        Assert.Equal("email", (await w.RowAsync("TODO-1")).SourceKind);

        // Cleared, the field holds nothing, which a null was says.
        Written(await Send(mary, Edit("askedBy", new { name = "Ann" }, new { })), "TODO-1");
        Written(await Send(mary, Edit("askedBy", null, new { name = "Bob" })), "TODO-1");
        Assert.Equal("Bob", (await w.RowAsync("TODO-1")).AskedByName);
    }

    [Fact]
    public async Task APersonPicked_ReadsBackWithTheirNameAndId_SoTheSendersCopyOfItIsTheWas()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("askedBy", null, new { personId = w.Joe.Id })), "TODO-1");

        // What the todo reads as holding is the name and the id, as the sender read it.
        Written(await Send(mary, Edit("askedBy", new { name = "Joe", personId = w.Joe.Id }, new { name = "Bob" })), "TODO-1");
        Assert.Equal("Bob", (await w.RowAsync("TODO-1")).AskedByName);
        Assert.Equal(2, await CountAsync(w, EfHatchIssueEvent.AskedByChanged));
    }

    [Fact]
    public async Task ABlankTitle_IsNotJudged_AsTheRouteIgnoresIt()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Written(await Send(mary, Edit("title", "Something else", "   ")), "TODO-1");
        Assert.Equal("Sweep", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal(0, await CountAsync(w, EfHatchIssueEvent.Retitled));
    }

    // ---- State ----

    [Fact]
    public async Task State_IsWrittenWhereItHoldsTheWas_LeftAloneWhereItIsAlreadyThere_AndHeldWhereItIsAnythingElse()
    {
        var (w, mary) = await WorldWithATodoAsync();

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = "open" }), "TODO-1");
        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.StatusChanged));

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = "open" }), "TODO-1");
        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.StatusChanged));

        var clash = Assert.Single(await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "dropped", was = "open" }));
        Assert.Equal("clash", clash.Outcome);
        var held = Assert.Single(clash.Held!);
        Assert.Equal("state", held.Field);
        Assert.Equal("\"dropped\"", held.Sent!.Value.GetRawText());
        Assert.Equal("\"done\"", held.Now!.Value.GetRawText());
        Assert.Equal("Mary", held.By);

        Assert.Equal(1, await CountAsync(w, EfHatchIssueEvent.StatusChanged));
        Assert.Equal(w.Done.Id, (await w.RowAsync("TODO-1")).StatusId);
    }

    [Fact]
    public async Task State_WithNoWas_IsWrittenAsItAlwaysWas_AndANullOrUnreadableWasIsRefused()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var results = await Send(mary,
            new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = (string?)null },
            new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = "closed" },
            new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = 3 });
        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.All(results, r => Assert.Contains("was is the state", r.Reason));
        Assert.Equal(w.Inbox.Id, (await w.RowAsync("TODO-1")).StatusId);

        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "dropped" }), "TODO-1");
        Assert.Equal(w.Parked.Id, (await w.RowAsync("TODO-1")).StatusId);
    }

    // ---- Who and when ----

    [Fact]
    public async Task WhoAndWhen_AreTheNewestEventOfTheFieldsKindByIdAndNotByTime()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var joe = await w.OpenAsync(w.Joe);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = TodoTestClock.Now.AddDays(-10).ToString("O"),
        }), "TODO-1");

        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        // Joe's change is the later one to arrive, and says it happened hours before Mary's.
        var earlier = TodoTestClock.Now.AddHours(-5);
        Written(await Send(joe, new
        {
            id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", happenedAt = earlier.ToString("O"),
            fields = new { title = new { was = "Sweep A", to = "Sweep J" } },
        }), "TODO-1");

        var clash = Assert.Single(await Send(mary, Edit("title", "Sweep A", "Sweep M")));
        var held = Assert.Single(clash.Held!);
        Assert.Equal("Joe", held.By);
        Assert.Equal(earlier, held.At);
        Assert.Equal("\"Sweep J\"", held.Now!.Value.GetRawText());
    }

    [Fact]
    public async Task AFieldNobodyChanged_IsAnsweredWithWhoMadeTheTodo_AndWhenItWasMade()
    {
        var w = await TodoWorld.NewAsync();
        await w.AddMemberAsync(w.Joe);
        var mary = await w.OpenAsync(w.Mary);
        var made = TodoTestClock.Now.AddDays(-2);
        Written(await Send(mary, new
        {
            id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" }, happenedAt = made.ToString("O"),
        }), "TODO-1");

        var joe = await w.OpenAsync(w.Joe);
        var clash = Assert.Single(await Send(joe, Edit("description", "something it never held", "mine")));

        Assert.Equal("clash", clash.Outcome);
        var held = Assert.Single(clash.Held!);
        Assert.Equal("\"\"", held.Now!.Value.GetRawText());
        Assert.Equal("Mary", held.By);
        Assert.Equal(made, held.At);
    }

    // ---- Sent again ----

    [Fact]
    public async Task AClashSentAgain_IsTheSameAnswer_AndIsNotJudgedASecondTime()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var id = Guid.NewGuid();
        var first = Assert.Single(await Send(mary, new { id, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep B" } } }));
        Assert.Equal("clash", first.Outcome);

        // Somebody changes the title back to what the sender saw: judged afresh this would be a write.
        Written(await Send(mary, Edit("title", "Sweep A", "Sweep")), "TODO-1");
        var events = (await w.EventsAsync("TODO-1")).Count;

        var again = Assert.Single(await Send(mary, new { id, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep B" } } }));
        Assert.Equal("clash", again.Outcome);
        Assert.Equal("TODO-1", again.Key);
        var held = Assert.Single(again.Held!);
        Assert.True(new HeldFieldComparer().Equals(first.Held![0], held));
        Assert.Equal("Sweep", (await w.RowAsync("TODO-1")).Title);
        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Count);
        Assert.Equal(1, (await w.RecordsAsync()).Count(r => r.ChangeId == id));
    }

    [Fact]
    public async Task AChangeWithEveryFieldHeld_StillLeavesARecord_AndWritesNoEvent()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");
        var events = (await w.EventsAsync("TODO-1")).Count;

        var id = Guid.NewGuid();
        var clash = Assert.Single(await Send(mary, new { id, kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep B" } } }));
        Assert.Equal("clash", clash.Outcome);

        Assert.Equal(events, (await w.EventsAsync("TODO-1")).Count);
        var record = Assert.Single((await w.RecordsAsync()).Where(r => r.ChangeId == id));
        Assert.Equal("TODO-1", record.Key);
        Assert.NotNull(record.Answer);
    }

    // ---- Refusals ----

    [Fact]
    public async Task ATodoThatCannotBeSeen_IsRefusedAsToday_WithOrWithoutAWas()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } }), "TODO-1");

        var joe = await w.OpenAsync(w.Joe);
        var results = await Send(joe,
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { to = "Sweep A" } } },
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-1", fields = new { title = new { was = "Sweep", to = "Sweep A" } } },
            new { id = Guid.NewGuid(), kind = "edit", todo = "TODO-9", fields = new { title = new { was = "Sweep", to = "Sweep A" } } },
            new { id = Guid.NewGuid(), kind = "edit", todo = w.BoardIssueKey, fields = new { title = new { was = "a board story", to = "Sweep A" } } },
            new { id = Guid.NewGuid(), kind = "state", todo = "TODO-1", state = "done", was = "open" });

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.All(results, r => Assert.Equal("there is no such todo", r.Reason));
        Assert.Equal("Sweep", (await w.RowAsync("TODO-1")).Title);
    }

    [Fact]
    public async Task AHeldFieldBesideAWriteTheRouteRefuses_IsRefusedWhole_AndNoClashIsKept()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("title", "Sweep", "Sweep A")), "TODO-1");

        var nobody = Guid.NewGuid();
        var id = Guid.NewGuid();
        var result = Assert.Single(await Send(mary, new
        {
            id, kind = "edit", todo = "TODO-1",
            fields = new
            {
                title = new { was = "Sweep", to = "Sweep B" },
                askedBy = new { was = (object?)null, to = new { personId = nobody } },
            },
        }));

        Assert.Equal("refused", result.Outcome);
        Assert.Equal("askedBy.personId names nobody - there is no such person", result.Reason);
        Assert.Null(result.Held);
        Assert.DoesNotContain(await w.RecordsAsync(), r => r.ChangeId == id);
        Assert.Null((await w.RowAsync("TODO-1")).AskedByName);
    }

    [Fact]
    public async Task AWasOrAToThatCannotBeRead_RefusesTheWholeChange_InASentenceNamingTheField()
    {
        var (w, mary) = await WorldWithATodoAsync();

        var results = await Send(mary,
            Edit("dueAt", "soon", "2026-12-12"),
            Edit("dueAt", null, "soon"),
            Edit("title", 5, "x"),
            Edit("askedBy", "Ann", new { name = "Bob" }),
            Edit("source", "mail", new { kind = "email" }),
            Edit("source", null, new { kind = "carrier pigeon" }),
            Edit("leftOutOfReport", "no", true),
            Edit("leftOutOfReport", null, true),
            Edit("leftOutOfReport", false, "yes"));

        Assert.All(results, r => Assert.Equal("refused", r.Outcome));
        Assert.Contains("dueAt", results[0].Reason);
        Assert.Contains("dueAt", results[1].Reason);
        Assert.Contains("title", results[2].Reason);
        Assert.Contains("askedBy", results[3].Reason);
        Assert.Contains("source", results[4].Reason);
        Assert.Contains("source", results[5].Reason);
        // A was that is not a boolean, and a null one, are refused in the field's own words; a to that is not one never reaches the check.
        Assert.All(results.Skip(6).Take(2), r => Assert.Contains("leftOutOfReport is sent as true or false", r.Reason));
        Assert.Empty((await w.RecordsAsync()).Where(r => r.Kind == "edit"));
    }

    [Fact]
    public async Task AHeldFieldIsNotValidatedForItsValue_OnlyTheFieldsThatWillBeWrittenGoToTheRoute()
    {
        var (w, mary) = await WorldWithATodoAsync();
        Written(await Send(mary, Edit("askedBy", null, new { name = "Ann" })), "TODO-1");

        // The person does not exist, but the field is held, so the route never sees it.
        var clash = Assert.Single(await Send(mary, Edit("askedBy", null, new { personId = Guid.NewGuid() })));
        Assert.Equal("clash", clash.Outcome);
        Assert.Equal("Ann", (await w.RowAsync("TODO-1")).AskedByName);
    }

    // ---- Helpers ----

    private static async Task<(TodoWorld World, TodoSession Mary)> WorldWithATodoAsync()
    {
        var w = await TodoWorld.NewAsync();
        var mary = await w.OpenAsync(w.Mary);
        Written(await Send(mary, new { id = Guid.NewGuid(), kind = "make", list = "TODO", fields = new { title = "Sweep" } }), "TODO-1");
        return (w, mary);
    }

    /// <summary>An <c>edit</c> of one field, saying what it held and what it should become.</summary>
    private static object Edit(string field, object? was, object? to) => new
    {
        id = Guid.NewGuid(), kind = "edit", todo = "TODO-1",
        fields = new Dictionary<string, object?> { [field] = new Dictionary<string, object?> { ["was"] = was, ["to"] = to } },
    };

    private static async Task<int> CountAsync(TodoWorld w, string kind) => (await w.EventsAsync("TODO-1")).Count(e => e.Kind == kind);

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

    /// <summary>Two held fields are one where they read the same: a <see cref="JsonElement"/> is no value to compare by itself.</summary>
    private sealed class HeldFieldComparer : IEqualityComparer<HeldField>
    {
        public bool Equals(HeldField? a, HeldField? b) =>
            a is not null && b is not null && a.Field == b.Field && a.By == b.By && a.At == b.At
            && a.Sent?.GetRawText() == b.Sent?.GetRawText() && a.Now?.GetRawText() == b.Now?.GetRawText();

        public int GetHashCode(HeldField held) => held.Field.GetHashCode();
    }
}
