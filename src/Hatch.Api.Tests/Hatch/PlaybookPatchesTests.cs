using Hatch.Api.Modules.Hatch;
using Hatch.Contracts;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// What <see cref="PlaybookPatches.Apply"/> resolves, with no database: it is
/// pure, so a state and a request are all it needs. The refusals are
/// <see cref="PlaybooksControllerTests"/>'s business, through the route.
/// </summary>
public class PlaybookPatchesTests
{
    private static PlaybookState State(string? prompt = "custom", string? defaultPrompt = "prescribed") => new(
        FromStatusId: 1, ToStatusId: 2, Types: "task", Shape: "any",
        Prompt: prompt, DefaultPrompt: defaultPrompt, Model: "sonnet", Effort: "medium",
        Budget: 5, BriefLimit: null, QuietLimitSeconds: null, DeniedTools: null, IsCheck: false, ProjectId: null);

    private static PlaybookPatchRequest Patch(string? prompt = null, string? model = null) =>
        new(FromStatusId: null, ToStatusId: null, Types: null, Prompt: prompt, Model: model, Effort: null);

    [Fact]
    public void A_prompt_equal_to_the_prescribed_one_clears_the_override()
    {
        var next = PlaybookPatches.Apply(State(), Patch(prompt: "  prescribed  "));

        Assert.Null(next.Prompt);
        Assert.Equal("prescribed", next.EffectivePrompt);
    }

    [Fact]
    public void A_blank_prompt_clears_the_override()
    {
        var next = PlaybookPatches.Apply(State(), Patch(prompt: "   "));

        Assert.Null(next.Prompt);
    }

    [Fact]
    public void A_local_model_is_set_trimmed_kept_when_null_and_cleared_when_blank()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, LocalModel: " fake:1b "));
        Assert.Equal("fake:1b", set.LocalModel);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.Equal("fake:1b", kept.LocalModel);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, LocalModel: "   "));
        Assert.Null(cleared.LocalModel);
    }

    [Fact]
    public void AnswersQuestions_is_set_kept_when_null_and_cleared_when_false()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, AnswersQuestions: true));
        Assert.True(set.AnswersQuestions);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.True(kept.AnswersQuestions);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, AnswersQuestions: false));
        Assert.False(cleared.AnswersQuestions);
    }

    [Fact]
    public void WorksOutChanges_is_set_kept_when_null_and_cleared_when_false()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, WorksOutChanges: true));
        Assert.True(set.WorksOutChanges);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.True(kept.WorksOutChanges);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, WorksOutChanges: false));
        Assert.False(cleared.WorksOutChanges);
    }

    [Fact]
    public void ShapesAmbition_is_set_kept_when_null_and_cleared_when_false()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, ShapesAmbition: true));
        Assert.True(set.ShapesAmbition);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.True(kept.ShapesAmbition);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, ShapesAmbition: false));
        Assert.False(cleared.ShapesAmbition);
    }

    /// <summary>Every one of the sixty-four ways to tick the six kinds.</summary>
    public static TheoryData<bool, bool, bool, bool, bool, bool> EveryKindCombination()
    {
        var data = new TheoryData<bool, bool, bool, bool, bool, bool>();
        for (var bits = 0; bits < 64; bits++)
            data.Add((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0, (bits & 16) != 0, (bits & 32) != 0);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryKindCombination))]
    public void A_row_is_one_of_the_six_kinds_at_most(bool isCheck, bool answers, bool worksOut, bool shapes, bool designs, bool splits)
    {
        var ticked = new[] { isCheck, answers, worksOut, shapes, designs, splits }.Count(k => k);

        Assert.Equal(ticked > 1, PlaybookPatches.MoreThanOneKind(isCheck, answers, worksOut, shapes, designs, splits));
    }

    [Fact]
    public void Designs_is_set_kept_when_null_and_cleared_when_false()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, Designs: true));
        Assert.True(set.Designs);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.True(kept.Designs);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, Designs: false));
        Assert.False(cleared.Designs);
    }

    [Fact]
    public void Splits_is_set_kept_when_null_and_cleared_when_false()
    {
        var set = PlaybookPatches.Apply(State(), new PlaybookPatchRequest(null, null, null, null, null, null, Splits: true));
        Assert.True(set.Splits);

        var kept = PlaybookPatches.Apply(set, Patch(model: "opus"));
        Assert.True(kept.Splits);

        var cleared = PlaybookPatches.Apply(set, new PlaybookPatchRequest(null, null, null, null, null, null, Splits: false));
        Assert.False(cleared.Splits);
    }

    [Fact]
    public void The_refusal_names_all_six_kinds()
    {
        Assert.Equal(
            "a playbook is a check, answers questions, works out changes, shapes an ambition, designs or splits - never more than one",
            PlaybookPatches.OneKindRefusal);
    }

    [Fact]
    public void A_field_left_null_in_the_request_is_untouched()
    {
        var current = State();

        var next = PlaybookPatches.Apply(current, Patch(model: "opus"));

        Assert.Equal("opus", next.Model);
        Assert.Equal(current with { Model = "opus" }, next);
    }
}
