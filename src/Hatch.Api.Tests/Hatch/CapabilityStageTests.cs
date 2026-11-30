using Hatch.Api.Modules.Hatch;

namespace Hatch.Api.Tests.Hatch;

/// <summary>
/// <see cref="CapabilityStage.Of"/>: which stage wins where more than one is true of a
/// capability, on boards of several shapes. The route's own reads are pinned in
/// <see cref="AmbitionProgressControllerTests"/>.
/// </summary>
public class CapabilityStageTests
{
    private static readonly EfHatchStatus Idea = new() { Id = 1, Name = "idea", SortOrder = 10 };
    private static readonly EfHatchStatus Todo = new() { Id = 2, Name = "todo", SortOrder = 20 };
    private static readonly EfHatchStatus Doing = new() { Id = 3, Name = "doing", SortOrder = 30, IsImplementation = true };
    private static readonly EfHatchStatus Review = new() { Id = 4, Name = "review", SortOrder = 35 };
    private static readonly EfHatchStatus Approve = new() { Id = 5, Name = "approve", SortOrder = 38, IsProtected = true };
    private static readonly EfHatchStatus Done = new() { Id = 6, Name = "done", SortOrder = 40, IsTerminal = true };
    private static readonly EfHatchStatus Shelved = new() { Id = 7, Name = "shelved", SortOrder = 50, IsDeferred = true };

    private static readonly List<EfHatchStatus> Board = [Idea, Todo, Doing, Review, Approve, Done, Shelved];

    private static string Stage(List<EfHatchStatus> board, bool holds, params EfHatchStatus[] serving) =>
        CapabilityStage.Of(board, holds, serving.Select(s => s.Id).ToList());

    [Fact]
    public void ACapabilityThatHolds_IsDelivered_WhateverItsEpicsSay() =>
        Assert.Equal("delivered", Stage(Board, true, Review, Doing, Todo));

    [Fact]
    public void ACapabilityThatHolds_WithNoEpic_IsDelivered() =>
        Assert.Equal("delivered", Stage(Board, true));

    [Fact]
    public void ACapabilityNoEpicServes_IsNotStarted() =>
        Assert.Equal("not_started", Stage(Board, false));

    [Fact]
    public void ACapabilityServedOnlyByAClosedEpic_IsNotStarted() =>
        Assert.Equal("not_started", Stage(Board, false, Done));

    [Fact]
    public void ACapabilityServedOnlyByADeferredEpic_IsNotStarted() =>
        Assert.Equal("not_started", Stage(Board, false, Shelved, Done));

    [Fact]
    public void AClosedEpic_DoesNotLiftWhatAnOpenOneReads() =>
        Assert.Equal("planned", Stage(Board, false, Done, Shelved, Todo));

    [Fact]
    public void AnEpicLeftOfImplementation_IsPlanned()
    {
        Assert.Equal("planned", Stage(Board, false, Idea));
        Assert.Equal("planned", Stage(Board, false, Todo));
    }

    [Fact]
    public void AnEpicInImplementation_IsBuilding() =>
        Assert.Equal("building", Stage(Board, false, Doing));

    [Fact]
    public void AnEpicInReview_IsInReview() =>
        Assert.Equal("in_review", Stage(Board, false, Review));

    [Fact]
    public void AnEpicInAProtectedColumnRightOfReview_IsInReview() =>
        Assert.Equal("in_review", Stage(Board, false, Approve));

    [Fact]
    public void WhereTwoEpicsServeOne_TheFurthestAlongDecides()
    {
        Assert.Equal("building", Stage(Board, false, Todo, Doing));
        Assert.Equal("building", Stage(Board, false, Doing, Todo));
        Assert.Equal("in_review", Stage(Board, false, Doing, Review, Todo));
        Assert.Equal("in_review", Stage(Board, false, Review, Doing));
    }

    [Fact]
    public void ABoardWithNoImplementationColumn_ReadsPlannedUnlessAnEpicIsInReviewOrBeyond()
    {
        // The review column is the last one before the terminal; nothing is ticked, and no
        // column advances into it, so there is no implementation column.
        List<EfHatchStatus> onlyReview = [new() { Id = 1, Name = "open", SortOrder = 10 }, new() { Id = 2, Name = "closed", SortOrder = 20, IsTerminal = true }];
        Assert.Equal("in_review", CapabilityStage.Of(onlyReview, false, [1]));

        // Here every column before the terminal one is protected, so there is no review column either.
        List<EfHatchStatus> gated = [new() { Id = 1, Name = "gate", SortOrder = 10, IsProtected = true }, new() { Id = 2, Name = "closed", SortOrder = 20, IsTerminal = true }];
        Assert.Equal("planned", CapabilityStage.Of(gated, false, [1]));
    }

    [Fact]
    public void NoColumnIsFoundByItsName()
    {
        var renamed = Board.Select(s => new EfHatchStatus
        {
            Id = s.Id, Name = $"column {s.Id * 11}", SortOrder = s.SortOrder, IsImplementation = s.IsImplementation,
            IsProtected = s.IsProtected, IsTerminal = s.IsTerminal, IsDeferred = s.IsDeferred,
        }).ToList();

        Assert.Equal("planned", Stage(renamed, false, Todo));
        Assert.Equal("building", Stage(renamed, false, Doing));
        Assert.Equal("in_review", Stage(renamed, false, Review));
        Assert.Equal("in_review", Stage(renamed, false, Approve));
        Assert.Equal("not_started", Stage(renamed, false, Done));
    }
}
