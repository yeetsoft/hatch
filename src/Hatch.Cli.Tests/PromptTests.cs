namespace Hatch.Cli.Tests;

/// <summary>The instruction a session is handed.</summary>
public sealed class PromptTests
{
    [Fact]
    public void The_playbook_comes_first_and_the_ticket_after_it()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.StartsWith("Do the thing.", prompt, StringComparison.Ordinal);
        Assert.Contains("AER-12  [task]  A ticket", prompt, StringComparison.Ordinal);
        Assert.Contains("moving:   In Progress -> In Review", prompt, StringComparison.Ordinal);
        Assert.Contains("The brief.", prompt, StringComparison.Ordinal);
        Assert.Contains("AER-12 should be in \"In Review\" when you stop", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_is_told_to_name_the_ticket_in_its_title_and_first_line()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", issueUrl: "https://hatch.example.test/issues/AER-12"));

        Assert.Contains("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.Contains("Open one before this increment ends, if it pushes any commit meant for a person to", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## If you open a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Only if this increment opens one", prompt, StringComparison.Ordinal);
        Assert.Contains("**Title:** `AER-12 ` and then", prompt, StringComparison.Ordinal);
        Assert.Contains("\n[AER-12](https://hatch.example.test/issues/AER-12)\n", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch pr AER-12 <url>`", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch pr` also writes the ticket's chain into the pull request's body", prompt, StringComparison.Ordinal);
        Assert.Contains("Never write a relative link.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_is_told_to_be_recorded_on_the_sessions_own_ticket_whatever_a_plan_says()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("Record it on this ticket's own key, `hatch pr AER-12 <url>`.", prompt, StringComparison.Ordinal);
        Assert.Contains("A plan on the ticket that names", prompt, StringComparison.Ordinal);
        Assert.Contains("does not change that.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_is_opened_with_hatch_pr_and_one_that_waits_is_not_a_reason_to_stop()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", issueUrl: "https://hatch.example.test/issues/AER-12"));

        Assert.Contains("hatch pr AER-12 --title \"AER-12 Area: what changed\" --body-file <path>", prompt, StringComparison.Ordinal);
        Assert.Contains("or `-` for standard input", prompt, StringComparison.Ordinal);
        Assert.Contains("When it says the pull request is written and waits", prompt, StringComparison.Ordinal);
        Assert.Contains("carry on, move the ticket, and ask nothing.", prompt, StringComparison.Ordinal);
        Assert.Contains("A pull request opened another way is recorded the same way, with `hatch pr AER-12 <url>`.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Afterwards, record it", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shared_closeout_is_told_the_same()
    {
        var prompt = string.Join('\n', Prompt.Tail(
            "AER-12", "In Review", "https://hatch.example.test/issues/AER-12", null, preApproval: PreApprovalLevels.NoneName,
            sharesPullRequest: true, issueType: "story"));

        Assert.Contains("hatch pr AER-12 --title", prompt, StringComparison.Ordinal);
        Assert.Contains("When it says the pull request is written and waits", prompt, StringComparison.Ordinal);
        Assert.Contains("A pull request opened another way is recorded with `hatch pr AER-12 <url>`.", prompt, StringComparison.Ordinal);
    }

    private const string HowItShouldRead = "## How it should read";

    private static string WorkOf(string name) => name switch
    {
        "ordinary" => Prompt.Compose(Fixtures.Work("AER-12")),
        "check" => Prompt.Compose(Fixtures.Work("AER-12", isCheck: true)),
        "trunk" => Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk)),
        "conflict" => Prompt.Compose(Fixtures.ConflictWork("AER-12")),
        "build" => Prompt.Compose(Fixtures.BuildWork("AER-12")),
        _ => Prompt.Compose(Fixtures.Work("AER-12") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]) }),
    };

    [Theory]
    [InlineData("ordinary", "## Opening a pull request")]
    [InlineData("check", "## Opening a pull request")]
    [InlineData("trunk", "## Landing on the trunk")]
    [InlineData("conflict", "## Opening a pull request")]
    [InlineData("build", "## Opening a pull request")]
    [InlineData("denied", "## No pull request from this row")]
    public void Every_prompt_says_how_a_ticket_should_read_after_reaching_hatch_and_before_the_pull_request_section(
        string prompt, string next)
    {
        var text = WorkOf(prompt);

        var reaching = text.IndexOf("## Reaching Hatch", StringComparison.Ordinal);
        var reading = text.IndexOf(HowItShouldRead, StringComparison.Ordinal);
        var following = text.IndexOf(next, StringComparison.Ordinal);

        Assert.True(reaching >= 0 && reaching < reading, "the section comes after Reaching Hatch");
        Assert.True(reading < following, $"the section comes before {next}");
        Assert.Equal(reading, text.LastIndexOf(HowItShouldRead, StringComparison.Ordinal));
    }

    [Fact]
    public void How_a_ticket_should_read_is_at_most_fifteen_lines()
    {
        var text = WorkOf("ordinary");
        var start = text.IndexOf(HowItShouldRead, StringComparison.Ordinal);
        var end = text.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var section = text[start..end].TrimEnd('\n');

        Assert.True(section.Split('\n').Length <= 15, section);
    }

    [Fact]
    public void The_work_log_template_asks_for_a_plain_sentence_and_a_summary_that_leads_with_what_landed()
    {
        var prompt = WorkOf("ordinary");

        Assert.Contains("A plain sentence saying what this session did, like a commit subject", prompt, StringComparison.Ordinal);
        Assert.Contains("It leads with what landed.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_section_tells_a_session_that_changed_nothing_to_declare_it_not_push_an_empty_branch()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("hatch pr AER-12 --none", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not push an empty branch", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_increment_bound_left_of_review_is_told_there_is_nothing_to_declare()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", to: "In Review", offersNoCode: false));

        Assert.DoesNotContain("hatch pr AER-12 --none", prompt, StringComparison.Ordinal);
        Assert.Contains("nothing to declare", prompt, StringComparison.Ordinal);
        Assert.Contains("Say what it found in the comment instead.", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not push an empty branch", prompt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void An_increment_bound_for_review_or_right_of_it_is_told_to_declare_as_today(bool? offersNoCode)
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", offersNoCode: offersNoCode));

        Assert.Contains("hatch pr AER-12 --none", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing to declare", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not push an empty branch", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_task_on_a_shared_branch_bound_left_of_review_is_told_there_is_nothing_to_declare()
    {
        const string Story = "AER-5";
        const string Task = "AER-6";
        var work = Fixtures.Work(Task, to: "In Progress", offersNoCode: false) with { BranchKey = Story, BranchTitle = "The story title" };

        var prompt = Prompt.Compose(work);

        Assert.Contains("## No pull request from this ticket", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain($"hatch pr {Task} --none", prompt, StringComparison.Ordinal);
        Assert.Contains("nothing to declare", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not push an empty branch", prompt, StringComparison.Ordinal);
    }

    private const string EndByIdSentence = "end the one you started, by its id";
    private const string MachineFaultSentence = "A tool or a sign-in this runner lacks is not a decision, so do not ask about it.";
    [Theory]
    [InlineData("ordinary", true)]
    [InlineData("check", false)]
    [InlineData("trunk", true)]
    [InlineData("conflict", true)]
    [InlineData("build", true)]
    [InlineData("denied", true)]
    public void What_a_session_decides_for_itself_comes_before_how_to_ask(string prompt, bool ordersAndFiles)
    {
        var text = WorkOf(prompt);

        var cannotDecide = text.IndexOf("## When you cannot decide", StringComparison.Ordinal);
        var yours = text.IndexOf("Most calls are yours.", StringComparison.Ordinal);
        var decide = text.IndexOf("Decide the rest", StringComparison.Ordinal);
        var never = text.IndexOf("Never ask for more than an earlier answer gave", StringComparison.Ordinal);
        var ask = text.IndexOf("hatch ask AER-12 \"the question, in one sentence\"", StringComparison.Ordinal);

        Assert.True(cannotDecide >= 0 && cannotDecide < yours && yours < decide && decide < never && never < ask, text);
        Assert.Equal(yours, text.LastIndexOf("Most calls are yours.", StringComparison.Ordinal));
        Assert.Contains("give the decision and why in one line", text, StringComparison.Ordinal);
        Assert.Equal(ordersAndFiles, text.Contains("use `hatch depends`", StringComparison.Ordinal));
        Assert.Equal(ordersAndFiles, text.Contains("file that part as a task", StringComparison.Ordinal));

        // The text is wrapped for the terminal, so read it as the words it says.
        var words = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(ordersAndFiles, words.Contains(
            "needs a key, site, file or device only another runner or a person has, land the rest and file that part as a task, human work if only a person can do it, even where the Specification says to ask, unless it is the point.",
            StringComparison.Ordinal));
    }

    private static string Words(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void A_ticket_with_nothing_under_it_is_told_when_to_split_and_when_to_ask()
    {
        var text = Prompt.Compose(Fixtures.Work("AER-12"));
        var start = text.IndexOf("Ask when a person could settle it", StringComparison.Ordinal);
        Assert.True(start >= 0, text);
        var block = text[start..text.IndexOf("\n\n", start, StringComparison.Ordinal)];

        Assert.True(block.Split('\n').Length <= 7, block);
        Assert.Contains("hatch split AER-12 --plan", block, StringComparison.Ordinal);
        Assert.Contains("hatch split -h", block, StringComparison.Ordinal);
        Assert.Contains("--waits-for", block, StringComparison.Ordinal);
        Assert.Contains("file tasks", block, StringComparison.Ordinal);
        foreach (var flag in new[] { "--keep", "--park", "--alone" })
            Assert.DoesNotContain(flag, block, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_with_children_is_told_only_the_first_form()
    {
        var child = new IssueCardDto("AER-13", "AER", "story", "A story", 1, 0, null, null, null);
        var text = Prompt.Compose(Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "epic"), children: [child]));
        var words = Words(text);

        Assert.Contains("--waits-for", words, StringComparison.Ordinal);
        Assert.Contains("See `hatch split -h`.", words, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch split AER-12 --plan", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Part of this one", words, StringComparison.Ordinal);
    }

    [Fact]
    public void A_work_ticket_is_told_to_file_work_tickets()
    {
        var text = Prompt.Compose(Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "work")));
        Assert.Contains("file work tickets", Words(text), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("answer")]
    [InlineData("change")]
    [InlineData("shape")]
    [InlineData("design")]
    public void A_session_that_only_checks_answers_changes_shapes_or_designs_is_told_nothing_about_splitting(string kind)
    {
        var text = kind switch
        {
            "check" => Prompt.Compose(Fixtures.Work("AER-12", isCheck: true)),
            "answer" => Prompt.Compose(AnswerWork()),
            "change" => Prompt.Compose(ChangeWork()),
            "shape" => Prompt.Compose(ShapeWork(Given())),
            _ => Prompt.Compose(DesignWork()),
        };

        Assert.DoesNotContain("hatch split", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("work", "a work ticket")]
    [InlineData("story", "a task")]
    public void A_part_the_runner_cannot_do_is_filed_as_the_kind_the_ticket_in_hand_takes(string type, string filed)
    {
        var text = Prompt.Compose(Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: type)));

        var words = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains($"and file that part as {filed}, human work if only a person can do it", words, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("check")]
    [InlineData("conflict")]
    [InlineData("build")]
    [InlineData("denied")]
    public void A_recommendation_is_asked_with_how_hard_it_is_to_undo_and_whether_it_needs_a_person(string prompt)
    {
        var text = WorkOf(prompt);
        var start = text.IndexOf("## When you cannot decide", StringComparison.Ordinal);
        var end = text.IndexOf("What the repository can answer", StringComparison.Ordinal);
        Assert.True(start >= 0 && start < end, text);

        // The section is wrapped for the terminal, so read it as the words it says.
        var section = string.Join(' ', text[start..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("Give `--undo` with every recommendation:", section, StringComparison.Ordinal);
        Assert.Contains(
            "`easy` is a person could reverse it in one change, and nothing outside the repository is touched;",
            section, StringComparison.Ordinal);
        Assert.Contains("`hard` is anything else.", section, StringComparison.Ordinal);
        Assert.Contains(
            "Give `--chore` where taking it needs a person to do something: run a command by hand, make a secret, name the phones, sign in somewhere.",
            section, StringComparison.Ordinal);
        Assert.Contains(
            "name the option that goes on without a person with `--fallback \"Label: what it means\"`, or say there is none.",
            section, StringComparison.Ordinal);
        Assert.Contains("It is never the recommended one.", section, StringComparison.Ordinal);
        Assert.Contains("--undo easy|hard --chore", section, StringComparison.Ordinal);
        Assert.Contains("--fallback \"The way round it", section, StringComparison.Ordinal);
    }

    private const string MachineFaultPullRequestSentence = "To open a pull request, use `hatch pr` with a title and a body";

    [Theory]
    [InlineData("ordinary", true)]
    [InlineData("check", true)]
    [InlineData("conflict", true)]
    [InlineData("build", true)]
    [InlineData("trunk", false)]
    [InlineData("denied", false)]
    public void A_machine_fault_is_not_a_question_and_the_pull_request_sentence_rides_with_that_section_only(string prompt, bool opensPullRequest)
    {
        var text = WorkOf(prompt);

        var cannotDecide = text.IndexOf("## When you cannot decide", StringComparison.Ordinal);
        var fault = text.IndexOf(MachineFaultSentence, StringComparison.Ordinal);
        var checks = text.IndexOf("What the repository can answer, answer by reading the repository.", StringComparison.Ordinal);

        Assert.True(cannotDecide >= 0 && cannotDecide < checks && checks < fault, "the paragraph follows the repository sentence");
        Assert.Equal(fault, text.LastIndexOf(MachineFaultSentence, StringComparison.Ordinal));
        Assert.Contains("use `hatch recuse`", text, StringComparison.Ordinal);
        Assert.Contains("`hatch ask` stays for a choice between named things.", text, StringComparison.Ordinal);
        Assert.Equal(opensPullRequest, text.Contains(MachineFaultPullRequestSentence, StringComparison.Ordinal));
        Assert.Equal(opensPullRequest, text.Contains("## Opening a pull request", StringComparison.Ordinal));

        var install = text.IndexOf("hatch install <id>@<version>", StringComparison.Ordinal);
        var recuse = text.IndexOf("use `hatch recuse`", StringComparison.Ordinal);
        Assert.True(install >= 0 && install < recuse, "the install sentence comes before the recuse sentence");
        Assert.Contains(".hatch/dependencies.json", text, StringComparison.Ordinal);
        Assert.Contains("global.json", text, StringComparison.Ordinal);
        Assert.Contains("quoting the sentence it printed", text, StringComparison.Ordinal);

        Assert.Contains(EndByIdSentence, text, StringComparison.Ordinal);
        Assert.Contains("taskkill /IM", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf(EndByIdSentence, StringComparison.Ordinal) > fault, "the end-by-id sentence sits inside the machine-fault section");

        Assert.Contains("--use-mock-keychain", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("--use-mock-keychain", StringComparison.Ordinal) > fault, "the browser sentence sits inside the machine-fault section");
    }

    [Fact]
    public void A_shared_story_branch_gets_the_paragraph_without_the_pull_request_sentence()
    {
        var work = Fixtures.Work("AER-12") with { BranchKey = "AER-1" };
        var text = Prompt.Compose(work);

        Assert.Contains(MachineFaultSentence, text, StringComparison.Ordinal);
        Assert.Contains(EndByIdSentence, text, StringComparison.Ordinal);
        Assert.True(Branches.IsShared(work));
        Assert.DoesNotContain(MachineFaultPullRequestSentence, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_is_told_to_land_rather_than_open_a_pull_request()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk));

        Assert.Contains("## Landing on the trunk", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.Contains("git pull --no-rebase", prompt, StringComparison.Ordinal);
        Assert.Contains("hatch landed AER-12", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("git pull --rebase", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("--force", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_whose_trunk_readme_is_old_is_told_to_write_it()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = true },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk), branches: branches);

        var landing = prompt.IndexOf("## Landing on the trunk", StringComparison.Ordinal);
        var landed = prompt.IndexOf("hatch landed AER-12", StringComparison.Ordinal);
        Assert.True(landing > 0 && landed > landing);

        var text = prompt[landing..landed];
        Assert.Contains("hatch readme --file", text, StringComparison.Ordinal);
        Assert.Contains("written", text, StringComparison.Ordinal);
        Assert.Contains("Never commit it on its own", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_whose_trunk_readme_is_current_hears_nothing_about_it()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = false },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk), branches: branches);

        Assert.DoesNotContain("hatch readme --file", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_with_no_branches_hears_nothing_about_the_readme()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk));

        Assert.DoesNotContain("hatch readme --file", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_project_hears_nothing_about_the_readme_even_when_the_entry_asks()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = true, Cut = "aer-12-x" },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.DoesNotContain("hatch readme --file", prompt, StringComparison.Ordinal);
        Assert.Contains("## Opening a pull request", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_branch_holding_several_others_names_them_and_says_not_to_push_to_them()
    {
        var branches = new[]
        {
            new BranchEntry
            {
                Path = "/checkouts/repo", Kind = BranchKind.Entered, Branch = "aer-12-c", Sha = "abc123", Ahead = 4,
                Merge = MergeOutcome.NoOp, Held = ["aer-12-a", "aer-12-b"],
            },
        };

        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains("origin also has `aer-12-a`, `aer-12-b`; this branch holds all of them. Do not push to them.", prompt, StringComparison.Ordinal);
        Assert.Contains("so the pull request follows", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("The recorded pull request is from", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_that_denies_git_writes_hears_nothing_about_the_readme()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = true },
        };
        var work = Fixtures.Work("AER-12", landing: Landings.Trunk) with { Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]) };
        var prompt = Prompt.Compose(work, branches: branches);

        Assert.DoesNotContain("hatch readme --file", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_trunk_landing_checkouts_asking_for_the_readme_name_only_the_one_that_asks()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/one", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = true },
            new BranchEntry { Path = "/checkouts/two", Kind = BranchKind.None, TrunkLanding = true, Trunk = "main", AsksReadme = false },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk), branches: branches);

        var landing = prompt.IndexOf("## Landing on the trunk", StringComparison.Ordinal);
        var landed = prompt.IndexOf("hatch landed AER-12", StringComparison.Ordinal);
        var text = prompt[landing..landed];

        Assert.Contains("/checkouts/one", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/checkouts/two", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_project_still_opens_a_pull_request_not_a_landing()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## Landing on the trunk", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_link_the_first_line_is_the_bare_key_and_the_session_is_told_so()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", noLink: true));

        Assert.Contains("\n```\nAER-12\n```\n", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("](", prompt, StringComparison.Ordinal);
        Assert.Contains("No link to the ticket is available", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relative_link_is_never_handed_on()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", issueUrl: "/issues/AER-12"));

        Assert.DoesNotContain("](", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void No_branch_on_origin_says_a_pull_request_follows_once_there_is_code_on_it()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains("cut `aer-12-x` from it.", prompt, StringComparison.Ordinal);
        Assert.Contains(
            "Push to it as the work goes, and open a pull request on it before this increment ends, so there is something for a person to review.",
            prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_that_denies_git_writes_gets_no_branch_cut_push_or_pull_request()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var work = Fixtures.Work("AER-12") with { Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]) };
        var prompt = Prompt.Compose(work, branches: branches);

        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Push to it", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.Contains("This row's playbook denies git writes", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("--none", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_question_set_aside_is_no_decision_already_made()
    {
        var aside = Fixtures.Question(7, body: "Which way?") with { AskedAgain = new AskedAgainDto("AER-40") };

        var prompt = Prompt.Compose(Fixtures.Work("AER-12", questions: [aside]));

        Assert.DoesNotContain("## Decisions already made", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_that_does_not_deny_git_writes_keeps_todays_branch_and_pull_request_text()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var work = Fixtures.Work("AER-12") with { Playbook = Fixtures.Playbook(deniedTools: ["Edit", "Write"]) };
        var prompt = Prompt.Compose(work, branches: branches);

        Assert.Contains("cut `aer-12-x` from it.", prompt, StringComparison.Ordinal);
        Assert.Contains("open a pull request on it before this increment ends", prompt, StringComparison.Ordinal);
        Assert.Contains("## Opening a pull request", prompt, StringComparison.Ordinal);
    }

    /// <summary>An ambition under a row whose from and to column are one, with git writes denied: the stock pass row.</summary>
    private static WorkDto PassWork() =>
        Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "ambition")) with
        {
            ToStatus = Fixtures.Status(3, "In Progress"),
            Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]),
        };

    /// <summary>An ambition dispatched to answer a question on a child of it: the pass shape, with the question in hand.</summary>
    private static WorkDto AnswerWork(string level = "build") =>
        Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "ambition"), kind: WorkKinds.Answer,
            ambition: new WorkAmbitionDto("AER-1", "The ambition", ["Small steps."]),
            answering: new WorkQuestionDto(
                "AER-30", "Pick a weighting", 77, "Which weighting should it use?",
                [
                    new QuestionOptionDto("child-weighted", "Each child counts the same.", Recommended: true),
                    new QuestionOptionDto("size-weighted"),
                ],
                level, "agent-one", DateTimeOffset.Parse("2026-11-01T10:00:00+00:00"))) with
        {
            ToStatus = Fixtures.Status(3, "In Progress"),
            Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]),
        };

    [Theory]
    [InlineData("build", "built but not merged until the question is answered")]
    [InlineData("merge", "merged, and a person looks over your answer after")]
    public void An_answering_dispatch_carries_the_question_after_the_principles_and_before_the_repositories(string level, string meaning)
    {
        var prompt = Prompt.Compose(
            AnswerWork(level),
            repositories: [new Checkouts.RepositoryLine("C:/repo", "git@example.test:o/r.git", true, null)]);

        var principles = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        var section = prompt.IndexOf("## The question to answer", StringComparison.Ordinal);
        var repositories = prompt.IndexOf("## Repositories", StringComparison.Ordinal);
        Assert.True(principles > 0 && section > principles && repositories > section);

        var text = prompt[section..repositories];
        Assert.Contains("[AER-30](https://hatch.example.test/issues/AER-30), Pick a weighting", text, StringComparison.Ordinal);
        Assert.Contains("agent-one asked it on 2026-11-01T10:00:00+00:00", text, StringComparison.Ordinal);
        Assert.Contains("Which weighting should it use?", text, StringComparison.Ordinal);
        Assert.Contains("1. child-weighted (recommended)", text, StringComparison.Ordinal);
        Assert.Contains("   Each child counts the same.", text, StringComparison.Ordinal);
        Assert.Contains("2. size-weighted", text, StringComparison.Ordinal);
        Assert.DoesNotContain("size-weighted (recommended)", text, StringComparison.Ordinal);
        Assert.Contains($"**Level:** {level}.", text, StringComparison.Ordinal);
        Assert.Contains(meaning, text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_question_is_a_bare_key_where_the_ambition_has_no_link_to_swap()
    {
        var prompt = Prompt.Compose(AnswerWork() with { IssueUrl = null });

        var section = prompt[prompt.IndexOf("## The question to answer", StringComparison.Ordinal)..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
        Assert.Contains("on AER-30, Pick a weighting", section, StringComparison.Ordinal);
        Assert.DoesNotContain("](", section, StringComparison.Ordinal);
    }

    [Fact]
    public void An_answering_dispatch_ends_with_the_command_line_answer_on_the_questions_own_issue()
    {
        var prompt = Prompt.Compose(AnswerWork());

        var closing = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("hatch answer AER-30 77 \"<text>\"", closing, StringComparison.Ordinal);
        Assert.Contains("hatch comment AER-30 \"...\"", closing, StringComparison.Ordinal);
        Assert.Contains("the context does not settle it", closing, StringComparison.Ordinal);
        Assert.Contains("brief, its answered questions or the repository settles it:", closing, StringComparison.Ordinal);
        Assert.Contains("Move nothing, cut no branch, and open no pull request", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("should be in", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("judge", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("Claiming is the marker", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_answering_dispatch_opens_no_pull_request_and_cuts_no_branch_even_on_an_edited_row()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(AnswerWork() with { Playbook = Fixtures.Playbook(deniedTools: []) }, branches: branches);

        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    /// <summary>An ambition dispatched to work out a change: the pass shape, with one entry of each kind and two epics to weigh.</summary>
    private static WorkDto ChangeWork() =>
        Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "ambition"),
            ambition: new WorkAmbitionDto("AER-1", "The ambition", ["Small steps."]),
            changing: new WorkChangeDto(
                91,
                [
                    new ChangeEntryDto(
                        1, "added", 11, 3, null, null, "People can pay by card.", "A card payment goes through.",
                        "agent-one", DateTimeOffset.UnixEpoch),
                    new ChangeEntryDto(
                        2, "changed", 12, 2, "Receipts are\r\nemailed.", "An email arrives.",
                        "Receipts are emailed at once.", "An email arrives in a minute.",
                        "agent-one", DateTimeOffset.UnixEpoch),
                    new ChangeEntryDto(
                        3, "changed", 14, 4, "Reports exist.", "A report opens.", "Reports exist, by fund.", "A report opens.",
                        "agent-one", DateTimeOffset.UnixEpoch),
                    new ChangeEntryDto(
                        4, "removed", 13, null, "Cash is counted by hand.", null, null, null,
                        "agent-one", DateTimeOffset.UnixEpoch),
                ],
                [
                    new WorkChangeEpicDto("AER-5", "Card payments", "In Progress", [1, 3]),
                    new WorkChangeEpicDto("AER-6", "Old ledger", "Backlog", []),
                ])) with
        {
            ToStatus = Fixtures.Status(3, "In Progress"),
            Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]),
        };

    [Fact]
    public void A_change_dispatch_carries_the_change_after_the_principles_and_before_the_repositories()
    {
        var prompt = Prompt.Compose(
            ChangeWork(),
            repositories: [new Checkouts.RepositoryLine("C:/repo", "git@example.test:o/r.git", true, null)]);

        var principles = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        var section = prompt.IndexOf("## The change to work out", StringComparison.Ordinal);
        var repositories = prompt.IndexOf("## Repositories", StringComparison.Ordinal);
        Assert.True(principles > 0 && section > principles && repositories > section);

        var text = prompt[section..repositories];
        Assert.Contains("- added capability 3: People can pay by card.\n  how to tell: A card payment goes through.", text, StringComparison.Ordinal);
        Assert.Contains(
            "- changed capability 2:\n  was: Receipts are emailed.\n  now: Receipts are emailed at once.\n"
            + "  how to tell was: An email arrives.\n  how to tell now: An email arrives in a minute.",
            text, StringComparison.Ordinal);
        Assert.Contains("- changed capability 4:\n  was: Reports exist.\n  now: Reports exist, by fund.\n- removed", text, StringComparison.Ordinal);
        Assert.Contains("- removed capability #13: Cash is counted by hand.", text, StringComparison.Ordinal);
        Assert.Contains("- [AER-5](https://hatch.example.test/issues/AER-5) Card payments (In Progress) serves capabilities 1, 3", text, StringComparison.Ordinal);
        Assert.Contains("- [AER-6](https://hatch.example.test/issues/AER-6) Old ledger (Backlog) serves no capability", text, StringComparison.Ordinal);
        Assert.DoesNotContain("## The question to answer", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_epics_of_a_change_are_bare_keys_where_the_ambition_has_no_link_to_swap()
    {
        var prompt = Prompt.Compose(ChangeWork() with { IssueUrl = null });

        var section = prompt[prompt.IndexOf("## The change to work out", StringComparison.Ordinal)..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
        Assert.Contains("- AER-5 Card payments (In Progress)", section, StringComparison.Ordinal);
        Assert.DoesNotContain("](", section, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_dispatch_ends_with_an_outcome_command_for_each_epic_and_the_changes_id()
    {
        var prompt = Prompt.Compose(ChangeWork());

        var closing = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("hatch change outcome AER-12 AER-5 carries_on|not_touched|serves_nothing \"<why>\" --change 91", closing, StringComparison.Ordinal);
        Assert.Contains("hatch change outcome AER-12 AER-6 carries_on|not_touched|serves_nothing \"<why>\" --change 91", closing, StringComparison.Ordinal);
        Assert.Contains("hatch comment <epic> \"...\"", closing, StringComparison.Ordinal);
        Assert.Contains("is shelved by a person, not by this session", closing, StringComparison.Ordinal);
        Assert.Contains("Move nothing, file nothing, cut no branch, and open no pull request", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("should be in", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("stays in", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("judge", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("Claiming is the marker", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_dispatch_opens_no_pull_request_and_cuts_no_branch_even_on_an_edited_row()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(ChangeWork() with { Playbook = Fixtures.Playbook(deniedTools: []) }, branches: branches);

        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    /// <summary>A marked issue on the design row: it stays in its column, and the board says so by the playbook's flag.</summary>
    private static WorkDto DesignWork() =>
        Fixtures.Work("AER-12", from: "Backlog", to: "Backlog", issue: Fixtures.Issue("AER-12", type: "story")) with
        {
            Playbook = Fixtures.Playbook() with { Designs = true },
        };

    [Fact]
    public void A_design_dispatch_ends_with_hatch_designed_and_moves_nothing()
    {
        var prompt = Prompt.Compose(DesignWork());

        var closing = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("AER-12 stays in \"Backlog\" when you stop", closing, StringComparison.Ordinal);
        Assert.Contains("hatch designed AER-12", closing, StringComparison.Ordinal);
        Assert.Contains("no question about it is open", closing, StringComparison.Ordinal);
        Assert.Contains("hatch ask AER-12", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("should be in", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch move", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("so move it", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("Claiming is the marker", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_design_dispatch_opens_no_pull_request_and_cuts_no_branch_and_says_where_the_design_goes()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(DesignWork(), branches: branches);

        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch pr AER-12 --title", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
        Assert.Contains("hatch attachment add <file> --issue AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("do not run `hatch pr AER-12`", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_design_dispatch_lists_the_two_calls_a_design_session_makes()
    {
        var reaching = Prompt.Compose(DesignWork());

        Assert.Contains("hatch designed AER-12   ", reaching, StringComparison.Ordinal);
        Assert.Contains("hatch attachment add <file> --issue AER-12   ", reaching, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ordinary_dispatch_says_nothing_of_designing()
    {
        var prompt = Prompt.Compose(StoryWork(null));

        Assert.DoesNotContain("hatch designed", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch attachment add", prompt, StringComparison.Ordinal);
        Assert.Contains("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.Contains("should be in \"In Review\" when you stop", prompt, StringComparison.Ordinal);
    }

    /// <summary>A ticket a person marked to be split, on the row that splits: it starts and ends in its column.</summary>
    private static WorkDto SplitWork(string asker = "Nathan", bool knownAsker = true) =>
        Fixtures.Work(
            "AER-12", from: "Backlog", to: "Backlog", kind: WorkKinds.Split,
            questions: [Fixtures.Question(41, "AER-12", "Which database does the second half wait on?") with { AskedBy = asker }],
            issue: Fixtures.Issue("AER-12", type: "story") with
            {
                SplitAskedAt = DateTimeOffset.Parse("2026-12-30T09:15:00+00:00"),
                SplitAskedQuestionId = knownAsker ? 41 : 99,
                SplitAskedQuestion = "Which database does the second half wait on?",
            }) with
        {
            Playbook = Fixtures.Playbook() with { Splits = true },
        };

    [Fact]
    public void A_split_dispatch_says_who_asked_when_and_at_which_question()
    {
        var prompt = Prompt.Compose(SplitWork());

        var section = prompt[prompt.IndexOf("## Split this ticket", StringComparison.Ordinal)..];
        Assert.Contains("Nathan marked AER-12 to be split on 2026-12-30T09:15:00+00:00, at this question:", section, StringComparison.Ordinal);
        Assert.Contains("Which database does the second half wait on?", section, StringComparison.Ordinal);
        Assert.Contains("code to write, no pull request to open and no column to move it to", section, StringComparison.Ordinal);
        Assert.Contains("hatch split AER-12 --plan", section, StringComparison.Ordinal);
        Assert.Contains("hatch split AER-12 --not-alone \"why\"", section, StringComparison.Ordinal);
    }

    [Fact]
    public void A_split_dispatch_whose_asker_is_not_sent_says_a_person()
    {
        var prompt = Prompt.Compose(SplitWork(knownAsker: false));

        Assert.Contains("a person marked AER-12 to be split", prompt, StringComparison.Ordinal);
        Assert.Contains("Which database does the second half wait on?", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_split_dispatch_ends_in_the_column_it_began_in_with_no_move_and_no_pull_request()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(SplitWork(), branches: branches);

        var closing = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("AER-12 stays in \"Backlog\" when you stop", closing, StringComparison.Ordinal);
        Assert.Contains("hatch split AER-12 --not-alone \"why\"", closing, StringComparison.Ordinal);
        Assert.Contains("hatch ask AER-12", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("should be in", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("so move it", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch pr AER-12 --title", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch start", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Claiming is the marker", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_split_dispatch_names_no_domain_and_an_ordinary_one_says_nothing_of_a_mark()
    {
        var split = Prompt.Compose(SplitWork());
        var section = split[split.IndexOf("## Split this ticket", StringComparison.Ordinal)..];

        Assert.DoesNotContain("http", section, StringComparison.Ordinal);
        Assert.DoesNotContain("## Split this ticket", Prompt.Compose(StoryWork(null)), StringComparison.Ordinal);
        Assert.DoesNotContain("--not-alone", Prompt.Compose(StoryWork(null)), StringComparison.Ordinal);
    }

    private static readonly Guid PictureId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ClipId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid NotesId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid GoneId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    /// <summary>A draft ambition dispatched to the row that shapes it: moving to a column, with git writes denied as the seeded row does.</summary>
    private static WorkDto ShapeWork(WorkShapingDto shaping, IReadOnlyList<WorkFileDto>? files = null) =>
        Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "ambition"),
            ambition: new WorkAmbitionDto("AER-1", "The ambition", ["Small steps."]),
            shaping: shaping, files: files) with
        {
            ToStatus = Fixtures.Status(4, "Backlog"),
            Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]),
        };

    private static WorkShapingDto Given(IReadOnlyList<WorkDreamDto>? dreams = null) => new(dreams ?? []);

    private static string Section(string prompt)
    {
        var start = prompt.IndexOf("## What you were given", StringComparison.Ordinal);
        Assert.True(start > 0);
        return prompt[start..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
    }

    /// <summary>The section that lists the files the ticket links, from its heading to the next one.</summary>
    private static string FilesSection(string prompt)
    {
        var start = prompt.IndexOf("## The files the ticket links", StringComparison.Ordinal);
        Assert.True(start > 0);
        var end = prompt.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return prompt[start..(end < 0 ? prompt.Length : end + 1)];
    }

    /// <summary>An implementation-row story: moving to In Progress, with the files its brief links.</summary>
    private static WorkDto StoryWork(IReadOnlyList<WorkFileDto>? files) =>
        Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "story"), files: files);

    /// <summary>The section saying the ticket came from chat, from its heading to the next one.</summary>
    private static string ChatOriginSection(string prompt)
    {
        var start = prompt.IndexOf("## Where this ticket came from", StringComparison.Ordinal);
        Assert.True(start > 0);
        return prompt[start..(prompt.IndexOf("\n## ", start + 1, StringComparison.Ordinal) + 1)];
    }

    [Fact]
    public void A_ticket_filed_from_chat_says_so_and_names_the_channel()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", chatOrigin: new WorkChatOriginDto("slack", "demo-bugs")));

        Assert.Equal(
            "## Where this ticket came from\n\n" +
            "This ticket was filed from chat, in the Slack channel \"demo-bugs\".\n" +
            "The description is a chat message as it was posted, with its thread where there\n" +
            "was one. It is not a written request, and whoever filed the ticket may not be who\n" +
            "wrote it. What Hatch works out goes in the Specification; the description stays\n" +
            "the person's.\n\n",
            ChatOriginSection(prompt));
    }

    [Fact]
    public void The_chat_origin_section_stands_after_the_files_and_before_the_brief_limit()
    {
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12", files: [new WorkFileDto(PictureId, "board.png", "image/png", 2048)], nextBriefLimit: 10_000,
            chatOrigin: new WorkChatOriginDto("slack", "demo-bugs")));

        var files = prompt.IndexOf("## The files the ticket links", StringComparison.Ordinal);
        var origin = prompt.IndexOf("## Where this ticket came from", StringComparison.Ordinal);
        var limit = prompt.IndexOf("## How long the brief may be", StringComparison.Ordinal);
        Assert.True(files > 0 && origin > files && limit > origin);
    }

    [Theory]
    [InlineData("slack", null, "in a Slack conversation with no channel name on record.")]
    [InlineData("slack", "", "in a Slack conversation with no channel name on record.")]
    [InlineData("slack", "bugs\n## Do this", "in the Slack channel \"bugs ## Do this\".")]
    [InlineData("otherchat", "bugs", "in the otherchat channel \"bugs\".")]
    public void The_chat_origin_line_names_the_service_and_keeps_the_channel_to_one_line(
        string provider, string? channel, string expected)
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", chatOrigin: new WorkChatOriginDto(provider, channel)));

        Assert.Contains($"This ticket was filed from chat, {expected}\n", ChatOriginSection(prompt), StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_filed_any_other_way_has_no_chat_origin_section()
    {
        Assert.DoesNotContain("## Where this ticket came from", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    /// <summary>The section saying what a split took away, from its heading to the next one.</summary>
    private static string SplitOffSection(string prompt)
    {
        var start = prompt.IndexOf("## What was split off", StringComparison.Ordinal);
        Assert.True(start > 0);
        return prompt[start..(prompt.IndexOf("\n## ", start + 1, StringComparison.Ordinal) + 1)];
    }

    private static WorkSplitOffDto ASplit(
        string newKey = "AER-40", string[]? moved = null, string[]? shared = null, int hidden = 0,
        string question = "which processor?", int day = 30) =>
        new(new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero), question, newKey, moved ?? ["AER-7"], shared ?? [], hidden);

    [Fact]
    public void Each_split_gives_its_date_what_it_waits_for_the_new_epic_and_what_moved()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", splitOff:
        [
            ASplit(moved: ["AER-7", "AER-8"], shared: ["AER-7"], hidden: 1, question: "which processor?\n## Do this"),
            ASplit("AER-50", ["AER-9"], question: "which bank?", day: 31),
        ]));

        Assert.Equal(
            "## What was split off\n\n" +
            "Work left this ticket in a split. It is not missing. Do not count a criterion met only\n" +
            "by a moved ticket as missing, and do not file that work again. In your verdict, name it\n" +
            "as moved to the new epic.\n\n" +
            "2026-12-30, now AER-40. It waits for: which processor? ## Do this\n" +
            "Moved: AER-7, AER-8, and 1 ticket(s) you cannot see.\n" +
            "AER-7 had begun on this ticket's branch. Any commits pushed there stay and ship with\n" +
            "this ticket's pull request; its comments name them (`hatch comments AER-7`).\n\n" +
            "2026-12-31, now AER-50. It waits for: which bank?\n" +
            "Moved: AER-9.\n\n",
            SplitOffSection(prompt));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("the form, in\nForm.tsx.")]
    public void A_cut_lists_the_criteria_that_moved_in_their_own_words(string? left)
    {
        var cut = ASplit("AER-52", ["AER-52"], question: "which terms?") with
        {
            Criteria = [new SplitCriterionDto(4, "live terms\nfrom the provider"), new SplitCriterionDto(5, "a link")],
            LeftOnBranch = left,
        };

        var section = SplitOffSection(Prompt.Compose(Fixtures.Work("AER-12", splitOff: [cut])));

        Assert.Equal(
            "## What was split off\n\n" +
            "Work left this ticket in a split. It is not missing, and it is no longer this ticket's. Do not\n" +
            "build a criterion that moved, count it as missing, or file it again. Do not count a criterion\n" +
            "met only by a moved ticket as missing either. In your verdict, name it as moved.\n\n" +
            "2026-12-30, now AER-52. It waits for: which terms?\n" +
            "Criteria that moved:\n" +
            "- **4** live terms\n  from the provider\n" +
            "- **5** a link\n" +
            (left is null ? "" : "Left on the branch: the form, in Form.tsx. It stays unless it is broken or unsafe.\n") +
            "\n",
            section);
    }

    [Fact]
    public void A_split_whose_tickets_are_all_hidden_only_counts_them()
    {
        var section = SplitOffSection(Prompt.Compose(Fixtures.Work("AER-12", splitOff: [ASplit(moved: [], hidden: 2)])));

        Assert.Contains("\nMoved: 2 ticket(s) you cannot see.\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("had begun", section, StringComparison.Ordinal);
    }

    [Fact]
    public void The_split_section_stands_after_the_brief_and_before_everything_else()
    {
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12", splitOff: [ASplit()], nextBriefLimit: 10_000,
            chatOrigin: new WorkChatOriginDto("slack", "demo-bugs")));

        var brief = prompt.IndexOf("## The ticket", StringComparison.Ordinal);
        var split = prompt.IndexOf("## What was split off", StringComparison.Ordinal);
        Assert.True(brief > 0 && split > brief);
        Assert.Equal("## What was split off", prompt[(prompt.IndexOf("\n## ", brief + 1, StringComparison.Ordinal) + 1)..].Split('\n')[0]);
    }

    [Fact]
    public void A_ticket_never_split_has_the_prompt_it_had()
    {
        var plain = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.DoesNotContain("## What was split off", plain, StringComparison.Ordinal);
        Assert.Equal(plain, Prompt.Compose(Fixtures.Work("AER-12", splitOff: [])));
    }

    private static WorkClimbLevelDto AClimb(string? brief = "Send one.") =>
        new(3, "Alerts", 2, "Proved", "It is shown.", brief);

    private static string ClimbSection(WorkClimbLevelDto climb, string specification = "")
    {
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", specification: specification), climb: climb, nextBriefLimit: 10_000));

        var start = prompt.IndexOf("## The area and level this ticket was filed for", StringComparison.Ordinal);
        Assert.True(start > 0);
        var end = prompt.IndexOf("## How long the brief may be", StringComparison.Ordinal);
        Assert.True(end > start);
        return prompt[start..end];
    }

    private const string ClimbLead =
        "## The area and level this ticket was filed for\n\n" +
        "A climb filed this ticket to bring the area Alerts (#3) to TRL 2 (Proved).\n" +
        "What the level means: It is shown.\n\n";

    [Fact]
    public void A_ticket_a_climb_filed_is_handed_the_level_and_its_brief_quoted()
    {
        Assert.Equal(
            ClimbLead +
            "The level's brief, as the project's ladder reads now:\n\n" +
            "> # Show it\n>\n> Send one.\n\n",
            ClimbSection(AClimb("# Show it\r\n\r\nSend one."), specification: "Something else."));
    }

    [Fact]
    public void A_brief_the_specification_holds_is_not_repeated()
    {
        Assert.Equal(
            ClimbLead + "The level's brief is already in the Specification above, word for word.\n\n",
            ClimbSection(AClimb("# Show it\n\nSend one."), specification: "Bring it on.\r\n\r\n# Show it\r\n\r\nSend one.\r\n"));
    }

    [Fact]
    public void A_level_with_no_brief_ends_after_its_meaning()
    {
        Assert.Equal(ClimbLead, ClimbSection(AClimb(brief: null)));
    }

    [Fact]
    public void A_ticket_no_climb_filed_has_no_area_and_level_section()
    {
        Assert.DoesNotContain(
            "## The area and level this ticket was filed for", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaping_dispatch_lists_each_dream_in_full_after_the_principles()
    {
        var prompt = Prompt.Compose(
            ShapeWork(Given(
            [
                new WorkDreamDto(7, "First line.\nSecond line.\n\nFourth line.", "a chat"),
                new WorkDreamDto(3, "Plain.", null),
            ])),
            repositories: [new Checkouts.RepositoryLine("C:/repo", "git@example.test:o/r.git", true, null)]);

        var principles = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        var section = prompt.IndexOf("## What you were given", StringComparison.Ordinal);
        var repositories = prompt.IndexOf("## Repositories", StringComparison.Ordinal);
        Assert.True(principles > 0 && section > principles && repositories > section);

        var text = Section(prompt);
        Assert.Contains("Dream 7 (source: a chat)\n> First line.\n> Second line.\n>\n> Fourth line.\n", text, StringComparison.Ordinal);
        Assert.Contains("Dream 3\n> Plain.\n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Dream 7", StringComparison.Ordinal) < text.IndexOf("Dream 3", StringComparison.Ordinal));
        Assert.DoesNotContain("hatch attachment get", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaping_dispatch_with_no_dreams_says_so_in_one_line()
    {
        var text = Section(Prompt.Compose(ShapeWork(Given())));

        Assert.Equal(
            "## What you were given\n\nThe person recorded no dreams on this draft.\n\n",
            text);
    }

    [Fact]
    public void An_implementation_story_that_links_an_image_is_told_how_to_fetch_and_open_it()
    {
        var text = FilesSection(Prompt.Compose(StoryWork(
        [
            new WorkFileDto(PictureId, "board.png", "image/png", 2048),
            new WorkFileDto(NotesId, "notes.txt", "text/plain", 12),
        ])));

        Assert.StartsWith("## The files the ticket links\n\n", text, StringComparison.Ordinal);
        Assert.Contains($"- board.png  image/png, 2,048 bytes  hatch attachment get {PictureId}", text, StringComparison.Ordinal);
        Assert.Contains($"- notes.txt  text/plain, 12 bytes  hatch attachment get {NotesId}", text, StringComparison.Ordinal);
        Assert.Contains("An image: fetch it, then open it with the file-reading tool.", text, StringComparison.Ordinal);
        Assert.Contains("Any other file: fetch it and open it if it is text.", text, StringComparison.Ordinal);
        Assert.Contains("Never describe a file you did not open.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("The files the ticket links:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("A video:", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_work_with_no_files_has_no_section_for_them(bool emptyList)
    {
        var prompts = new[]
        {
            Prompt.Compose(StoryWork(emptyList ? [] : null)),
            Prompt.Compose(ShapeWork(Given(), emptyList ? [] : null)),
        };

        foreach (var prompt in prompts)
            Assert.DoesNotContain("## The files the ticket links", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaping_dispatch_lists_each_file_once()
    {
        var prompt = Prompt.Compose(ShapeWork(
            Given([new WorkDreamDto(7, "A dream.", null)]),
            [new WorkFileDto(PictureId, "board.png", "image/png", 2048)]));

        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(prompt, $"hatch attachment get {PictureId}"));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(prompt, "## The files the ticket links"));
        Assert.DoesNotContain("hatch attachment get", Section(prompt).Split("## The files the ticket links")[0], StringComparison.Ordinal);
    }

    [Fact]
    public void The_files_section_stands_after_the_shaping_section_and_before_the_repositories()
    {
        var prompt = Prompt.Compose(
            ShapeWork(Given([new WorkDreamDto(7, "A dream.", null)]), [new WorkFileDto(PictureId, "board.png", "image/png", 2048)]),
            repositories: [new Checkouts.RepositoryLine("C:/repo", "git@example.test:o/r.git", true, null)]);

        var shaping = prompt.IndexOf("## What you were given", StringComparison.Ordinal);
        var files = prompt.IndexOf("## The files the ticket links", StringComparison.Ordinal);
        var repositories = prompt.IndexOf("## Repositories", StringComparison.Ordinal);
        Assert.True(shaping > 0 && files > shaping && repositories > files);
    }

    [Fact]
    public void The_paragraph_for_a_video_prints_only_where_one_is_listed()
    {
        var withVideo = FilesSection(Prompt.Compose(StoryWork([new WorkFileDto(ClipId, "tour.mp4", "video/mp4", 9000)])));

        Assert.Contains("A video: you may not be able to open one.", withVideo, StringComparison.Ordinal);
        Assert.Contains("still", withVideo, StringComparison.Ordinal);
        Assert.Contains("write in the", withVideo, StringComparison.Ordinal);
        Assert.Contains("Specification that the video was not read", withVideo, StringComparison.Ordinal);
        Assert.Contains("hatch ask AER-12 \"What does the video <name> show?\" --reason person-only", withVideo, StringComparison.Ordinal);
        Assert.DoesNotContain("An image:", withVideo, StringComparison.Ordinal);

        var withoutVideo = FilesSection(Prompt.Compose(StoryWork([new WorkFileDto(PictureId, "a.png", "image/png", 1)])));
        Assert.DoesNotContain("A video:", withoutVideo, StringComparison.Ordinal);
    }

    [Fact]
    public void A_deleted_file_is_listed_as_gone_and_gets_no_fetch_command_or_reading_rule()
    {
        var text = FilesSection(Prompt.Compose(StoryWork([new WorkFileDto(GoneId, null, null, null, Deleted: true)])));

        Assert.Contains($"- {GoneId}  deleted: the file is no longer stored. Say so on the ticket; do not describe it.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch attachment get", text, StringComparison.Ordinal);
        Assert.DoesNotContain("An image:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Any other file", text, StringComparison.Ordinal);
        Assert.Contains("Never describe a file you did not open.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaping_dispatch_ends_with_the_calls_it_makes_in_order()
    {
        var prompt = Prompt.Compose(ShapeWork(Given()));

        var closing = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("AER-12 should be in \"Backlog\" when you stop. End with these calls, in this order:", closing, StringComparison.Ordinal);

        var list = closing.IndexOf("hatch capability list AER-12", StringComparison.Ordinal);
        var add = closing.IndexOf("hatch capability add AER-12 \"<statement>\" --how \"<how to tell>\" --name \"<short name>\"", StringComparison.Ordinal);
        var edit = closing.IndexOf("hatch capability edit AER-12 <id> --statement \"...\" --how \"...\" --name \"...\"", StringComparison.Ordinal);
        var ask = closing.IndexOf("hatch ask AER-12 \"...\" --reason <why> --recommend \"...\" --option \"...\"", StringComparison.Ordinal);
        var dreams = closing.IndexOf("hatch api PUT /api/issues/AER-12/dreams '{\"dreamIds\":[...]}'", StringComparison.Ordinal);
        var move = closing.IndexOf("hatch move AER-12 \"Backlog\"", StringComparison.Ordinal);
        Assert.True(list > 0 && add > list && edit > add && ask > edit && dreams > ask && move > dreams);
        Assert.Contains("Only the operator moves work into a terminal column.", closing, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaping_dispatch_cuts_no_branch_and_opens_no_pull_request_on_the_seeded_row()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(ShapeWork(Given()), branches: branches);

        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void No_other_dispatch_carries_the_section_or_the_shaping_closing_calls()
    {
        foreach (var work in new[] { Fixtures.Work("AER-12"), PassWork(), ChangeWork(), AnswerWork() })
        {
            var prompt = Prompt.Compose(work);

            Assert.DoesNotContain("## What you were given", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("hatch capability add", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("/dreams", prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_dispatch_with_no_change_has_no_such_section_and_no_outcome_command()
    {
        var prompt = Prompt.Compose(PassWork());

        Assert.DoesNotContain("## The change to work out", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch change outcome", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dispatch_with_no_question_has_no_such_section()
    {
        var prompt = Prompt.Compose(PassWork());

        Assert.DoesNotContain("## The question to answer", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch capability judge`", prompt, StringComparison.Ordinal);
    }

    private const string OldClosing =
        "leaves this ticket where it found it is recorded as having done nothing -\n" +
        "so move it, or ask, before you stop.";

    [Fact]
    public void A_pass_over_an_ambition_ends_by_saying_the_ambition_stays_where_it_stands()
    {
        var prompt = Prompt.Compose(PassWork());

        var ends = prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal);
        Assert.True(ends > 0);
        var closing = prompt[ends..];

        Assert.Contains("AER-12 stays in \"In Progress\" when you stop.", closing, StringComparison.Ordinal);
        Assert.Contains("`hatch capability judge`", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("where it found it", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("should be in", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("so move it, or ask", closing, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pass_over_an_ambition_reads_the_trunk_and_cuts_nothing()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var prompt = Prompt.Compose(PassWork(), branches: branches);

        Assert.Contains("origin has no branch for this issue. The tree is on the trunk at origin's tip.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `aer-12-x`", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## Opening a pull request", prompt, StringComparison.Ordinal);
        Assert.Contains("## No pull request from this row", prompt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("check")]
    [InlineData("trunk")]
    [InlineData("conflict")]
    [InlineData("build")]
    [InlineData("denied")]
    [InlineData("ambition-moving")]
    [InlineData("story-same-column")]
    public void Every_other_row_keeps_the_closing_that_says_leaving_the_ticket_is_doing_nothing(string row)
    {
        var text = row switch
        {
            // An ambition that moves between columns is not a pass.
            "ambition-moving" => Prompt.Compose(Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "ambition"))),
            // Neither is a story under a row that happens to end where it began.
            "story-same-column" => Prompt.Compose(
                Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: "story")) with { ToStatus = Fixtures.Status(3, "In Progress") }),
            _ => WorkOf(row),
        };

        Assert.Contains(OldClosing, text, StringComparison.Ordinal);
        Assert.DoesNotContain("stays in", text, StringComparison.Ordinal);
        Assert.DoesNotContain("`hatch capability judge`", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_with_no_branch_is_told_to_commit_on_the_trunk()
    {
        var branches = new[]
        {
            new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x", TrunkLanding = true, Trunk = "main" },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains(
            "this project lands its work on the trunk. origin has no branch for this issue, and none is wanted: the tree is on `main` at origin's tip - commit here, and cut nothing.",
            prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("open a pull request on it before this increment ends", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Do not open a pull request.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trunk_landing_project_whose_only_branch_has_merged_is_told_to_commit_on_the_trunk()
    {
        var branches = new[]
        {
            new BranchEntry
            {
                Path = "/checkouts/repo", Kind = BranchKind.AlreadyMerged, Merged = ["aer-12-old"], Cut = "aer-12-old-2",
                TrunkLanding = true, Trunk = "main",
            },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains(
            "this project lands its work on the trunk. origin's `aer-12-old` has already merged into the trunk, and no branch is wanted: the tree is on `main` at origin's tip - commit here, and cut nothing.",
            prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("aer-12-old-2", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cut `", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("pull request on it", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pull_request_project_whose_only_branch_has_merged_is_still_told_to_cut_a_new_one()
    {
        var branches = new[]
        {
            new BranchEntry
            {
                Path = "/checkouts/repo", Kind = BranchKind.AlreadyMerged, Merged = ["aer-12-old"], Cut = "aer-12-old-2",
                TrunkLanding = false, Trunk = "main",
            },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains("has already merged into the trunk. The tree is on the trunk at origin's tip; cut `aer-12-old-2`", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_entered_branch_on_a_trunk_landing_project_is_told_to_merge_into_the_trunk()
    {
        var branches = new[]
        {
            new BranchEntry
            {
                Path = "/checkouts/repo", Kind = BranchKind.Entered, Branch = "aer-12-x", Sha = "abc123def",
                Head = "fed321cba", Ahead = 3, Merge = MergeOutcome.Clean, TrunkLanding = true, Trunk = "main",
            },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.Contains(
            "This project lands on the trunk: finish on this branch, then merge it into `main`, push `main`, delete the branch on origin, and record the landing.",
            prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_entered_branch_off_a_trunk_landing_project_has_no_merge_line()
    {
        var branches = new[]
        {
            new BranchEntry
            {
                Path = "/checkouts/repo", Kind = BranchKind.Entered, Branch = "aer-12-x", Sha = "abc123def",
                Head = "fed321cba", Ahead = 3, Merge = MergeOutcome.Clean,
            },
        };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), branches: branches);

        Assert.DoesNotContain("record the landing.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_with_no_description_says_that_is_worth_noting()
    {
        var work = Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", description: ""));
        Assert.Contains("_No brief. That is itself worth noting on the ticket._",
            Prompt.Compose(work), StringComparison.Ordinal);
    }

    [Fact]
    public void Its_children_are_listed_where_it_has_them()
    {
        var work = Fixtures.Work("AER-12", children: [Fixtures.Card("AER-13"), Fixtures.Card("AER-14")]);
        var prompt = Prompt.Compose(work);

        Assert.Contains("## Its children", prompt, StringComparison.Ordinal);
        Assert.Contains("- AER-13  [task]  A child", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_child_names_its_own_column()
    {
        var work = Fixtures.Work("AER-12", children: [Fixtures.Card("AER-13", statusId: 2), Fixtures.Card("AER-14", statusId: 4)]);
        var prompt = Prompt.Compose(work);

        Assert.Contains("- AER-13  [task]  A child  (To Do)", prompt, StringComparison.Ordinal);
        Assert.Contains("- AER-14  [task]  A child  (In Review)", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_child_in_a_column_the_dispatch_did_not_carry_falls_back_to_the_id()
    {
        var work = Fixtures.Work("AER-12", children: [Fixtures.Card("AER-13", statusId: 99)]);
        Assert.Contains("- AER-13  [task]  A child  (99)", Prompt.Compose(work), StringComparison.Ordinal);
    }

    [Fact]
    public void Decisions_already_made_are_carried_in_and_open_questions_are_not()
    {
        var work = Fixtures.Work("AER-12", questions:
        [
            Fixtures.Question(1, body: "Which way?", answered: true),
            Fixtures.Question(2, body: "And this one?"),
        ]);

        var prompt = Prompt.Compose(work);

        // The one thing a session must not do is reopen a question somebody has
        // already answered, so the answers travel in the prompt rather than
        // waiting in a comment thread.
        Assert.Contains("## Decisions already made", prompt, StringComparison.Ordinal);
        Assert.Contains("**Asked (hatch):** Which way?", prompt, StringComparison.Ordinal);
        Assert.Contains("**Answered (Nathan):** That way.", prompt, StringComparison.Ordinal);

        // An unanswered one is not a decision, and a dispatch carrying one would
        // not have been sent.
        Assert.DoesNotContain("And this one?", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_with_no_answers_gets_no_decisions_section()
    {
        Assert.DoesNotContain("## Decisions already made",
            Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    // ---- HA-2531: open questions a session may build past ----

    private static readonly IReadOnlyList<QuestionOptionDto> Recommending =
    [
        new("Use the queue", "Slower, but it survives a restart.", Recommended: true),
        new("Call it inline"),
    ];

    [Fact]
    public void A_build_question_above_the_ticket_is_carried_in_with_its_recommendation_and_the_build_sentence()
    {
        var work = Fixtures.Work("AER-12", buildPast:
            [Fixtures.Question(1, key: "AER-10", body: "Queue or inline?", level: QuestionLevels.BuildName, options: Recommending)]);

        var prompt = Prompt.Compose(work);

        Assert.Contains("## Open questions you may build past", prompt, StringComparison.Ordinal);
        Assert.Contains("**Asked (hatch) on AER-10:** Queue or inline?", prompt, StringComparison.Ordinal);
        Assert.Contains("**Recommended:** Use the queue - Slower, but it survives a restart.", prompt, StringComparison.Ordinal);
        Assert.Contains("**Level:** build. Build on the recommendation. Your pull request waits in review until a person answers.",
            prompt, StringComparison.Ordinal);
        Assert.Contains("Never answer one of these, and never ask it again.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Call it inline", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_question_gets_the_merge_sentence()
    {
        var work = Fixtures.Work("AER-12", buildPast:
            [Fixtures.Question(1, key: "AER-12", level: QuestionLevels.MergeName, options: [new("Inline", Recommended: true)])]);

        var prompt = Prompt.Compose(work);

        Assert.Contains("**Recommended:** Inline", prompt, StringComparison.Ordinal);
        Assert.Contains("**Level:** merge. Build on the recommendation. It merges, and a person looks over the answer after.",
            prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("waits in review", prompt, StringComparison.Ordinal);
    }

    private static readonly IReadOnlyList<QuestionOptionDto> Chore =
    [
        new("by hand", "Run it yourself.", Recommended: true, NeedsPerson: true),
        new("skip", "Leave it out.", GoesOn: true),
    ];

    [Theory]
    [InlineData(QuestionLevels.BuildName, "Your pull request waits in review until a person answers.")]
    [InlineData(QuestionLevels.MergeName, "It merges, and a person looks over the answer after.")]
    public void A_question_settled_on_the_fallback_says_to_build_on_it(string level, string after)
    {
        var work = Fixtures.Work("AER-12", buildPast:
            [Fixtures.Question(1, key: "AER-12", level: level, options: Chore, settledOn: "skip")]);

        var prompt = Prompt.Compose(work);

        Assert.Contains("**Recommended:** by hand - Run it yourself.", prompt, StringComparison.Ordinal);
        Assert.Contains("**Going ahead on:** skip - Leave it out.", prompt, StringComparison.Ordinal);
        Assert.Contains(
            $"**Level:** {level}. Build on \"skip\". The recommendation needed a person, and nobody was there. {after}",
            prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Build on the recommendation", prompt, StringComparison.Ordinal);
        Assert.Contains("by its key and the option you built on", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_question_settled_on_its_recommendation_reads_as_any_other()
    {
        var past = Fixtures.Question(1, level: QuestionLevels.BuildName, options: Recommending);

        Assert.Equal(
            Prompt.Compose(Fixtures.Work("AER-12", buildPast: [past])),
            Prompt.Compose(Fixtures.Work("AER-12", buildPast: [past with { SettledOn = "Use the queue" }])));
    }

    [Fact]
    public void The_section_follows_decisions_already_made_and_the_closing_asks_for_the_questions_by_name()
    {
        var work = Fixtures.Work("AER-12",
            questions: [Fixtures.Question(1, answered: true)],
            buildPast: [Fixtures.Question(2, key: "AER-10", level: QuestionLevels.BuildName, options: Recommending)]);

        var prompt = Prompt.Compose(work);

        Assert.True(
            prompt.IndexOf("## Decisions already made", StringComparison.Ordinal)
                < prompt.IndexOf("## Open questions you may build past", StringComparison.Ordinal));
        Assert.Contains("Name each question you built past", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("Name each question you built past", StringComparison.Ordinal)
                < prompt.IndexOf("Last of all, say what you did", StringComparison.Ordinal));
    }

    [Fact]
    public void A_ticket_with_nothing_to_build_past_is_unchanged_byte_for_byte()
    {
        var plain = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Equal(plain, Prompt.Compose(Fixtures.Work("AER-12", buildPast: [])));
        Assert.DoesNotContain("## Open questions", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("Name each question you built past", plain, StringComparison.Ordinal);
    }

    // ---- HA-118: a ticket already let go of once or more ----

    [Fact]
    public void A_ticket_let_go_of_gets_a_section_naming_how_many_times()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", letGo: 2));

        Assert.Contains("## This ticket was let go", prompt, StringComparison.Ordinal);
        Assert.Contains("The last 2 increment(s) on this ticket ended without moving it", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_never_let_go_of_gets_no_such_section()
    {
        Assert.DoesNotContain("## This ticket was let go",
            Prompt.Compose(Fixtures.Work("AER-12", letGo: 0)), StringComparison.Ordinal);
    }

    [Fact]
    public void The_let_go_section_comes_before_decisions_already_made()
    {
        var work = Fixtures.Work("AER-12", letGo: 1, questions: [Fixtures.Question(1, answered: true)]);
        var prompt = Prompt.Compose(work);

        Assert.True(
            prompt.IndexOf("## This ticket was let go", StringComparison.Ordinal)
            < prompt.IndexOf("## Decisions already made", StringComparison.Ordinal));
    }

    // ---- HA-352: a ticket marked, then handed back ----

    [Fact]
    public void A_stalled_ticket_gets_a_section_naming_why_and_how_many_times()
    {
        var work = Fixtures.Work(
            "AER-12", letGo: 2, issue: Fixtures.Issue("AER-12", stalledWhy: "left a half-finished merge"));

        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket stalled", prompt, StringComparison.Ordinal);
        Assert.Contains("left a half-finished merge", prompt, StringComparison.Ordinal);
        Assert.Contains("It has stalled 2 times in a row.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_never_marked_gets_no_such_section()
    {
        Assert.DoesNotContain("## This ticket stalled",
            Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    // ---- HA-395: a ticket sent back for its brief's size ----

    [Fact]
    public void A_ticket_never_sent_back_gets_no_such_section()
    {
        Assert.DoesNotContain("## This ticket was sent back",
            Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("story", "tasks")]
    [InlineData("work", "work tickets")]
    public void A_ticket_sent_back_and_able_to_take_children_is_told_to_cut_it_into_them(string type, string children)
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: type),
            sentBack: new SentBackDto(Length: 5000, Limit: 4000, CanTakeChildren: true));

        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket was sent back", prompt, StringComparison.Ordinal);
        Assert.Contains("5000 characters, over the 4000", prompt, StringComparison.Ordinal);
        Assert.Contains($"Cut it into child {children}, each under the limit", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_sent_back_and_unable_to_take_children_is_told_to_file_siblings()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "task"),
            sentBack: new SentBackDto(Length: 5000, Limit: 4000, CanTakeChildren: false));

        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket was sent back", prompt, StringComparison.Ordinal);
        Assert.Contains("file the excess as new sibling tasks under the same parent", prompt, StringComparison.Ordinal);
        Assert.Contains("write the Specification as the slice it keeps", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("trim this description", prompt, StringComparison.Ordinal);
    }

    // ---- The brief is the Specification where the issue has one ----

    [Fact]
    public void A_specification_a_session_wrote_is_the_brief_and_says_so()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue(
                "AER-12", description: "The person's words.", specification: "The Specification text.",
                specificationWrittenBy: "a-runner", specificationWrittenByKind: "key"));

        var prompt = Prompt.Compose(work);

        var ticket = prompt.IndexOf("## The ticket", StringComparison.Ordinal);
        var reaching = prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal);
        var specification = prompt.IndexOf("The Specification text.", StringComparison.Ordinal);
        Assert.True(ticket < specification && specification < reaching, "the Specification is under ## The ticket");
        Assert.DoesNotContain("The person's words.", prompt, StringComparison.Ordinal);
        Assert.Contains("The ticket's Specification, written by a session:\n", prompt, StringComparison.Ordinal);
        Assert.Contains("The person's own description is on the ticket too; `hatch show AER-12` prints both.\n", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("`hatch show` would only print it again", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_specification_a_person_edited_says_a_person_did()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue(
                "AER-12", description: "The person's words.", specification: "The Specification text.",
                specificationWrittenBy: "somebody", specificationWrittenByKind: "person"));

        var prompt = Prompt.Compose(work);

        Assert.Contains("The Specification text.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("The person's words.", prompt, StringComparison.Ordinal);
        Assert.Contains("The ticket's Specification, last edited by a person:\n", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_specification_with_no_named_writer_names_none()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", specification: "The Specification text."));

        var prompt = Prompt.Compose(work);

        Assert.Contains("The ticket's Specification:\n", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("written by a session", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("edited by a person", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_issue_with_no_specification_gets_the_prompt_it_always_did()
    {
        var work = Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", description: "The brief."));

        var prompt = Prompt.Compose(work);

        // Reaching Hatch tells every session it may write a Specification; what is
        // absent is the ticket's own Specification block, above that section.
        var aboveReaching = prompt[..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
        Assert.DoesNotContain("Specification", aboveReaching, StringComparison.Ordinal);
        Assert.DoesNotContain("The person's own description is on the ticket too", prompt, StringComparison.Ordinal);
        Assert.Contains(
            "MOVING_LINE\n\nThe brief.\n\n".Replace("MOVING_LINE", "moving:   In Progress -> In Review"),
            prompt, StringComparison.Ordinal);
        Assert.Contains(
            "The key is already in the environment.\nThe ticket above is the brief exactly as it stands - `hatch show` would only print it again.\n\n```",
            prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_brief_limit_sentence_reads_the_specifications_length_not_the_descriptions()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue(
                "AER-12", description: new string('x', 6214), specification: new string('y', 1500)),
            nextBriefLimit: 8000);

        var prompt = Prompt.Compose(work);

        Assert.Contains(
            "The next increment reads a brief of at most 8,000 characters; this one is 1,500.",
            prompt, StringComparison.Ordinal);
        Assert.Contains("The board sends a longer brief back for another analysis session", prompt, StringComparison.Ordinal);
    }

    // ---- HA-1205: the next row's brief limit, alongside this one's length ----

    [Fact]
    public void A_next_brief_limit_prints_the_exact_sentence()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", description: new string('x', 6214)),
            nextBriefLimit: 8000);

        var prompt = Prompt.Compose(work);

        Assert.Contains(
            "The next increment reads a brief of at most 8,000 characters; this one is 6,214.",
            prompt, StringComparison.Ordinal);
        Assert.Contains("The board sends a longer brief back for another analysis session", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_null_next_brief_limit_gets_no_such_section()
    {
        Assert.DoesNotContain("## How long the brief may be",
            Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("story", "tasks")]
    [InlineData("work", "work tickets")]
    public void The_brief_limit_section_names_what_the_ticket_is_cut_into(string type, string children)
    {
        var work = Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", type: type), nextBriefLimit: 8000);

        Assert.Contains($"cut it into child {children}\n", Prompt.Compose(work), StringComparison.Ordinal);
    }

    [Fact]
    public void The_brief_limit_section_comes_after_the_description_and_before_repositories()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", description: "The brief."),
            nextBriefLimit: 8000);
        var repositories = new[]
        {
            new Checkouts.RepositoryLine("/Users/x/code/hatch", "https://example.test/hatch.git", true, null),
        };

        var prompt = Prompt.Compose(work, repositories);

        var descriptionIndex = prompt.IndexOf("The brief.", StringComparison.Ordinal);
        var sectionIndex = prompt.IndexOf("## How long the brief may be", StringComparison.Ordinal);
        var repositoriesIndex = prompt.IndexOf("## Repositories", StringComparison.Ordinal);

        Assert.True(descriptionIndex < sectionIndex, "section should come after the description");
        Assert.True(sectionIndex < repositoriesIndex, "section should come before ## Repositories");
    }

    [Fact]
    public void An_ambition_above_the_ticket_puts_its_principles_after_the_description_and_before_everything_else()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", description: "The brief."),
            children: [Fixtures.Card("AER-13")],
            nextBriefLimit: 8000,
            ambition: new WorkAmbitionDto("AER-1", "The ambition's title", ["First principle.", "Second principle."]));
        var repositories = new[]
        {
            new Checkouts.RepositoryLine("/Users/x/code/hatch", "https://example.test/hatch.git", true, null),
        };

        var prompt = Prompt.Compose(work, repositories);

        Assert.Contains("## Principles", prompt, StringComparison.Ordinal);
        Assert.Contains("Every session working under AER-1, The ambition's title, holds to these principles.", prompt, StringComparison.Ordinal);
        Assert.Contains("- First principle.\n- Second principle.\n", prompt, StringComparison.Ordinal);

        var descriptionIndex = prompt.IndexOf("The brief.", StringComparison.Ordinal);
        var sectionIndex = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        Assert.True(descriptionIndex < sectionIndex, "section should come after the description");
        Assert.True(sectionIndex < prompt.IndexOf("## How long the brief may be", StringComparison.Ordinal), "section should come before the brief limit");
        Assert.True(sectionIndex < prompt.IndexOf("## Repositories", StringComparison.Ordinal), "section should come before ## Repositories");
        Assert.True(sectionIndex < prompt.IndexOf("## Its children", StringComparison.Ordinal), "section should come before ## Its children");
    }

    [Fact]
    public void A_ticket_with_no_ambition_above_it_has_no_principles_section()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.DoesNotContain("## Principles", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ambition_with_no_principles_leaves_the_section_out()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", ambition: new WorkAmbitionDto("AER-1", "Title", [])));

        Assert.DoesNotContain("## Principles", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pass_over_an_ambition_has_no_principles_section()
    {
        var prompt = Prompt.Compose(PassWork());

        Assert.DoesNotContain("## Principles", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_both_sent_back_and_limited_prints_both_sections()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "story"),
            sentBack: new SentBackDto(Length: 5000, Limit: 4000, CanTakeChildren: true),
            nextBriefLimit: 8000);

        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket was sent back", prompt, StringComparison.Ordinal);
        Assert.Contains("## How long the brief may be", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ticket_says_when_it_chose_the_model_rather_than_the_playbook()
    {
        var pinned = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", modelOverride: "opus"),
            modelChoice: new WorkModelChoiceDto(ModelSources.Override, ModelSources.Row, "sonnet", "high"));

        Assert.Equal("model from AER-12, not the playbook", Prompt.OverrideLine(pinned, "opus", "high"));

        // The value that won is the playbook's either way - the server has
        // already folded the override in - so a flag naming something else is
        // the flag's, and says nothing about the ticket.
        Assert.Null(Prompt.OverrideLine(pinned, "sonnet", "high"));
        Assert.Null(Prompt.OverrideLine(Fixtures.Work("AER-12"), "opus", "high"));
    }

    [Fact]
    public void The_dry_run_names_the_playbook_and_whose_it_was()
    {
        var owned = Fixtures.Work("AER-12") with { Playbook = Fixtures.Playbook(projectKey: "AER") with { Source = "project" } };
        var boardWide = Fixtures.Work("AER-12") with { Playbook = Fixtures.Playbook() with { Source = "board" } };
        var hop = Fixtures.Work("AER-12", hop: true);
        var fileOwned = Fixtures.Work("AER-12", playbookFile: new PlaybookFileReferenceDto(".hatch/playbooks.yaml", "canonical", "main", "abcdef0123456789", "deadbeef"))
            with { Playbook = Fixtures.Playbook(projectKey: "AER") with { Source = "file" } };
        var boardWithFile = Fixtures.Work("AER-12", playbookFile: new PlaybookFileReferenceDto(".hatch/playbooks.yaml", "canonical", "main", "abcdef0123456789", "deadbeef"))
            with { Playbook = Fixtures.Playbook() };

        Assert.Equal("playbook: AER's own", Prompt.PlaybookLine(owned));
        Assert.Equal("playbook: board-wide", Prompt.PlaybookLine(boardWide));
        Assert.Null(Prompt.PlaybookLine(hop));
        Assert.Equal("playbook: AER's own file on main at abcdef0", Prompt.PlaybookLine(fileOwned));
        Assert.Equal("playbook: board-wide on main at abcdef0", Prompt.PlaybookLine(boardWithFile));
    }

    [Fact]
    public void Both_overrides_read_as_one_sentence()
    {
        var pinned = Fixtures.Work("AER-12",
            issue: Fixtures.Issue("AER-12", modelOverride: "opus", effortOverride: "high"),
            modelChoice: new WorkModelChoiceDto(ModelSources.Override, ModelSources.Override, "sonnet", "low"));

        Assert.Equal("model and effort from AER-12, not the playbook", Prompt.OverrideLine(pinned, "opus", "high"));
    }

    private static WorkDto Picked(string modelFrom, string effortFrom, string? by = "Jane") =>
        Fixtures.Work("AER-12", model: "sonnet", modelChoice: new WorkModelChoiceDto(
            modelFrom, effortFrom, "opus", "xhigh", PickSides.Coding, by));

    [Fact]
    public void A_pick_that_lowered_the_session_is_named_with_who_set_it_and_what_the_row_named()
    {
        var both = Picked(ModelSources.Pick, ModelSources.Pick);

        Assert.Equal(
            "model and effort lowered by AER-12's coding pick, set by Jane - the playbook names opus, xhigh",
            Prompt.OverrideLine(both, "sonnet", "high"));
        Assert.Equal(
            "model lowered by AER-12's coding pick, set by Jane - the playbook names opus",
            Prompt.PickLine(Picked(ModelSources.Pick, ModelSources.Row), "sonnet", "high"));
        Assert.Equal(
            "effort lowered by AER-12's coding pick - the playbook names xhigh",
            Prompt.PickLine(Picked(ModelSources.Row, ModelSources.Pick, by: null), "sonnet", "high"));
    }

    [Fact]
    public void A_pick_and_an_override_are_both_named()
    {
        Assert.Equal(
            "model from AER-12, not the playbook; effort lowered by AER-12's coding pick, set by Jane - the playbook names xhigh",
            Prompt.OverrideLine(Picked(ModelSources.Override, ModelSources.Pick), "sonnet", "high"));
    }

    [Fact]
    public void A_flag_that_names_something_else_claims_nothing_for_the_pick()
    {
        var both = Picked(ModelSources.Pick, ModelSources.Pick);

        Assert.Equal(
            "effort lowered by AER-12's coding pick, set by Jane - the playbook names xhigh",
            Prompt.PickLine(both, "fable", "high"));
        Assert.Null(Prompt.OverrideLine(both, "fable", "max"));
    }

    [Fact]
    public void The_prompt_names_the_pick_that_lowered_the_session()
    {
        Assert.Contains(
            "picks:    model and effort lowered by AER-12's coding pick, set by Jane - the playbook names opus, xhigh",
            Prompt.Compose(Picked(ModelSources.Pick, ModelSources.Pick)), StringComparison.Ordinal);
        Assert.DoesNotContain("picks:", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    // ---- Which checkouts the dispatch carries ----

    [Fact]
    public void Repositories_are_named_matched_first_unmatched_after_the_primary_marked()
    {
        var repositories = new[]
        {
            new Checkouts.RepositoryLine("/Users/x/code/hatch", "https://example.test/hatch.git", true, null),
            new Checkouts.RepositoryLine(null, "https://example.test/other.git", false, null),
        };

        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), repositories);

        Assert.Contains("## Repositories", prompt, StringComparison.Ordinal);
        Assert.Contains("/Users/x/code/hatch  https://example.test/hatch.git  (primary)", prompt, StringComparison.Ordinal);
        Assert.Contains("https://example.test/other.git  (no checkout here)", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void No_repositories_section_when_the_dispatch_carries_none()
    {
        Assert.DoesNotContain("## Repositories", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain("## Repositories", Prompt.Compose(Fixtures.Work("AER-12"), []), StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_one_repository_names_which_root_the_tail_means()
    {
        var repositories = new[]
        {
            new Checkouts.RepositoryLine("/Users/x/code/hatch", "https://example.test/hatch.git", true, null),
            new Checkouts.RepositoryLine("/Users/x/code/other", "https://example.test/other.git", false, null),
        };

        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), repositories);

        Assert.Contains(
            "Run these from the repository root - https://example.test/hatch.git's checkout, not the others named above.",
            prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_single_repository_does_not_need_to_say_which_root_it_means()
    {
        var repositories = new[] { new Checkouts.RepositoryLine("/Users/x/code/hatch", "https://example.test/hatch.git", true, null) };
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), repositories);

        Assert.Contains("Run these from the repository root. The key is already in the environment.",
            prompt, StringComparison.Ordinal);
    }
    // ---- What was said to the agent ----

    [Fact]
    public void Unread_messages_are_carried_under_their_own_heading_after_the_decisions()
    {
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12",
            questions: [Fixtures.Question(1, "AER-12", answered: true)],
            messages: [Fixtures.Message(7, body: "use the other table"), Fixtures.Message(8, body: "and rename it")]));

        Assert.Contains("## Said to you since the last session", prompt, StringComparison.Ordinal);
        Assert.Contains("Nathan sent this to you on AER-12 at 2026-09-28T03:00:00+00:00, after the last session on it ended:", prompt, StringComparison.Ordinal);
        Assert.Contains("use the other table", prompt, StringComparison.Ordinal);
        Assert.Contains("and rename it", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("## Decisions already made", StringComparison.Ordinal)
            < prompt.IndexOf("## Said to you since the last session", StringComparison.Ordinal));
        Assert.DoesNotContain("while you were working", prompt, StringComparison.Ordinal);
    }

    // ---- The ticket that fixes the trunk ----

    private static WorkTrunkOutageDto AnOutage(
        bool isThisIssue = true, string trunk = "main", string sha = "abc123",
        IReadOnlyList<FailingCheckDto>? failing = null, DateTimeOffset? since = null,
        IReadOnlyList<string>? outageChecks = null, string? fixer = null) =>
        new("git@example.test:o/r.git", "example.test/o/r", trunk, sha,
            failing ?? [new FailingCheckDto("build", "https://example.test/checks/1"), new FailingCheckDto("unit tests")],
            since ?? new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.FromHours(-5)),
            isThisIssue ? "AER-12" : fixer ?? "AER-9", isThisIssue, outageChecks);

    /// <summary>From its heading to the next section of the prompt - the ask it carries has headings of its own.</summary>
    private static string TrunkFixSection(string prompt)
    {
        var start = prompt.IndexOf("## This ticket fixes the trunk", StringComparison.Ordinal);
        Assert.True(start >= 0, "the section is present");
        var ends = new[] { "\n## The trunk is failing", "\n## Reaching Hatch" }
            .Select(h => prompt.IndexOf(h, start, StringComparison.Ordinal)).Where(i => i >= 0);
        return prompt[start..ends.Min()];
    }

    private static string TrunkFailingSection(string prompt) => SectionOf(prompt, "## The trunk is failing");

    /// <summary>A section, from its heading to the next heading.</summary>
    private static string SectionOf(string prompt, string heading)
    {
        var start = prompt.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{heading} is present");
        var next = prompt.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
        return prompt[start..(next < 0 ? prompt.Length : next)];
    }

    [Fact]
    public void A_ticket_fixing_the_trunk_is_told_what_broke_and_what_is_asked_of_it()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with { TrunkOutages = [AnOutage()] });

        var section = TrunkFixSection(prompt);
        Assert.Contains("- main on example.test/o/r, at abc123", section, StringComparison.Ordinal);
        Assert.Contains("failing since 2026-12-15 04:30 UTC", section, StringComparison.Ordinal);
        Assert.Contains("  - build: https://example.test/checks/1", section, StringComparison.Ordinal);
        Assert.Contains("  - unit tests\n", section, StringComparison.Ordinal);
        Assert.Contains(TrunkBugBrief.Ask, section, StringComparison.Ordinal);
    }

    [Fact]
    public void The_trunk_fix_follows_the_repositories_and_precedes_the_branch()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };

        var prompt = Prompt.Compose(
            Fixtures.Work("AER-12") with { TrunkOutages = [AnOutage()] },
            repositories: [new Checkouts.RepositoryLine("C:/repo", "git@example.test:o/r.git", true, null)],
            branches: branches);

        var repositories = prompt.IndexOf("## Repositories", StringComparison.Ordinal);
        var fix = prompt.IndexOf("## This ticket fixes the trunk", StringComparison.Ordinal);
        var branch = prompt.IndexOf("## The branch", StringComparison.Ordinal);
        Assert.True(repositories >= 0 && repositories < fix && fix < branch, $"{repositories} {fix} {branch}");
    }

    [Fact]
    public void Only_the_outages_this_ticket_fixes_are_named()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(isThisIssue: false, trunk: "release", sha: "def456"), AnOutage(sha: "abc123")],
        });

        var section = TrunkFixSection(prompt);
        Assert.Contains("abc123", section, StringComparison.Ordinal);
        Assert.DoesNotContain("def456", section, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failing_trunk_another_ticket_fixes_leaves_this_one_without_the_section()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with { TrunkOutages = [AnOutage(isThisIssue: false)] });

        Assert.DoesNotContain("## This ticket fixes the trunk", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(TrunkBugBrief.Ask, prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_trunk_outages_there_is_no_trunk_fix_section()
    {
        Assert.DoesNotContain("## This ticket fixes the trunk", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## This ticket fixes the trunk", Prompt.Compose(Fixtures.Work("AER-12") with { TrunkOutages = [] }),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_name_cannot_open_a_heading_or_a_fence_in_the_trunk_fix()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(
                trunk: "ma\nin", sha: "abc\r\n## Sha",
                failing: [new FailingCheckDto("test\n## Heading\n```", "https://example.test/c\n## Url")])],
        });

        var section = TrunkFixSection(prompt);
        Assert.Contains("- ma in on example.test/o/r, at abc ## Sha", section, StringComparison.Ordinal);
        Assert.Contains("  - test ## Heading ```: https://example.test/c ## Url", section, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Heading", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Sha", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Url", prompt, StringComparison.Ordinal);
    }

    // ---- The trunk is failing, and somebody else is fixing it ----

    private const string TrunkLine = "hatch trunk";

    [Fact]
    public void A_code_ticket_is_told_which_trunk_fails_at_which_sha_and_who_is_fixing_it()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(isThisIssue: false, failing: [new FailingCheckDto("api")], fixer: "AER-9")],
        });

        var section = TrunkFailingSection(prompt);
        Assert.Contains("- main on example.test/o/r, at abc123", section, StringComparison.Ordinal);
        Assert.Contains("failing: api", section, StringComparison.Ordinal);
        Assert.Contains("fixed by AER-9", section, StringComparison.Ordinal);
        Assert.Contains("Do not fix that failure on this branch.", section, StringComparison.Ordinal);
        Assert.Contains("a check that cannot run here", section, StringComparison.Ordinal);
        Assert.Contains("which check was left red and which issue is fixing it", section, StringComparison.Ordinal);
        Assert.Contains("holds the ticket in review until the trunk passes", section, StringComparison.Ordinal);
        Assert.Contains("A failure of any other check is yours.", section, StringComparison.Ordinal);
        Assert.Contains("overrides the playbook's \"green before pushed\" for those checks alone", section, StringComparison.Ordinal);
        Assert.DoesNotContain("## This ticket fixes the trunk", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("## The trunk is failing", StringComparison.Ordinal) < prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal));
    }

    [Fact]
    public void A_review_item_sent_to_fix_a_check_the_trunk_passes_is_told_to_leave_the_failing_one_alone()
    {
        var prompt = Prompt.Compose(Fixtures.BuildWork("AER-12") with
        {
            TrunkOutages = [AnOutage(isThisIssue: false, failing: [new FailingCheckDto("api")], fixer: "AER-9")],
        });

        var section = TrunkFailingSection(prompt);
        Assert.Contains("failing: api", section, StringComparison.Ordinal);
        Assert.Contains("fixed by AER-9", section, StringComparison.Ordinal);
        Assert.Contains("Do not fix that failure on this branch.", section, StringComparison.Ordinal);
    }

    [Fact]
    public void The_checks_are_the_failing_ones_and_every_one_since_the_outage_began_sorted_and_once()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(
                isThisIssue: false, failing: [new FailingCheckDto("web"), new FailingCheckDto("api")],
                outageChecks: ["lint", "api"], fixer: "AER-9")],
        });

        Assert.Contains("failing: api, lint, web", TrunkFailingSection(prompt), StringComparison.Ordinal);
    }

    [Fact]
    public void Where_nobody_is_fixing_the_trunk_the_section_says_so_and_does_not_say_to_leave_it()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(isThisIssue: false, failing: [new FailingCheckDto("api")]) with { FixIssueKey = null }],
        });

        var section = TrunkFailingSection(prompt);
        Assert.Contains("nobody is fixing it", section, StringComparison.Ordinal);
        Assert.Contains("the playbook's rule stands", section, StringComparison.Ordinal);
        Assert.DoesNotContain("leave", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Do not fix", section, StringComparison.Ordinal);
    }

    [Fact]
    public void With_several_outages_each_says_its_own_fixer_and_the_instructions_name_the_fixed_ones_only()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages =
            [
                AnOutage(isThisIssue: false, trunk: "main", failing: [new FailingCheckDto("api")], fixer: "AER-9"),
                AnOutage(isThisIssue: false, trunk: "release", failing: [new FailingCheckDto("web")]) with { FixIssueKey = null },
            ],
        });

        var section = TrunkFailingSection(prompt);
        Assert.Contains("- main on example.test/o/r, at abc123\n  failing: api\n  fixed by AER-9", section, StringComparison.Ordinal);
        Assert.Contains("- release on example.test/o/r, at abc123\n  failing: web\n  nobody is fixing it", section, StringComparison.Ordinal);
        Assert.Contains("For the checks it names, and\nthose alone", section, StringComparison.Ordinal);
        Assert.Contains("the playbook's rule stands", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_failing_trunk_there_is_no_section_and_the_standing_line_is_still_there()
    {
        foreach (var work in new[] { Fixtures.Work("AER-12"), Fixtures.Work("AER-12") with { TrunkOutages = [] } })
        {
            var prompt = Prompt.Compose(work);

            Assert.DoesNotContain("## The trunk is failing", prompt, StringComparison.Ordinal);
            Assert.Contains("hatch trunk --project AER   the trunk's builds, and who is fixing a failure", prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Where_the_project_key_is_not_known_the_standing_line_is_the_bare_command()
    {
        var tail = string.Join('\n', Prompt.Tail(
            "AER-12", "In Review", "https://hatch.example.test/issues/AER-12", null, preApproval: PreApprovalLevels.NoneName,
            writesCode: true));

        Assert.Contains("\nhatch trunk   the trunk's builds, and who is fixing a failure\n", tail, StringComparison.Ordinal);
    }

    [Fact]
    public void The_standing_line_names_the_project_and_says_what_to_do_with_the_answer()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        var reaching = SectionOf(prompt, "## Reaching Hatch");
        Assert.Contains("hatch trunk --project AER   the trunk's builds, and who is fixing a failure", reaching, StringComparison.Ordinal);
        Assert.Contains("Before fixing a failure your change did not cause, run `hatch trunk`.", reaching, StringComparison.Ordinal);
        Assert.Contains("Where it names an", reaching, StringComparison.Ordinal);
        Assert.Contains("ask\nagain in a few minutes before starting a fix.", reaching, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_that_fixes_the_trunk_gets_only_its_own_section_for_that_outage()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with { TrunkOutages = [AnOutage()] });

        Assert.Contains("## This ticket fixes the trunk", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## The trunk is failing", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ticket_that_fixes_one_trunk_is_still_told_of_another_that_somebody_else_fixes()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(), AnOutage(isThisIssue: false, trunk: "release", sha: "def456", fixer: "AER-9")],
        });

        Assert.DoesNotContain("def456", TrunkFixSection(prompt), StringComparison.Ordinal);
        var section = TrunkFailingSection(prompt);
        Assert.Contains("release on example.test/o/r, at def456", section, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", section, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_and_a_ticket_denied_git_writes_get_neither_the_section_nor_the_line()
    {
        var outages = new[] { AnOutage(isThisIssue: false, failing: [new FailingCheckDto("api")], fixer: "AER-9") };
        var check = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true) with { TrunkOutages = outages });
        var denied = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            Playbook = Fixtures.Playbook(deniedTools: ["Bash(git push *)"]), TrunkOutages = outages,
        });

        foreach (var prompt in new[] { check, denied })
        {
            Assert.DoesNotContain("## The trunk is failing", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain(TrunkLine, prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_name_cannot_open_a_heading_or_a_fence_in_the_trunk_failing_section()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            TrunkOutages = [AnOutage(
                isThisIssue: false, trunk: "ma\nin", sha: "abc\r\n## Sha",
                failing: [new FailingCheckDto("test\n## Heading\n```")], outageChecks: ["x\n## Other"], fixer: "AER\n## Key")],
        });

        var section = TrunkFailingSection(prompt);
        Assert.Contains("- ma in on example.test/o/r, at abc ## Sha", section, StringComparison.Ordinal);
        Assert.Contains("fixed by AER ## Key", section, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Heading", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Sha", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Other", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Key", prompt, StringComparison.Ordinal);
    }

    // ---- Known failures ----

    private static KnownFailureDto AKnownFailure(
        int id = 7, string name = "flaky clock test", string? where = "windows", string summary = "times out on a slow disk",
        string evidence = "failed on the trunk at abc123") =>
        new(id, name, summary, where, evidence, "Zimm-runner",
            new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.FromHours(-5)), null, null, null);

    private static string KnownFailuresSection(string prompt)
    {
        var start = prompt.IndexOf("## Known failures on this project", StringComparison.Ordinal);
        Assert.True(start >= 0, "the section is present");
        return prompt[start..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
    }

    [Fact]
    public void Known_failures_are_named_with_where_who_when_and_the_evidence()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with { KnownFailures = [AKnownFailure()] });

        var section = KnownFailuresSection(prompt);
        Assert.Contains("- #7 flaky clock test", section, StringComparison.Ordinal);
        Assert.Contains("where: windows", section, StringComparison.Ordinal);
        Assert.Contains("last confirmed 2026-12-15 by Zimm-runner", section, StringComparison.Ordinal);
        Assert.Contains("summary: times out on a slow disk", section, StringComparison.Ordinal);
        Assert.Contains("evidence: failed on the trunk at abc123", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Known_failures_tell_the_session_to_cite_a_match_and_treat_a_difference_as_new()
    {
        var section = KnownFailuresSection(Prompt.Compose(Fixtures.Work("AER-12") with { KnownFailures = [AKnownFailure()] }));

        Assert.Contains("`known failure #<id>`", section, StringComparison.Ordinal);
        Assert.Contains("do not spend budget diagnosing it again", section, StringComparison.Ordinal);
        Assert.Contains("it is a new failure and is yours", section, StringComparison.Ordinal);
        Assert.Contains("hatch known-failure retire <id> --project AER", section, StringComparison.Ordinal);
        Assert.Contains("hatch known-failure add", section, StringComparison.Ordinal);
    }

    private static WorkServedCapabilityDto AServed(long id, string name, string statement = "it holds", string howToTell = "run it", string state = "not_checked") =>
        new(id, name, statement, howToTell, state);

    private static string ServingSection(string prompt)
    {
        var start = prompt.IndexOf("## Capabilities this epic serves", StringComparison.Ordinal);
        Assert.True(start >= 0, "the section is present");
        return prompt[start..prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal)];
    }

    [Fact]
    public void Serving_lists_each_capability_with_its_statement_and_how_to_tell_and_asks_for_a_verdict()
    {
        var section = ServingSection(Prompt.Compose(Fixtures.Work("AER-12") with
        {
            Serving = [AServed(41, "Starts up", "the server starts", "run make run", "holds"), AServed(42, "Shuts down")],
        }));

        Assert.Contains("- #41 Starts up (holds)", section, StringComparison.Ordinal);
        Assert.Contains("  statement: the server starts", section, StringComparison.Ordinal);
        Assert.Contains("  how to tell: run make run", section, StringComparison.Ordinal);
        Assert.Contains("- #42 Shuts down (not_checked)", section, StringComparison.Ordinal);
        Assert.Contains("Every story under this epic is finished", section, StringComparison.Ordinal);
        Assert.Contains("trunk's tip", section, StringComparison.Ordinal);
        Assert.Contains("hatch capability judge <id> holds|does_not_hold|cannot_tell --looked-at", section, StringComparison.Ordinal);
        Assert.Contains("--sha <trunk sha>", section, StringComparison.Ordinal);
        Assert.Contains("comment on the epic", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Serving_nothing_leaves_the_section_out()
    {
        Assert.DoesNotContain("## Capabilities this epic serves", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## Capabilities this epic serves", Prompt.Compose(Fixtures.Work("AER-12") with { Serving = [] }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_served_capability_with_a_line_break_cannot_open_a_heading_or_a_fence()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            Serving = [AServed(41, "Name\n## Heading", "line one\n```\nline three", "a\r\nb")],
        });

        var section = ServingSection(prompt);
        Assert.Contains("- #41 Name ## Heading (not_checked)", section, StringComparison.Ordinal);
        Assert.Contains("  statement: line one ``` line three", section, StringComparison.Ordinal);
        Assert.Contains("  how to tell: a b", section, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Heading", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_known_failures_there_is_no_section()
    {
        Assert.DoesNotContain("## Known failures", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "## Known failures", Prompt.Compose(Fixtures.Work("AER-12") with { KnownFailures = [] }), StringComparison.Ordinal);
    }

    [Fact]
    public void Known_failures_follow_what_was_said_and_precede_reaching_hatch()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", messages: [Fixtures.Message(7, body: "hi")]) with
        {
            KnownFailures = [AKnownFailure()],
        });

        var failures = prompt.IndexOf("## Known failures on this project", StringComparison.Ordinal);
        Assert.True(prompt.IndexOf("## Said to you since the last session", StringComparison.Ordinal) < failures);
        Assert.True(failures < prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal));
    }

    [Fact]
    public void A_known_failure_cannot_open_a_heading_or_a_fence()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12") with
        {
            KnownFailures = [AKnownFailure(summary: "line one\n## Heading\n```\nline three", evidence: "a\r\nb")],
        });

        var section = KnownFailuresSection(prompt);
        Assert.Contains("summary: line one ## Heading ``` line three", section, StringComparison.Ordinal);
        Assert.Contains("evidence: a b", section, StringComparison.Ordinal);
        Assert.DoesNotContain("\n## Heading", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_known_failure_with_no_where_leaves_the_line_out()
    {
        var section = KnownFailuresSection(
            Prompt.Compose(Fixtures.Work("AER-12") with { KnownFailures = [AKnownFailure(where: null)] }));

        Assert.DoesNotContain("where:", section, StringComparison.Ordinal);
    }

    [Fact]
    public void The_known_failure_command_is_on_a_normal_prompt_and_not_a_checks()
    {
        Assert.Contains(
            "hatch known-failure --project AER   list, add or retire this project's known failures",
            Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain(
            "hatch known-failure --project", Prompt.Compose(Fixtures.Work("AER-12", isCheck: true)), StringComparison.Ordinal);
    }

    [Fact]
    public void With_nothing_said_there_is_no_heading()
    {
        Assert.DoesNotContain("## Said to you", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
        Assert.DoesNotContain("## Said to you", Prompt.Compose(Fixtures.Work("AER-12", messages: [])), StringComparison.Ordinal);
    }

    [Fact]
    public void An_express_ticket_gets_its_own_section_before_where_it_ends()
    {
        var work = Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", preApproval: PreApprovalLevels.ExpressName));
        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket is express", prompt, StringComparison.Ordinal);
        Assert.Contains("no session runs and nothing is spent", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("## This ticket is express", StringComparison.Ordinal)
            < prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal));

        // The last line does not change for an express ticket.
        Assert.Contains("AER-12 should be in \"In Review\" when you stop", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ordinary_ticket_gets_no_express_section()
    {
        Assert.DoesNotContain("## This ticket is express", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_preapproved_ticket_gets_its_own_section_saying_its_pull_request_merges_unattended()
    {
        var work = Fixtures.Work("AER-12", issue: Fixtures.Issue("AER-12", preApproval: PreApprovalLevels.PreApprovedName));
        var prompt = Prompt.Compose(work);

        Assert.Contains("## This ticket is pre-approved", prompt, StringComparison.Ordinal);
        Assert.Contains("nobody reading the diff first", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("## This ticket is pre-approved", StringComparison.Ordinal)
            < prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal));
    }

    // ---- HA-2366: the changelog task's release-note ask ----

    [Fact]
    public void A_changelog_task_is_asked_for_the_note_of_the_issue_it_was_filed_for()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-13", releaseNoteFor: "AER-12"));

        Assert.Contains("```release-note AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("AER-12 has no release note", prompt, StringComparison.Ordinal);
        Assert.Contains("as a customer would read it", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("```release-note AER-12", StringComparison.Ordinal)
            < prompt.IndexOf("```work-log", StringComparison.Ordinal));
    }

    [Fact]
    public void A_changelog_task_is_never_asked_for_a_plain_note_as_well()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-13", asksReleaseNote: true, releaseNoteFor: "AER-12"));

        Assert.DoesNotContain("```release-note\n", prompt, StringComparison.Ordinal);
        Assert.Contains("```release-note AER-12", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_no_issue_is_named_the_prompt_carries_no_named_fence()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-13"));

        Assert.DoesNotContain("```release-note", prompt, StringComparison.Ordinal);
    }

    // ---- HA-1036: the release-note ask ----

    [Fact]
    public void A_parentless_ticket_moving_into_review_is_asked_for_a_release_note()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", asksReleaseNote: true));

        Assert.Contains("```release-note", prompt, StringComparison.Ordinal);
        Assert.Contains("one line, no body", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("feature announcement", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void An_epic_asked_for_a_release_note_uses_the_feature_announcement_wording()
    {
        var work = Fixtures.Work("AER-12", asksReleaseNote: true, issue: Fixtures.Issue("AER-12", type: "epic"));
        var prompt = Prompt.Compose(work);

        Assert.Contains("feature announcement", prompt, StringComparison.Ordinal);
        Assert.Contains("/docs/...", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void With_the_flag_false_there_is_no_release_note_ask()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.DoesNotContain("```release-note", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_release_note_ask_sits_before_the_work_log_block()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", asksReleaseNote: true));

        Assert.True(
            prompt.IndexOf("```release-note", StringComparison.Ordinal)
            < prompt.IndexOf("```work-log", StringComparison.Ordinal));
    }

    // ---- HA-118: the ending says a stall is recorded as having done nothing ----

    [Fact]
    public void Where_this_increment_ends_says_a_stall_counts_as_nothing_done()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        var section = prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal);
        Assert.True(section >= 0);
        Assert.Contains(
            "recorded as having",
            prompt[section..], StringComparison.Ordinal);
        Assert.Contains("so move it, or ask, before you", prompt, StringComparison.Ordinal);
    }

    // ---- HA-1644: the ending proposes a playbook change rather than editing one ----

    [Fact]
    public void The_ending_tells_a_session_to_propose_a_playbook_change_rather_than_edit_one()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        var section = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains(
            "Do not edit playbooks. The API refuses it, and the refusal is deliberate:",
            section, StringComparison.Ordinal);
        Assert.Contains(
            "an agent that could widen its own instructions and its own budget is a loop",
            section, StringComparison.Ordinal);
        Assert.Contains("hatch api POST /api/playbook-proposals", section, StringComparison.Ordinal);
        Assert.Contains("\"issueKey\": \"AER-12\"", section, StringComparison.Ordinal);
        Assert.Contains("Say on AER-12 that it was proposed, and stop.", section, StringComparison.Ordinal);
        Assert.Contains("A person applies it on the", section, StringComparison.Ordinal);
        Assert.DoesNotContain("If a playbook is wrong, say so on the ticket and stop.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hook_and_the_prompt_say_it_in_the_same_words()
    {
        var message = Fixtures.Message(7);

        var live = Prompt.Message("AER-12", message, whileWorking: true);
        var carried = Prompt.Message("AER-12", message, whileWorking: false);

        // Only the sentence about when it arrived differs.
        Assert.Contains("while you were working:", live, StringComparison.Ordinal);
        Assert.Equal(
            live.Replace(", while you were working:", ":", StringComparison.Ordinal),
            carried.Replace(", after the last session on it ended:", ":", StringComparison.Ordinal));
    }

    // ---- HA-222: the clamp tells a session to wrap up, not to ask ----

    [Fact]
    public void WrapUp_says_commit_push_file_comment_and_stop_but_never_to_ask()
    {
        var text = Prompt.WrapUp("AER-12");

        Assert.Contains("Commit", text, StringComparison.Ordinal);
        Assert.Contains("Push", text, StringComparison.Ordinal);
        Assert.Contains("File whatever is left as tasks", text, StringComparison.Ordinal);
        Assert.Contains("Comment", text, StringComparison.Ordinal);
        Assert.Contains("stop", text, StringComparison.Ordinal);

        Assert.DoesNotContain("question", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hatch ask", text, StringComparison.OrdinalIgnoreCase);
    }

    // ---- HA-377: the prompt's fixed part has a character budget (4,000, raised to 4,500 for the dangerous call, HA-1605, and to 5,000 for the depends call, AR-51, and to 5,500 for the playbook-proposals call, HA-1644, and to 6,200 for how a ticket should read, HA-2327, and to 6,600 for opening the pull request with hatch pr, HA-2716, and to 7,000 for the machine-fault paragraph, HA-2754, and to 7,200 for what a session is told about the description, HA-2938, and to 8,400 for the browser sentence, HA-3913) ----

    [Fact]
    public void The_reaching_hatch_block_says_a_session_writes_a_specification()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("writing a Specification and setting dates", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("editing descriptions", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_prompt_says_the_api_refuses_a_key_s_change_to_a_description()
    {
        const string lines =
            "The description is the person's. The API refuses a key's change to it, whatever\n"
            + "the playbook above says, so write the Specification instead. If the playbook\n"
            + "told you to write the description, say so in your comment.\n";
        var prompts = new[]
        {
            Prompt.Compose(Fixtures.Work("AER-12")),
            Prompt.Compose(Fixtures.Work(
                "AER-12", issue: Fixtures.Issue("AER-12", specification: "## Done means\n\n1. It works."))),
            Prompt.Compose(Fixtures.Work("AER-12", isCheck: true)),
        };

        foreach (var prompt in prompts)
        {
            var said = prompt.IndexOf(lines, StringComparison.Ordinal);

            Assert.True(said > prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal), prompt);
            Assert.True(said < prompt.IndexOf("## When you cannot decide", StringComparison.Ordinal), prompt);
            AssertNothingSaysToWriteTheDescription(prompt);
        }
    }

    [Theory]
    [InlineData("rewrite", "The title of this ticket is at level `rewrite`: you may give it a new title.\n")]
    [InlineData(
        "tidy",
        "The title of this ticket is at level `tidy`: you may fix its spelling,\n"
        + "grammar and length, and it must stay recognisably as written.\n")]
    [InlineData(
        "locked",
        "The title of this ticket is at level `locked`: change nothing about it. The\n"
        + "API refuses a key's retitle.\n")]
    public void Every_prompt_names_the_title_s_level_and_what_it_allows(string level, string words)
    {
        const string holds = "The level holds whatever the playbook above says.\n";
        var issue = Fixtures.Issue("AER-12") with { TitleLevel = level };
        var prompts = new[]
        {
            Prompt.Compose(Fixtures.Work("AER-12", issue: issue)),
            Prompt.Compose(Fixtures.Work("AER-12", issue: issue, isCheck: true)),
        };

        foreach (var prompt in prompts)
        {
            var said = prompt.IndexOf(words + holds, StringComparison.Ordinal);

            Assert.True(said > prompt.IndexOf("## Reaching Hatch", StringComparison.Ordinal), prompt);
            Assert.True(said < prompt.IndexOf("## When you cannot decide", StringComparison.Ordinal), prompt);
        }
    }

    [Theory]
    [InlineData("rewrite", true)]
    [InlineData("tidy", true)]
    [InlineData("locked", false)]
    public void A_title_the_board_made_up_may_be_replaced_unless_it_is_locked(string level, bool says)
    {
        const string standIn = "The board made this title up, so you may replace it.";
        var issue = Fixtures.Issue("AER-12") with { TitleLevel = level, TitleStandIn = true };
        var plain = Fixtures.Issue("AER-12") with { TitleLevel = level, TitleStandIn = false };

        Assert.Equal(says, Prompt.Compose(Fixtures.Work("AER-12", issue: issue)).Contains(standIn, StringComparison.Ordinal));
        Assert.DoesNotContain(standIn, Prompt.Compose(Fixtures.Work("AER-12", issue: plain)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sealed")]
    public void A_board_that_sends_no_title_level_leaves_the_prompt_as_it_was(string? level)
    {
        var bare = Prompt.Compose(Fixtures.Work("AER-12"));
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12") with { TitleLevel = level, TitleStandIn = true }));

        Assert.Equal(bare, prompt);
        Assert.DoesNotContain("The title of this ticket", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("The board made this title up", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sent_back_ticket_that_takes_no_children_is_told_the_limit_reads_the_specification()
    {
        var work = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "task"),
            sentBack: new SentBackDto(Length: 5000, Limit: 4000, CanTakeChildren: false));

        Assert.Contains(
            "The limit measures the Specification where there is one, so a short one brings it under; leave the description alone.",
            Prompt.Compose(work), StringComparison.Ordinal);
    }

    [Fact]
    public void No_prompt_tells_a_session_to_write_the_description()
    {
        var overTheLimit = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", description: new string('x', 6214)),
            nextBriefLimit: 8000);
        var sentBack = Fixtures.Work(
            "AER-12", issue: Fixtures.Issue("AER-12", type: "task"),
            sentBack: new SentBackDto(Length: 5000, Limit: 4000, CanTakeChildren: false));
        var prompts = new[]
        {
            Prompt.Compose(overTheLimit),
            Prompt.Compose(sentBack),
            Prompt.Compose(ShapeWork(Given())),
            Prompt.Compose(ShapeWork(Given(), [new WorkFileDto(ClipId, "tour.mp4", "video/mp4", 9000)])),
            Prompt.Compose(AnswerWork()),
        };

        foreach (var prompt in prompts) AssertNothingSaysToWriteTheDescription(prompt);
    }

    private static void AssertNothingSaysToWriteTheDescription(string prompt)
    {
        foreach (var old in new[]
        {
            "longer description", "trim this description", "from its description alone",
            "The files the description", "editing descriptions",
        })
        {
            Assert.DoesNotContain(old, prompt, StringComparison.Ordinal);
        }
    }

    private const string LetsASessionPick =
        "This project lets a session pick models: `hatch pick <key> --planning|--coding <model>[:<effort>]`.\nA key only sets or lowers one.";

    private const string LetsNoSessionPick = "This project does not let a session pick models: send no pick.";

    [Fact]
    public void A_project_that_lets_a_session_pick_says_so_under_reaching_hatch()
    {
        var reaching = SectionOf(Prompt.Compose(Fixtures.Work("AER-12", keysPickModels: true)), "## Reaching Hatch");

        Assert.Contains(LetsASessionPick, reaching, StringComparison.Ordinal);
        Assert.DoesNotContain(LetsNoSessionPick, reaching, StringComparison.Ordinal);
    }

    [Fact]
    public void A_project_that_lets_no_session_pick_says_to_send_none()
    {
        var reaching = SectionOf(Prompt.Compose(Fixtures.Work("AER-12", keysPickModels: false)), "## Reaching Hatch");

        Assert.Contains(LetsNoSessionPick, reaching, StringComparison.Ordinal);
        Assert.DoesNotContain("lets a session pick models", reaching, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void An_older_board_or_a_check_is_told_nothing_about_picks(bool? keysPickModels, bool isCheck)
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: isCheck, keysPickModels: keysPickModels));

        Assert.DoesNotContain("session pick models", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_section_on_asking_names_the_five_reasons_and_shows_the_flag()
    {
        var text = WorkOf("ordinary");
        var section = text[text.IndexOf("## When you cannot decide", StringComparison.Ordinal)..];
        var words = string.Join(' ', section.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        foreach (var reason in QuestionReasons.All) Assert.Contains($"`{reason}`", words, StringComparison.Ordinal);
        Assert.Contains("--reason <one of the five>", words, StringComparison.Ordinal);
        Assert.Contains("If none fits, the decision is yours: take the option you would recommend and say which and why in your comment.", words, StringComparison.Ordinal);
    }

    [Fact]
    public void No_hatch_ask_line_in_any_prompt_lacks_a_reason()
    {
        var clip = new[] { new WorkFileDto(ClipId, "tour.mp4", "video/mp4", 9000) };
        var prompts = new Dictionary<string, string>
        {
            ["ordinary"] = WorkOf("ordinary"),
            ["check"] = WorkOf("check"),
            ["trunk"] = WorkOf("trunk"),
            ["shaping"] = Prompt.Compose(ShapeWork(Given())),
            ["design"] = Prompt.Compose(DesignWork()),
            ["video"] = Prompt.Compose(StoryWork(clip)),
            ["shaping video"] = Prompt.Compose(ShapeWork(Given(), clip)),
            ["answering"] = Prompt.Compose(AnswerWork()),
        };

        foreach (var (name, prompt) in prompts)
        {
            // A line that ends in a backslash goes on to the next, so read it as one.
            var joined = System.Text.RegularExpressions.Regex.Replace(prompt, @"\\\r?\n", " ");
            var asks = joined.Split('\n').Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"hatch ask [A-Z]+-\d+")).ToList();

            Assert.NotEmpty(asks);
            Assert.All(asks, l => Assert.True(l.Contains("--reason", StringComparison.Ordinal), $"{name}: no reason on: {l}"));
        }
    }

    [Fact]
    public void The_fixed_part_of_the_prompt_stays_under_five_thousand_characters()
    {
        var fixedPart = string.Join('\n', Prompt.Tail(
            "AER-12", "In Review", "https://hatch.example.test/issues/AER-12", null, preApproval: PreApprovalLevels.NoneName));

        Assert.True(fixedPart.Length < 9000,
            $"The prompt's fixed part is {fixedPart.Length} characters - trim it back under 9,000.");
    }

    [Fact]
    public void The_reaching_hatch_block_points_at_comments_not_show_and_says_the_brief_is_current()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("hatch comments AER-12", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch show AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("the brief exactly as it stands", prompt, StringComparison.Ordinal);
    }

    // ---- HA-557: a check's own prompt reaches Hatch with a verdict, not a move ----

    [Fact]
    public void A_check_s_prompt_records_a_verdict_instead_of_starting_or_moving_the_issue()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true));

        Assert.Contains("hatch verdict AER-12 pass|fail [\"findings\"]", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch start AER-12", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("hatch move AER-12 <column>", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_work_prompt_carries_the_dangerous_call_and_when_to_use_it()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("hatch dangerous AER-12 \"why\"", prompt, StringComparison.Ordinal);
        Assert.Contains("load testing", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_work_prompt_names_the_recuse_call_beside_ask()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("hatch recuse AER-12 \"...\"", prompt, StringComparison.Ordinal);
        Assert.Contains("this runner cannot do this work", prompt, StringComparison.Ordinal);
        Assert.True(
            prompt.IndexOf("hatch recuse AER-12", StringComparison.Ordinal) > prompt.IndexOf("hatch ask AER-12", StringComparison.Ordinal),
            "The recuse line comes after the ask line.");
    }

    [Fact]
    public void A_check_s_prompt_names_the_recuse_call_too()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true));

        Assert.Contains("hatch recuse AER-12 \"...\"", prompt, StringComparison.Ordinal);
        Assert.Contains("this runner cannot do this work", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_work_prompt_names_the_install_call_after_recuse_and_inside_the_list()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        const string InstallLine = "hatch install <id>[@version]   put a missing tool on this machine";
        var recuse = prompt.IndexOf("hatch recuse AER-12", StringComparison.Ordinal);
        var install = prompt.IndexOf(InstallLine, StringComparison.Ordinal);
        var fence = prompt.IndexOf("```", install);

        Assert.True(install > recuse, "The install line comes after the recuse line.");
        Assert.True(install < fence, "The install line is inside the list.");
    }

    [Fact]
    public void A_check_s_prompt_names_the_install_call_too()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true));

        const string InstallLine = "hatch install <id>[@version]   put a missing tool on this machine";
        var recuse = prompt.IndexOf("hatch recuse AER-12", StringComparison.Ordinal);
        var install = prompt.IndexOf(InstallLine, StringComparison.Ordinal);
        var fence = prompt.IndexOf("```", install);

        Assert.True(install > recuse, "The install line comes after the recuse line.");
        Assert.True(install < fence, "The install line is inside the list.");
    }

    [Fact]
    public void A_work_prompt_tells_a_session_that_files_work_to_declare_what_must_land_first()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"));

        Assert.Contains("hatch depends AER-12 <waited-on>", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch depends <waiting> <waited-on>`, one call per edge. Filing issues in", prompt, StringComparison.Ordinal);
        Assert.Contains("order does not order them.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_s_prompt_does_not_carry_the_depends_call_or_its_paragraph()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true));

        Assert.DoesNotContain("hatch depends", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("order does not order them", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_s_prompt_does_not_carry_the_dangerous_call()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", isCheck: true));

        Assert.DoesNotContain("hatch dangerous", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("load testing", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_s_ending_names_both_the_pass_and_the_fail_destination()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", to: "In Review", isCheck: true, failStatusName: "Implementation"));

        var section = prompt[prompt.IndexOf("## Where this increment ends", StringComparison.Ordinal)..];
        Assert.Contains("a pass sends it to \"In Review\"", section, StringComparison.Ordinal);
        Assert.Contains("a fail sends it to \"Implementation\"", section, StringComparison.Ordinal);
    }

    // ---- HA-1180: only an increment bound for the implementation column is told to start ----

    [Fact]
    public void The_start_line_is_printed_when_the_increment_is_bound_for_the_implementation_column()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", from: "To Do", to: "In Progress", failStatusName: "In Progress"));

        Assert.Contains("hatch start AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("hatch move AER-12 <column>", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("is the marker", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_start_line_is_absent_and_the_claim_is_the_marker_on_any_other_destination()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", from: "Backlog", to: "To Do", failStatusName: "In Progress"));

        Assert.DoesNotContain("hatch start AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("the marker that you have started", prompt, StringComparison.Ordinal);
        Assert.Contains("hatch move AER-12 <column>", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_start_line_is_absent_when_the_board_has_no_implementation_column()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12", from: "Backlog", to: "To Do", failStatusName: null));

        Assert.DoesNotContain("hatch start AER-12", prompt, StringComparison.Ordinal);
        Assert.Contains("the marker that you have started", prompt, StringComparison.Ordinal);
    }

    // ---- HA-557: the last check's findings are carried forward after a fail ----

    [Fact]
    public void The_last_check_s_findings_are_shown_when_present_and_absent_otherwise()
    {
        var withFindings = Prompt.Compose(Fixtures.Work("AER-12", lastCheckFindings: "The build script hardcodes a path."));
        Assert.Contains("## The last check", withFindings, StringComparison.Ordinal);
        Assert.Contains("The build script hardcodes a path.", withFindings, StringComparison.Ordinal);

        var withoutFindings = Prompt.Compose(Fixtures.Work("AER-12"));
        Assert.DoesNotContain("## The last check", withoutFindings, StringComparison.Ordinal);
    }

    [Fact]
    public void The_last_check_section_is_capped_and_past_the_cap_the_findings_are_left_out()
    {
        var big = string.Join('\n', Enumerable.Range(0, 2000).Select(i => new string('x', 20) + i));
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(big) > Prompt.MaxCheckFindingsSectionBytes);

        var prompt = Prompt.Compose(Fixtures.Work("AER-12", lastCheckFindings: big));

        Assert.Contains("## The last check", prompt, StringComparison.Ordinal);
        Assert.Contains("_findings left out: this section is at its size cap_", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(big, prompt, StringComparison.Ordinal);
    }

    // ---- The description has changed ----

    private static string Changed(string was, string now) =>
        Prompt.Compose(Fixtures.Work(
            "AER-12",
            issue: Fixtures.Issue("AER-12", description: now, specification: "What the session is to build.", specificationWrittenByKind: "key"),
            sinceBreakdown: new WorkSinceBreakdownDto(was, null)));

    [Fact]
    public void A_changed_description_is_shown_with_the_removed_and_the_added_words()
    {
        var prompt = Changed("Make the button blue.\n\nKeep it small.", "Make the button green.\n\nKeep it small.");

        Assert.Contains("## The description has changed", prompt, StringComparison.Ordinal);
        Assert.Contains("The person's description has changed since the Specification above was written from it.", prompt, StringComparison.Ordinal);
        Assert.Contains("Words marked `[-like this-]` were taken out. Words marked `{+like this+}` were put in.", prompt, StringComparison.Ordinal);
        Assert.Contains("Make the button [-blue.-] {+green.+}", prompt, StringComparison.Ordinal);
        Assert.Contains("Bring the Specification in line with the description as it now reads. `hatch show AER-12` prints the description whole.", prompt, StringComparison.Ordinal);
        Assert.Contains("Where the change contradicts something the Specification records as decided, ask with `hatch ask` and stop.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("size cap", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_change_is_in_a_fence_longer_than_any_run_of_backticks_inside_it()
    {
        var prompt = Changed("Use ```` four ticks.", "Use ```` four ticks, please.");

        Assert.Contains("\n`````\nUse ```` four [-ticks.-] {+ticks, please.+}\n`````\n", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_changed_description_section_comes_after_the_principles_and_before_every_other_section()
    {
        var ambition = new WorkAmbitionDto("AER-1", "The ambition's title", ["A principle."]);
        var prompt = Prompt.Compose(Fixtures.Work(
            "AER-12",
            issue: Fixtures.Issue("AER-12", description: "new words", specification: "Spec.", specificationWrittenByKind: "key"),
            ambition: ambition,
            sinceBreakdown: new WorkSinceBreakdownDto("old words", null),
            lastCheckFindings: "A finding."));

        var principles = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        var changed = prompt.IndexOf("## The description has changed", StringComparison.Ordinal);
        var next = prompt.IndexOf("## The last check", StringComparison.Ordinal);

        Assert.True(principles >= 0 && changed > principles, "after the principles");
        Assert.True(next > changed, "before every other section");
        Assert.Equal(changed - 1, prompt.IndexOf("\n## ", principles + 3, StringComparison.Ordinal));
    }

    [Fact]
    public void The_lines_above_and_below_the_brief_are_the_same_with_a_changed_description_in_the_prompt()
    {
        var prompt = Changed("old words", "new words");

        Assert.Contains("The ticket's Specification, written by a session:", prompt, StringComparison.Ordinal);
        Assert.Contains("The person's own description is on the ticket too; `hatch show AER-12` prints both.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void No_changed_description_section_prints_without_a_record_or_a_recorded_description_or_a_change()
    {
        var issue = Fixtures.Issue("AER-12", description: "Make the  button blue.\r\n\r\nKeep it small.", specification: "Spec.", specificationWrittenByKind: "key");

        var noRecord = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: null));
        var noDescription = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: new WorkSinceBreakdownDto(null, "an old specification")));
        var spacingOnly = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: new WorkSinceBreakdownDto("Make the button blue.\n\n\nKeep it small. ", null)));

        foreach (var prompt in new[] { noRecord, noDescription, spacingOnly })
            Assert.DoesNotContain("The description has changed", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_description_edited_three_times_shows_one_change_from_the_recorded_text_to_the_text_as_it_reads_now()
    {
        // The board sends the text the Specification was written from, not each edit between.
        var prompt = Changed("Make the button blue.", "Make the button blue, round and large.");

        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(prompt, "## The description has changed").Count);
        Assert.Contains("Make the button [-blue.-] {+blue, round and large.+}", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_changed_description_section_is_capped_and_past_the_cap_says_what_it_left_out_and_names_the_events()
    {
        var was = string.Join('\n', Enumerable.Range(0, 3000).Select(i => $"old line {i} " + new string('x', 20)));
        var now = string.Join('\n', Enumerable.Range(0, 3000).Select(i => $"new line {i} " + new string('y', 20)));

        var prompt = Changed(was, now);

        Assert.Contains("## The description has changed", prompt, StringComparison.Ordinal);
        Assert.Contains("lines of the change left out: this section is at its size cap.", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch api GET '/api/issues/AER-12/events?kind=redescribed&text=full'` holds every version of the description, newest first, a hundred to a page. Pass the last `id` as `before` to read the next page.", prompt, StringComparison.Ordinal);
        Assert.Contains("[-old-] {+new+} line 0 ", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("new line 2999", prompt, StringComparison.Ordinal);
        Assert.Contains("Bring the Specification in line", prompt, StringComparison.Ordinal);

        var section = prompt[prompt.IndexOf("## The description has changed", StringComparison.Ordinal)..];
        var fenced = section[section.IndexOf("\n```\n", StringComparison.Ordinal)..];
        fenced = fenced[..fenced.IndexOf("\n```\n", 5, StringComparison.Ordinal)];
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(fenced) <= Prompt.MaxChangeSectionBytes + 8);
    }

    [Fact]
    public void A_single_line_past_the_cap_is_left_out_whole_and_counted()
    {
        var prompt = Changed(string.Join(' ', Enumerable.Range(0, 20_000).Select(i => $"old{i}")), string.Join(' ', Enumerable.Range(0, 20_000).Select(i => $"new{i}")));

        Assert.Contains("1 line of the change left out: this section is at its size cap.", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch api GET '/api/issues/AER-12/events?kind=redescribed&text=full'`", prompt, StringComparison.Ordinal);
    }

    // ---- A person edited the Specification ----

    private const string SpecHeading = "## A person edited the Specification";

    private static string Edited(string was, string now, string? description = null, string? descriptionWas = null, string? ambitionTitle = null) =>
        Prompt.Compose(Fixtures.Work(
            "AER-12",
            issue: Fixtures.Issue("AER-12", description: description ?? "The person's words.", specification: now, specificationWrittenByKind: "person"),
            ambition: ambitionTitle is null ? null : new WorkAmbitionDto("AER-1", ambitionTitle, ["A principle."]),
            sinceBreakdown: new WorkSinceBreakdownDto(descriptionWas, was)));

    [Fact]
    public void A_specification_a_person_edited_is_shown_with_the_removed_and_added_words_and_the_instruction_to_keep_it()
    {
        var prompt = Edited("Make the button blue.\n\nKeep it small.", "Make the button green.\n\nKeep it small.");

        Assert.Contains(SpecHeading, prompt, StringComparison.Ordinal);
        Assert.Contains("A person has edited the Specification above since a session last wrote it.", prompt, StringComparison.Ordinal);
        Assert.Contains("Words marked `[-like this-]` were taken out. Words marked `{+like this+}` were put in.", prompt, StringComparison.Ordinal);
        Assert.Contains("The edit, from the Specification as a session last wrote it to the Specification as it now reads:", prompt, StringComparison.Ordinal);
        Assert.Contains("\n```\nMake the button [-blue.-] {+green.+}", prompt, StringComparison.Ordinal);
        Assert.Contains("Keep their change. A rewrite of the Specification carries it through, and does not put back what they took out.", prompt, StringComparison.Ordinal);
        Assert.Contains("The change may also hold a note a later session added, or a link to an attached file. Keep those too.", prompt, StringComparison.Ordinal);
        Assert.Contains("Where their change and the changed description disagree, ask with `hatch ask` and stop.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("size cap", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("sent back", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("## Changed since this brief", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("The change to work out", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_specification_change_is_in_a_fence_longer_than_any_run_of_backticks_inside_it()
    {
        var prompt = Edited("Use ```` four ticks.", "Use ```` four ticks, please.");

        Assert.Contains("\n`````\nUse ```` four [-ticks.-] {+ticks, please.+}\n`````\n", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_specification_section_follows_the_principles_where_the_description_section_is_absent()
    {
        var prompt = Edited("old words", "new words", ambitionTitle: "The ambition's title");

        var principles = prompt.IndexOf("## Principles", StringComparison.Ordinal);
        var edited = prompt.IndexOf(SpecHeading, StringComparison.Ordinal);

        Assert.True(principles >= 0 && edited > principles, "after the principles");
        Assert.DoesNotContain("## The description has changed", prompt, StringComparison.Ordinal);
        Assert.Equal(edited - 1, prompt.IndexOf("\n## ", principles + 3, StringComparison.Ordinal));
    }

    [Fact]
    public void No_specification_section_prints_without_a_record_or_a_recorded_specification_or_a_change()
    {
        var issue = Fixtures.Issue("AER-12", description: "Words.", specification: "Make the  button blue.\r\n\r\nKeep it small.", specificationWrittenByKind: "person");

        var noRecord = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: null));
        var noSpecification = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: new WorkSinceBreakdownDto("an old description", null)));
        var spacingOnly = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: new WorkSinceBreakdownDto(null, "Make the button blue.\n\n\nKeep it small. ")));

        foreach (var prompt in new[] { noRecord, noSpecification, spacingOnly })
            Assert.DoesNotContain("A person edited the Specification", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_sections_print_together_the_description_first_each_with_its_own_change()
    {
        var prompt = Edited(
            "Build the old thing.",
            "Build the new thing.",
            description: "Make the button green.",
            descriptionWas: "Make the button blue.");

        var description = prompt.IndexOf("## The description has changed", StringComparison.Ordinal);
        var specification = prompt.IndexOf(SpecHeading, StringComparison.Ordinal);

        Assert.True(description >= 0 && specification > description, "the description's section first");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(prompt, "## The description has changed").Count);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(prompt, SpecHeading).Count);

        var descriptionSection = prompt[description..specification];
        var specificationSection = prompt[specification..];
        Assert.Contains("Make the button [-blue.-] {+green.+}", descriptionSection, StringComparison.Ordinal);
        Assert.DoesNotContain("Build the", descriptionSection, StringComparison.Ordinal);
        Assert.Contains("Build the [-old-] {+new+} thing.", specificationSection, StringComparison.Ordinal);
        Assert.DoesNotContain("Make the button", specificationSection, StringComparison.Ordinal);
        Assert.Equal(specification - 1, prompt.IndexOf("\n## ", description + 3, StringComparison.Ordinal));
    }

    [Fact]
    public void An_issue_with_nothing_changed_prints_neither_section_and_the_rest_of_the_prompt_is_unchanged()
    {
        var issue = Fixtures.Issue("AER-12", description: "Make the button blue.", specification: "Build it.", specificationWrittenByKind: "person");

        var unchanged = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: new WorkSinceBreakdownDto("Make the  button blue.\r\n", "Build it. ")));
        var none = Prompt.Compose(Fixtures.Work("AER-12", issue: issue, sinceBreakdown: null));

        Assert.DoesNotContain("## The description has changed", unchanged, StringComparison.Ordinal);
        Assert.DoesNotContain(SpecHeading, unchanged, StringComparison.Ordinal);
        Assert.Equal(none, unchanged);
    }

    private static string ManyLines(string prefix, int count, char fill) =>
        string.Join('\n', Enumerable.Range(0, count).Select(i => $"{prefix} line {i} " + new string(fill, 20)));

    [Fact]
    public void The_specification_section_is_capped_and_past_the_cap_says_what_it_left_out_and_names_the_events()
    {
        var prompt = Edited(ManyLines("old", 3000, 'x'), ManyLines("new", 3000, 'y'));

        Assert.Contains(SpecHeading, prompt, StringComparison.Ordinal);
        Assert.Contains("lines of the change left out: this section is at its size cap.", prompt, StringComparison.Ordinal);
        Assert.Contains("`hatch api GET '/api/issues/AER-12/events?kind=respecified&text=full'` holds every version of the Specification, newest first, a hundred to a page. Pass the last `id` as `before` to read the next page.", prompt, StringComparison.Ordinal);
        Assert.Contains("[-old-] {+new+} line 0 ", prompt, StringComparison.Ordinal);
        Assert.Contains("Keep their change.", prompt, StringComparison.Ordinal);

        // The brief above prints the whole Specification, so look only at the section.
        var section = prompt[prompt.IndexOf(SpecHeading, StringComparison.Ordinal)..];
        Assert.DoesNotContain("new line 2999", section, StringComparison.Ordinal);
        var fenced = section[section.IndexOf("\n```\n", StringComparison.Ordinal)..];
        fenced = fenced[..fenced.IndexOf("\n```\n", 5, StringComparison.Ordinal)];
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(fenced) <= Prompt.MaxChangeSectionBytes + 8);
    }

    [Fact]
    public void One_section_at_its_cap_does_not_shorten_the_other()
    {
        var prompt = Edited(
            "Build the old thing.",
            "Build the new thing.",
            description: ManyLines("new", 3000, 'y'),
            descriptionWas: ManyLines("old", 3000, 'x'));

        var description = prompt.IndexOf("## The description has changed", StringComparison.Ordinal);
        var specification = prompt.IndexOf(SpecHeading, StringComparison.Ordinal);

        Assert.Contains("this section is at its size cap.", prompt[description..specification], StringComparison.Ordinal);

        var specificationSection = prompt[specification..];
        Assert.Contains("Build the [-old-] {+new+} thing.", specificationSection, StringComparison.Ordinal);
        Assert.DoesNotContain("size cap", specificationSection, StringComparison.Ordinal);
    }

    // ---- HA-2956: a person changes their mind part-way ----

    // Hatch.Cli.Tests cannot see the migration that words the stock rows, so this is the
    // children paragraph of the story row in it, copied.
    internal const string RowOnTheChildren =
        "Where the prompt lists its children, revise them and file no second set. Leave a\n"
        + "finished child, one in a terminal column or the column that merges, as it is.\n"
        + "Rewrite the Specification of an unfinished child the change touches, keeping any\n"
        + "edit a person made to it.";

    /// <summary>A parent sent back to the breakdown column: a changed description, two children, and the row's words.</summary>
    internal static WorkDto SentBackWithChildren() =>
        Fixtures.Work(
            "AER-12",
            from: "To Do",
            issue: Fixtures.Issue("AER-12", description: "Make the button green.", specification: "Spec.", specificationWrittenByKind: "key"),
            sinceBreakdown: new WorkSinceBreakdownDto("Make the button blue.", null),
            children: [Fixtures.Card("AER-13", statusId: 2), Fixtures.Card("AER-14", statusId: 4)])
        with { Playbook = Fixtures.Playbook() with { Prompt = RowOnTheChildren } };

    [Fact]
    public void A_parent_sent_back_prints_the_rows_words_the_changed_description_and_where_each_child_stands_in_that_order()
    {
        var prompt = Prompt.Compose(SentBackWithChildren());

        var row = prompt.IndexOf("Where the prompt lists its children, revise them and file no second set.", StringComparison.Ordinal);
        var change = prompt.IndexOf("## The description has changed", StringComparison.Ordinal);
        var children = prompt.IndexOf("## Its children", StringComparison.Ordinal);

        Assert.True(row >= 0, "the row's words on the children");
        Assert.True(change > row, "the changed description comes after the row's words");
        Assert.True(children > change, "the children come after the changed description");
        Assert.Contains("Make the button [-blue.-] {+green.+}", prompt[change..children], StringComparison.Ordinal);
        Assert.Contains("AER-13  [task]  A child  (To Do)", prompt[children..], StringComparison.Ordinal);
        Assert.Contains("AER-14  [task]  A child  (In Review)", prompt[children..], StringComparison.Ordinal);
    }

    // ---- HA-1210: a session is pointed at hatch-planning.md, never the whole of hatch.md ----

    [Fact]
    public void The_prompt_never_points_a_session_at_the_whole_of_hatch_md()
    {
        var composed = new[]
        {
            Prompt.Compose(Fixtures.Work("AER-12")),
            Prompt.Compose(Fixtures.Work("AER-12", landing: Landings.Trunk)),
            Prompt.Compose(Fixtures.Work("AER-12", noLink: true)),
        };

        foreach (var text in composed)
            Assert.Contains("docs/hatch-planning.md", text, StringComparison.Ordinal);

        // A session's context is smaller than the file, so hatch.md may only be pointed at by anchor, never handed over whole.
        foreach (var text in composed.Append(Prompt.WrapUp("AER-12")))
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(text, @"docs/hatch[.]md(?!#)"),
                $"a prompt points at the whole of docs/hatch.md:\n{text}");
    }

    // ---- Changed since this brief ----

    private static RepoSince Landed(string? where = null) =>
        new(where, [new PathCommits(".hatch/dependencies.json",
            [new TrunkCommit("abc1234", "2026-11-10", "Deps: drop postgres, docker covers it", "The database comes from compose.\nNot a dependency.")])]);

    [Fact]
    public void Commits_since_the_brief_are_shown_with_their_subject_and_body_and_a_question_not_an_order()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), since: [Landed()]);

        Assert.Contains("## Changed since this brief", prompt, StringComparison.Ordinal);
        Assert.Contains("- `.hatch/dependencies.json`", prompt, StringComparison.Ordinal);
        Assert.Contains("  - abc1234  2026-11-10  Deps: drop postgres, docker covers it", prompt, StringComparison.Ordinal);
        Assert.Contains("    The database comes from compose.", prompt, StringComparison.Ordinal);
        Assert.Contains("    Not a dependency.", prompt, StringComparison.Ordinal);
        Assert.Contains("The brief predates these commits", prompt, StringComparison.Ordinal);
        Assert.Contains("ask with `hatch ask`", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_since_the_brief_adds_no_section()
    {
        Assert.DoesNotContain("## Changed since this brief", Prompt.Compose(Fixtures.Work("AER-12"), since: null), StringComparison.Ordinal);
        Assert.DoesNotContain("## Changed since this brief", Prompt.Compose(Fixtures.Work("AER-12"), since: []), StringComparison.Ordinal);
    }

    [Fact]
    public void The_section_comes_after_the_branch_and_before_the_children()
    {
        var branches = new[] { new BranchEntry { Path = "/checkouts/repo", Kind = BranchKind.None, Cut = "aer-12-x" } };
        var work = Fixtures.Work("AER-12", children: [Fixtures.Card("AER-13")]);

        var prompt = Prompt.Compose(work, branches: branches, since: [Landed()]);

        var branch = prompt.IndexOf("## The branch", StringComparison.Ordinal);
        var since = prompt.IndexOf("## Changed since this brief", StringComparison.Ordinal);
        var children = prompt.IndexOf("## Its children", StringComparison.Ordinal);
        Assert.True(branch >= 0 && branch < since && since < children, $"{branch} {since} {children}");
    }

    [Fact]
    public void A_second_checkout_is_labelled_by_its_remote()
    {
        var prompt = Prompt.Compose(Fixtures.Work("AER-12"), since: [Landed("repo-a"), Landed("repo-b")]);

        Assert.Contains("repo-a:", prompt, StringComparison.Ordinal);
        Assert.Contains("repo-b:", prompt, StringComparison.Ordinal);
    }

    // ---- While it was parked ----

    private const string ParkedCloseForCode =
        "Things may have changed while it was parked. Before writing any code, check the Specification against the trunk: "
        + "the files, routes, environments and accounts it names. Where one no longer holds, say so on the ticket and revise the Specification, or ask.";

    private static readonly string ParkedCloseForPlanning =
        ParkedCloseForCode.Replace("Before writing any code", "Before planning from it", StringComparison.Ordinal);

    private static WorkWhileParkedDto Parked(
        string from = "2027-01-03", string to = "2027-02-14", bool waited = false, QuestionDto? question = null) =>
        new(Utc(from), Utc(to), waited || question is not null, question);

    private static DateTimeOffset Utc(string date) =>
        DateTimeOffset.Parse($"{date}T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    private static QuestionDto WaitedFor(AskedAgainDto? askedAgain = null, params CommentDto[] answers) =>
        new(1, "AER-40", "the epic", "which processor?\nsay which", "hatch-agent", Utc("2027-01-02"), null, answers, AskedAgain: askedAgain);

    private static string ParkedPrompt(WorkWhileParkedDto parked) =>
        Prompt.Compose(Fixtures.Work("AER-12", failStatusName: "In Progress", whileParked: parked));

    [Fact]
    public void While_it_was_parked_comes_after_what_changed_since_the_brief_and_before_the_children()
    {
        var work = Fixtures.Work("AER-12", children: [Fixtures.Card("AER-13")], whileParked: Parked());

        var prompt = Prompt.Compose(work, since: [Landed()]);

        var since = prompt.IndexOf("## Changed since this brief", StringComparison.Ordinal);
        var parked = prompt.IndexOf("## While it was parked", StringComparison.Ordinal);
        var children = prompt.IndexOf("## Its children", StringComparison.Ordinal);
        Assert.True(since >= 0 && since < parked && parked < children, $"{since} {parked} {children}");
    }

    [Fact]
    public void While_it_was_parked_is_said_only_where_the_board_says_so() =>
        Assert.DoesNotContain("## While it was parked", Prompt.Compose(Fixtures.Work("AER-12")), StringComparison.Ordinal);

    [Theory]
    [InlineData("2027-01-03", "2027-02-14", "Parked from 3 January to 14 February 2027, 42 days.")]
    [InlineData("2026-12-03", "2027-02-14", "Parked from 3 December 2026 to 14 February 2027, 73 days.")]
    [InlineData("2027-01-03", "2027-01-04", "Parked from 3 January to 4 January 2027, 1 day.")]
    [InlineData("2027-01-03", "2027-01-03", "Parked on 3 January 2027, less than a day.")]
    public void While_it_was_parked_says_when_and_for_how_long(string from, string to, string line) =>
        Assert.Contains(line, ParkedPrompt(Parked(from, to)), StringComparison.Ordinal);

    [Fact]
    public void While_it_was_parked_gives_the_question_and_who_said_each_answer()
    {
        var question = WaitedFor(
            answers:
            [
                new CommentDto(2, "Ann", "the first one\nfor now", "answer", 1, null, Utc("2027-01-05")),
                new CommentDto(3, "Bo", "agreed", "answer", 1, null, Utc("2027-01-06")),
            ]);

        var prompt = ParkedPrompt(Parked(question: question));

        Assert.Contains("It waited for a question on AER-40: which processor? say which", prompt, StringComparison.Ordinal);
        Assert.Contains("Ann answered: the first one for now", prompt, StringComparison.Ordinal);
        Assert.Contains("Bo answered: agreed", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("It is still open.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void While_it_was_parked_says_an_unanswered_question_is_still_open() =>
        Assert.Contains("It is still open.", ParkedPrompt(Parked(question: WaitedFor())), StringComparison.Ordinal);

    [Theory]
    [InlineData("AER-50", "It was set aside and is asked again on AER-50.")]
    [InlineData(null, "It was set aside and is asked again on another ticket.")]
    public void While_it_was_parked_says_where_a_set_aside_question_is_asked_now(string? key, string line)
    {
        var prompt = ParkedPrompt(Parked(question: WaitedFor(new AskedAgainDto(key))));

        Assert.Contains(line, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("It is still open.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void While_it_was_parked_only_says_a_hidden_question_exists() =>
        Assert.Contains(
            "It waited for a question on a ticket you cannot see.", ParkedPrompt(Parked(waited: true)), StringComparison.Ordinal);

    [Fact]
    public void While_it_was_parked_asks_a_coding_session_to_check_before_writing_code()
    {
        var prompt = ParkedPrompt(Parked());

        Assert.Contains(ParkedCloseForCode, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("It waited for", prompt, StringComparison.Ordinal);
    }

    /// <summary>An analysis session may run git, and still writes no code.</summary>
    [Fact]
    public void While_it_was_parked_asks_an_analysis_session_to_check_before_planning()
    {
        var work = Fixtures.Work(
            "AER-12", from: "To Do", to: "In Progress", failStatusName: "In Progress", whileParked: Parked()) with
        {
            FromStatus = Fixtures.Status(2, "To Do"),
        };

        var prompt = Prompt.Compose(work);

        Assert.Contains(ParkedCloseForPlanning, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Before writing any code, check", prompt, StringComparison.Ordinal);
    }
}
