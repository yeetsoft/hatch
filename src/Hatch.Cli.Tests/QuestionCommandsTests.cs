namespace Hatch.Cli.Tests;

/// <summary>
/// <c>ask</c>, <c>questions</c> and <c>answer</c> - the three halves of a
/// decision that is not an agent's to make.
/// </summary>
public sealed class QuestionCommandsTests
{
    private const string Comments = "/api/issues/AER-12/comments";

    private static QuestionDto AQuestion(
        long id = 1, string key = "AER-12", string body = "Which way?",
        IReadOnlyList<QuestionOptionDto>? options = null, string level = "hold") =>
        new(id, key, "A ticket", body, "hatch", DateTimeOffset.UnixEpoch, options, [], Level: level);

    private static CommentDto Asked(long id = 5, IReadOnlyList<QuestionOptionDto>? options = null, IReadOnlyList<string>? alsoHolds = null) =>
        new(id, "hatch", "Which way?", "question", null, options, DateTimeOffset.UnixEpoch, Level: "hold", AlsoHolds: alsoHolds);

    // ---- ask ----

    [Fact]
    public async Task A_question_in_prose_is_posted_as_a_question_with_no_options()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default));

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Equal("Which way?", sent.Body);
        Assert.Equal("question", sent.Kind);
        Assert.Null(sent.Options);
    }

    [Fact]
    public async Task Options_are_carried_in_order_with_the_recommended_one_marked()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AskAsync(
            [
                "AER-12", "How should retries be scoped?", "--reason", "user-sees",
                "--recommend", "Per-node: one budget each, so a slow node cannot starve the rest",
                "--option", "Global: one budget for the drain, simpler to reason about",
            ],
            default);

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Equal(2, sent.Options!.Count);

        Assert.Equal("Per-node", sent.Options[0].Label);
        Assert.Equal("one budget each, so a slow node cannot starve the rest", sent.Options[0].Detail);
        Assert.True(sent.Options[0].Recommended);

        Assert.Equal("Global", sent.Options[1].Label);
        Assert.False(sent.Options[1].Recommended);
    }

    /// <summary>
    /// Split on the first <c>": "</c> so that a detail may contain colons, which
    /// prose does constantly.
    /// </summary>
    [Fact]
    public void An_option_splits_on_its_first_separator_and_keeps_every_later_colon()
    {
        var option = QuestionCommands.Option("Per-node: one each: no starving, no sharing", recommended: false);

        Assert.Equal("Per-node", option.Label);
        Assert.Equal("one each: no starving, no sharing", option.Detail);
    }

    /// <summary>A spec with no separator at all is a bare label, for a choice that explains itself.</summary>
    [Fact]
    public void An_option_with_no_separator_is_a_label_and_no_detail()
    {
        var option = QuestionCommands.Option("child-weighted", recommended: true);

        Assert.Equal("child-weighted", option.Label);
        Assert.Null(option.Detail);
        Assert.True(option.Recommended);
    }

    /// <summary>
    /// Asking is a full stop: the sentence after the post says the ticket will
    /// not be dispatched again, which is the thing an agent needs to know before
    /// it decides whether to carry on building.
    /// </summary>
    [Fact]
    public async Task Ask_says_the_ticket_is_now_blocked_and_where_to_answer_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked(id: 9));

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        Assert.Contains("asked question #9 on AER-12 as hatch", h.Said);
        Assert.Contains("AER-12 will not be dispatched again until it is answered:", h.Said);
        Assert.Contains("hatch answer AER-12", h.Said);
        Assert.Contains("https://hatch.example/issues/AER-12", h.Said);
        Assert.DoesNotContain("scripts/hatch.sh", h.Said);
    }

    [Fact]
    public async Task Ask_closes_with_the_level_the_question_was_given()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        Assert.Contains("level: hold - nothing is dispatched on AER-12 until a person answers", h.Said);
        Assert.EndsWith("level: hold - nothing is dispatched on AER-12 until a person answers", h.Said.TrimEnd());
    }

    private static string[] Keys(int count) => Enumerable.Range(13, count).Select(n => $"AER-{n}").ToArray();

    [Fact]
    public async Task Ask_names_the_open_tickets_beneath_after_the_level()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked(alsoHolds: Keys(2)));

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        var lines = h.Said.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        Assert.StartsWith("level: hold", lines[^2]);
        Assert.Equal("it also holds 2 open tickets beneath AER-12: AER-13, AER-14", lines[^1]);
    }

    [Fact]
    public async Task Ask_says_one_ticket_in_the_singular()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked(alsoHolds: Keys(1)));

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        Assert.Contains("it also holds 1 open ticket beneath AER-12: AER-13", h.Said);
    }

    [Fact]
    public async Task Ask_names_the_first_ten_and_counts_the_rest()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked(alsoHolds: Keys(13)));

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        Assert.Contains(
            "it also holds 13 open tickets beneath AER-12: AER-13, AER-14, AER-15, AER-16, AER-17, AER-18, AER-19, AER-20, AER-21, AER-22, and 3 more",
            h.Said);
    }

    [Fact]
    public async Task Ask_names_all_ten_without_a_tail_when_there_are_exactly_ten()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked(alsoHolds: Keys(10)));

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

        Assert.Contains("it also holds 10 open tickets beneath AER-12: AER-13,", h.Said);
        Assert.DoesNotContain("more", h.Said);
    }

    [Fact]
    public async Task Ask_prints_no_holds_line_when_none_is_beneath_or_the_board_sends_none()
    {
        foreach (var none in new IReadOnlyList<string>?[] { null, [] })
        {
            using var h = new CliHarness();
            h.Wire.Json("POST", Comments, Asked(alsoHolds: none));

            await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees"], default);

            Assert.DoesNotContain("it also holds", h.Said);
            Assert.EndsWith("level: hold - nothing is dispatched on AER-12 until a person answers", h.Said.TrimEnd());
        }
    }

    [Fact]
    public async Task Two_questions_in_one_call_is_refused_because_a_question_is_a_row()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "One?", "Two?"], default));
        Assert.Contains("ask takes one issue and one question - put the choices in --option", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_flag_ask_does_not_know_is_refused_by_name()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which?", "--urgent"], default));
        Assert.Contains("ask does not take --urgent", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task An_option_with_nothing_after_it_is_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which?", "--option"], default));
        Assert.Contains("--option needs \"Label: what it means\"", h.Complained);
    }

    [Fact]
    public async Task The_grade_the_chore_and_the_fallback_are_carried_on_the_request()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AskAsync(
            [
                "AER-12", "Which way?", "--reason", "money",
                "--recommend", "run-it: run the command by hand",
                "--undo", "easy", "--chore",
                "--fallback", "skip: leave it out",
            ],
            default));

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Equal("easy", sent.Undo);
        Assert.Equal(2, sent.Options!.Count);
        Assert.True(sent.Options[0].Recommended);
        Assert.True(sent.Options[0].NeedsPerson);
        Assert.False(sent.Options[0].GoesOn);
        Assert.Equal("skip", sent.Options[1].Label);
        Assert.Equal("leave it out", sent.Options[1].Detail);
        Assert.False(sent.Options[1].Recommended);
        Assert.False(sent.Options[1].NeedsPerson);
        Assert.True(sent.Options[1].GoesOn);
    }

    [Fact]
    public async Task A_question_asked_with_none_of_them_carries_none()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AskAsync(
            ["AER-12", "Which way?", "--reason", "user-sees", "--recommend", "One: first", "--option", "Two: second"], default);

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Null(sent.Undo);
        Assert.All(sent.Options!, o => Assert.False(o.NeedsPerson || o.GoesOn));
    }

    [Fact]
    public async Task A_grade_is_taken_in_any_case()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "user-sees", "--undo", "HARD"], default);

        Assert.Equal("hard", h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Undo);
    }

    [Theory]
    [InlineData(new[] { "--undo", "maybe" }, "\"maybe\" is not a grade of undo - it is easy or hard")]
    [InlineData(new[] { "--undo" }, "--undo needs easy or hard")]
    [InlineData(new[] { "--option", "One", "--option", "Two", "--chore" }, "--chore says the recommendation needs a person, so there has to be a --recommend")]
    [InlineData(new[] { "--recommend", "One", "--fallback", "Two" }, "--fallback goes round a chore - say --chore, or leave the fallback out")]
    [InlineData(new[] { "--recommend", "One", "--chore", "--fallback", "Two", "--fallback", "Three" }, "ask takes one --fallback")]
    [InlineData(new[] { "--recommend", "One: first", "--chore", "--fallback", "one: second" }, "the --fallback is the recommended option, \"One\"")]
    [InlineData(new[] { "--recommend", "One", "--chore", "--fallback" }, "--fallback needs \"Label: what it means\"")]
    [InlineData(new[] { "--picture", "abc" }, "--picture goes straight after the --option, --recommend or --fallback it belongs to")]
    [InlineData(new[] { "--option", "One", "--picture", "abc", "--picture", "def" }, "an option takes one --picture")]
    [InlineData(new[] { "--recommend", "One", "--chore", "--fallback", "Two", "--picture", "a", "--picture", "b" }, "an option takes one --picture")]
    [InlineData(new[] { "--option", "One", "--picture" }, "--picture needs an image id or link")]
    [InlineData(new[] { "--option", "One", "--picture", " " }, "--picture needs an image id or link")]
    public async Task Each_refusal_says_its_sentence_and_posts_nothing(string[] flags, string sentence)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", .. flags], default));

        Assert.Contains(sentence, h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_question_with_no_reason_is_refused_with_the_five_and_posts_nothing()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?"], default));

        Assert.Contains("ask needs a --reason", h.Complained);
        foreach (var reason in QuestionReasons.All) Assert.Contains(reason, h.Complained);
        Assert.Contains("if none fits, the decision is yours: take the option you would recommend and say which and why in your comment.", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData("hunch")]
    [InlineData("")]
    [InlineData("user_sees")]
    public async Task An_unknown_reason_is_refused_by_name_with_the_five_and_posts_nothing(string word)
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", word], default));

        Assert.Contains($"\"{word}\" is not a reason", h.Complained);
        foreach (var reason in QuestionReasons.All) Assert.Contains(reason, h.Complained);
        Assert.Contains("take the option you would recommend and say which and why in your comment", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Fact]
    public async Task A_reason_with_nothing_after_it_and_a_second_reason_are_refused()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason"], default));
        Assert.Contains("--reason needs a reason", h.Complained);
        Assert.Equal(1, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", "money", "--reason", "user-sees"], default));
        Assert.Contains("ask takes one --reason", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    [Theory]
    [InlineData(QuestionReasons.UserSees)]
    [InlineData(QuestionReasons.Money)]
    [InlineData(QuestionReasons.PrivacyLaw)]
    [InlineData(QuestionReasons.HardToUndo)]
    [InlineData(QuestionReasons.PersonOnly)]
    public async Task Each_of_the_five_reasons_is_sent(string reason)
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", reason], default));

        Assert.Equal(reason, h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Reason);
    }

    [Fact]
    public async Task A_reason_is_trimmed_and_lower_cased()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AskAsync(["AER-12", "Which way?", "--reason", " Money "], default);

        Assert.Equal("money", h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Reason);
    }

    [Fact]
    public async Task Help_explains_each_reason()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await new QuestionCommands(h.Cli).AskAsync(["-h"], default));

        foreach (var reason in QuestionReasons.All) Assert.Contains(reason, h.Said);
        Assert.Contains("a device check, a secret, shelving a ticket", h.Said);
    }

    [Fact]
    public async Task A_picture_is_carried_on_the_option_it_follows_and_on_no_other()
    {
        using var h = new CliHarness();
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AskAsync(
            [
                "AER-12", "Which way?", "--reason", "user-sees",
                "--option", "A: one", "--picture", "0f8fad5b-d9cb-469f-a165-70867728950e",
                "--recommend", "B: two", "--picture", "/api/images/7c9e6679-7425-40de-944b-e07fc1f90ae7",
                "--option", "C: three",
                "--undo", "easy", "--chore",
                "--fallback", "D: four", "--picture", "https://hatch.example/api/images/3f2504e0-4f89-41d3-9a0c-0305e82c3301",
            ],
            default));

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Options!;
        Assert.Equal(
            ["0f8fad5b-d9cb-469f-a165-70867728950e", "/api/images/7c9e6679-7425-40de-944b-e07fc1f90ae7", null, "https://hatch.example/api/images/3f2504e0-4f89-41d3-9a0c-0305e82c3301"],
            sent.Select(o => o.Picture));
        Assert.True(sent[1].Recommended);
        Assert.True(sent[3].GoesOn);
    }

    // ---- questions ----

    [Fact]
    public async Task An_option_with_a_picture_prints_its_full_address_under_it_and_one_without_prints_nothing()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12/questions", new[]
        {
            AQuestion(options:
            [
                new QuestionOptionDto("Per-node", "one budget each", Recommended: true, Picture: "0f8fad5b-d9cb-469f-a165-70867728950e"),
                new QuestionOptionDto("Global", "one budget for the drain"),
            ]),
        });

        await new QuestionCommands(h.Cli).QuestionsAsync(["AER-12"], default);

        var lines = h.Said.ReplaceLineEndings("\n").Split('\n');
        var first = Array.FindIndex(lines, l => l.Contains("[1] Per-node"));
        Assert.Equal("      one budget each", lines[first + 1]);
        Assert.Equal("      picture: https://hatch.example/api/images/0f8fad5b-d9cb-469f-a165-70867728950e", lines[first + 2]);
        Assert.Contains("[2] Global", lines[first + 3]);
        Assert.Single(lines, l => l.Contains("picture:"));
    }

    [Fact]
    public async Task Nothing_open_is_a_sentence_naming_the_ticket_if_one_was_named()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/issues/AER-12/questions", Array.Empty<QuestionDto>());

        Assert.Equal(0, await new QuestionCommands(h.Cli).QuestionsAsync(["AER-12"], default));
        Assert.Equal("hatch: nothing is waiting on an answer on AER-12", h.Said);
    }

    [Fact]
    public async Task With_no_key_it_asks_for_the_whole_house()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/questions", Array.Empty<QuestionDto>());

        await new QuestionCommands(h.Cli).QuestionsAsync([], default);
        Assert.Equal("hatch: nothing is waiting on an answer", h.Said);
        Assert.Equal(1, h.Wire.Count("GET", "/api/questions"));
    }

    [Fact]
    public async Task Each_question_names_its_level_beside_who_asked_it()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion(level: "build") });

        await new QuestionCommands(h.Cli).QuestionsAsync([], default);

        Assert.Contains("asked by hatch, ", h.Said);
        Assert.Contains(" - level build", h.Said);
    }

    [Fact]
    public async Task Open_questions_are_numbered_and_the_recommendation_is_marked()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/questions", new[]
        {
            AQuestion(options:
            [
                new QuestionOptionDto("Per-node", "one budget each", Recommended: true),
                new QuestionOptionDto("Global", "one budget for the drain"),
            ]),
        });

        await new QuestionCommands(h.Cli).QuestionsAsync([], default);

        Assert.Contains("--- 1 open question(s) ---", h.Said);
        Assert.Contains("[1] Per-node  (recommended)", h.Said);
        Assert.Contains("[2] Global", h.Said);
        Assert.Contains("answer them: hatch answer", h.Said);
    }

    [Fact]
    public async Task Open_questions_say_how_hard_the_recommendation_is_to_undo_and_what_each_option_needs()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/questions", new[]
        {
            AQuestion(options:
            [
                new QuestionOptionDto("Run-it", "by hand", Recommended: true, NeedsPerson: true),
                new QuestionOptionDto("Skip", "leave it out", GoesOn: true),
            ]) with { Undo = "hard" },
        });

        await new QuestionCommands(h.Cli).QuestionsAsync([], default);

        Assert.Contains("hard to undo", h.Said);
        Assert.Contains("[1] Run-it  (recommended, needs a person)", h.Said);
        Assert.Contains("[2] Skip  (goes on without a person)", h.Said);
    }

    [Fact]
    public async Task A_question_that_said_nothing_prints_no_undo_line()
    {
        using var h = new CliHarness();
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion(options: [new QuestionOptionDto("One"), new QuestionOptionDto("Two")]) });

        await new QuestionCommands(h.Cli).QuestionsAsync([], default);

        Assert.DoesNotContain("to undo", h.Said);
        Assert.DoesNotContain("needs a person", h.Said);
    }

    // ---- answer ----

    [Fact]
    public async Task Answer_prints_the_same_marks_beside_the_options()
    {
        using var h = new CliHarness(replies: [""]);
        h.Wire.Json("GET", "/api/questions", new[]
        {
            AQuestion(options:
            [
                new QuestionOptionDto("Run-it", "by hand", Recommended: true, NeedsPerson: true),
                new QuestionOptionDto("Skip", "leave it out", GoesOn: true),
            ]) with { Undo = "easy" },
        });

        await new QuestionCommands(h.Cli).AnswerAsync([], default);

        Assert.Contains("easy to undo", h.Said);
        Assert.Contains("[1] Run-it  (recommended, needs a person)", h.Said);
        Assert.Contains("[2] Skip  (goes on without a person)", h.Said);
    }

    [Fact]
    public async Task Answer_without_a_terminal_is_refused_before_it_reads_anything()
    {
        using var h = new CliHarness();
        h.In.AtATerminal = false;

        Assert.Equal(1, await new QuestionCommands(h.Cli).AnswerAsync([], default));
        Assert.Contains("answer reads your replies and needs a terminal", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    /// <summary>
    /// The form a session with no terminal uses: the id names the question, so
    /// nothing is listed and nobody is asked, and the answer goes on the issue
    /// the question is on.
    /// </summary>
    [Fact]
    public async Task One_shot_answer_records_the_text_against_the_question_with_no_terminal()
    {
        using var h = new CliHarness();
        h.In.AtATerminal = false;
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AnswerAsync(["AER-12", "41", "child-weighted\nThe ambition says so."], default));

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Equal("child-weighted\nThe ambition says so.", sent.Body);
        Assert.Equal("answer", sent.Kind);
        Assert.Equal(41, sent.AnswersId);
        Assert.Contains("answered question #41 on AER-12: child-weighted", h.Said);
        Assert.DoesNotContain("The ambition says so.", h.Said);
        Assert.Single(h.Wire.Calls);
    }

    [Theory]
    [InlineData("AER-12", "41")]
    [InlineData("AER-12", "41", "")]
    [InlineData("AER-12", "41", "   ")]
    [InlineData("AER-12", "abc", "Yes")]
    [InlineData("AER-12", "0", "Yes")]
    [InlineData("AER-12", "-3", "Yes")]
    [InlineData("AER-12", "41", "Yes", "extra")]
    public async Task One_shot_answer_refuses_what_it_cannot_record_and_calls_nothing(params string[] args)
    {
        using var h = new CliHarness();
        h.In.AtATerminal = false;

        Assert.Equal(1, await new QuestionCommands(h.Cli).AnswerAsync(args, default));
        Assert.Contains("usage: hatch answer [AER-12]", h.Complained);
        Assert.Contains("       hatch answer AER-12 <id> \"<text>\"", h.Complained);
        Assert.Empty(h.Wire.Calls);
    }

    /// <summary>
    /// What gets written is the option's label, so the thread reads as the
    /// decision it was rather than as an index into a list nobody kept.
    /// </summary>
    [Fact]
    public async Task A_bare_number_in_range_is_answered_as_that_options_label()
    {
        using var h = new CliHarness(replies: ["2"]);
        h.Wire.Json("GET", "/api/questions", new[]
        {
            AQuestion(options: [new QuestionOptionDto("Per-node"), new QuestionOptionDto("Global")]),
        });
        h.Wire.Json("POST", Comments, Asked());

        Assert.Equal(0, await new QuestionCommands(h.Cli).AnswerAsync([], default));

        var sent = h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>();
        Assert.Equal("Global", sent.Body);
        Assert.Equal("answer", sent.Kind);
        Assert.Equal(1, sent.AnswersId);
        Assert.Contains("answered 1 of 1", h.Said);
    }

    /// <summary>
    /// A number out of range, or one when nothing was offered, is somebody
    /// typing an answer that happens to be numeric - and second-guessing them
    /// would be worse than taking them literally.
    /// </summary>
    [Theory]
    [InlineData("9")]
    [InlineData("0")]
    public async Task A_number_that_names_no_option_is_taken_literally(string typed)
    {
        using var h = new CliHarness(replies: [typed]);
        h.Wire.Json("GET", "/api/questions", new[]
        {
            AQuestion(options: [new QuestionOptionDto("Per-node"), new QuestionOptionDto("Global")]),
        });
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AnswerAsync([], default);
        Assert.Equal(typed, h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Body);
    }

    [Fact]
    public void A_number_with_nothing_offered_is_the_answer_it_was_typed_as()
    {
        Assert.Equal("2", QuestionCommands.Chosen([], "2"));
    }

    /// <summary>
    /// So a session can be abandoned halfway without anybody having to answer
    /// something badly to get out of it.
    /// </summary>
    [Fact]
    public async Task An_empty_reply_leaves_that_question_open_and_moves_on()
    {
        using var h = new CliHarness(replies: ["", "Because."]);
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion(1), AQuestion(2) });
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AnswerAsync([], default);

        Assert.Contains("left open", h.Said);
        Assert.Equal(1, h.Wire.Count("POST", Comments));
        Assert.Equal(2, h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().AnswersId);
        Assert.Contains("answered 1 of 2", h.Said);
    }

    /// <summary>A trailing backslash keeps typing, which is how a paragraph gets in.</summary>
    [Fact]
    public async Task A_backslash_at_the_end_of_a_line_carries_on_to_the_next()
    {
        using var h = new CliHarness(replies: ["Because of the first thing,\\", "and the second."]);
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion() });
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AnswerAsync([], default);

        Assert.Equal(
            "Because of the first thing,\nand the second.",
            h.Wire.To("POST", Comments).Single().Read<CommentCreateRequest>().Body);

        // The line printed back is the first one, not the whole paragraph.
        Assert.Contains("answered: Because of the first thing,", h.Said);
    }

    /// <summary>
    /// ^D is the gesture for "I am done here", and treating it as an empty
    /// answer would silently walk the rest of the list.
    /// </summary>
    [Fact]
    public async Task End_of_input_stops_the_whole_session_rather_than_skipping_one_question()
    {
        using var h = new CliHarness(replies: [null]);
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion(1), AQuestion(2), AQuestion(3) });

        Assert.Equal(0, await new QuestionCommands(h.Cli).AnswerAsync([], default));

        Assert.Empty(h.Wire.To("POST", Comments));
        Assert.DoesNotContain("left open", h.Said);
        Assert.Contains("answered 0 of 3", h.Said);
    }

    /// <summary>
    /// Every answer goes to the ticket as it is typed, so a loop interrupted at
    /// question four keeps the first three.
    /// </summary>
    [Fact]
    public async Task Each_answer_is_posted_before_the_next_question_is_asked()
    {
        using var h = new CliHarness(replies: ["One.", "Two.", null]);
        h.Wire.Json("GET", "/api/questions", new[] { AQuestion(1), AQuestion(2), AQuestion(3) });
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AnswerAsync([], default);

        var posted = h.Wire.To("POST", Comments).Select(c => c.Read<CommentCreateRequest>()).ToList();
        Assert.Equal(["One.", "Two."], posted.Select(p => p.Body));
        Assert.Equal([1L, 2L], posted.Select(p => p.AnswersId));
        Assert.Contains("answered 2 of 3", h.Said);
    }

    [Fact]
    public async Task The_terminal_session_prints_the_picture_under_the_option_that_has_one()
    {
        using var h = new CliHarness(replies: [""]);
        h.Wire.Json("GET", "/api/issues/AER-12/questions", new[]
        {
            AQuestion(options:
            [
                new QuestionOptionDto("One", Picture: "0f8fad5b-d9cb-469f-a165-70867728950e"),
                new QuestionOptionDto("Two"),
            ]),
        });

        await new QuestionCommands(h.Cli).AnswerAsync(["AER-12"], default);

        Assert.Contains("[1] One\n      picture: https://hatch.example/api/images/0f8fad5b-d9cb-469f-a165-70867728950e\n  [2] Two", h.Said.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Having_answered_something_it_says_the_ticket_can_now_be_worked()
    {
        using var h = new CliHarness(replies: ["Yes."]);
        h.Wire.Json("GET", "/api/issues/AER-12/questions", new[] { AQuestion() });
        h.Wire.Json("POST", Comments, Asked());

        await new QuestionCommands(h.Cli).AnswerAsync(["AER-12"], default);

        Assert.Contains("can be worked: hatch work AER-12", h.Said);
        Assert.DoesNotContain("scripts/hatch.sh", h.Said);
    }

    [Theory]
    [InlineData("ask")]
    [InlineData("questions")]
    [InlineData("answer")]
    public async Task Each_of_them_prints_its_own_usage_for_dash_h(string command)
    {
        using var h = new CliHarness();
        var commands = new QuestionCommands(h.Cli);

        var code = command switch
        {
            "ask" => await commands.AskAsync(["-h"], default),
            "questions" => await commands.QuestionsAsync(["--help"], default),
            _ => await commands.AnswerAsync(["-h"], default),
        };

        Assert.Equal(0, code);
        Assert.StartsWith($"usage: hatch {command}", h.Said);
        Assert.Empty(h.Wire.Calls);
    }
}
