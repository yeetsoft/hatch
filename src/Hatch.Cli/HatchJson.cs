using System.Text.Json.Serialization;

namespace Hatch.Cli;

/// <summary>
/// Every record that crosses the wire, with its reader and writer generated at
/// compile time instead of discovered by reflection at runtime.
/// </summary>
/// <remarks>
/// <para>Not an optimisation. <c>make publish-hatch</c> trims the binary, and a
/// trimmed .NET application has reflection-based serialization switched off
/// outright - <c>JsonSerializer.Deserialize&lt;BoardDto&gt;</c> throws
/// "Reflection-based serialization has been disabled for this application" on
/// the first call, on the operator's machine and nowhere before it. This is
/// what makes the shipped binary work at all.</para>
///
/// <para>A type that is not listed here throws where it is used rather than
/// coming back with its fields empty, which is the right way round: a wire
/// record nobody registered is a bug in this file, and it says so at the call
/// that needed it.</para>
///
/// <para>The server writes enums as strings; <c>UseStringEnumConverter</c> is
/// what lets the trimmed binary read them.</para>
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]

// What is read.
[JsonSerializable(typeof(BoardDto))]
[JsonSerializable(typeof(IssueDto))]
[JsonSerializable(typeof(WorkDto))]
[JsonSerializable(typeof(CommentDto))]
[JsonSerializable(typeof(WorkLogEntryDto))]
[JsonSerializable(typeof(ClaimTakenDto))]
[JsonSerializable(typeof(ClaimPreemptedDto))]
[JsonSerializable(typeof(RunnerInstructionDto))]
[JsonSerializable(typeof(RunnerSessionRefusalDto))]
[JsonSerializable(typeof(ConversationTurnDto))]
[JsonSerializable(typeof(ConversationPiecesResponse))]
[JsonSerializable(typeof(PartPassDto))]
[JsonSerializable(typeof(PartPassEndDto))]
[JsonSerializable(typeof(RunnerTakeoverDto))]
[JsonSerializable(typeof(ConversationTakeoverStandingRequest))]
[JsonSerializable(typeof(ConversationTakeoverReturnedRequest))]
[JsonSerializable(typeof(RunnerDto))]
[JsonSerializable(typeof(List<RunnerDto>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(CredentialDto))]
[JsonSerializable(typeof(MeDto))]
[JsonSerializable(typeof(MeScopeDto))]
[JsonSerializable(typeof(List<StatusDto>))]
[JsonSerializable(typeof(List<CommentDto>))]
[JsonSerializable(typeof(List<IssueEventDto>))]
[JsonSerializable(typeof(List<QuestionDto>))]
[JsonSerializable(typeof(List<IssueCardDto>))]
[JsonSerializable(typeof(List<QueueEntryDto>))]
[JsonSerializable(typeof(List<IdleQueueRowDto>))]
[JsonSerializable(typeof(List<ReviewCheckDto>))]
[JsonSerializable(typeof(List<FinishedPullRequestDto>))]
[JsonSerializable(typeof(MergeCheckDto))]
[JsonSerializable(typeof(LandingDto))]
[JsonSerializable(typeof(BuildCheckDto))]
[JsonSerializable(typeof(TrunkBuildDto))]
[JsonSerializable(typeof(List<TrunkBuildDto>))]
[JsonSerializable(typeof(ProjectRepositoryDto))]
[JsonSerializable(typeof(List<ProjectRepositoryDto>))]
[JsonSerializable(typeof(PlaybookFilesDto))]
[JsonSerializable(typeof(PlaybookFileDto))]
[JsonSerializable(typeof(DependencyFilesDto))]
[JsonSerializable(typeof(DependencyFileDto))]
[JsonSerializable(typeof(ChangelogFilesDto))]
[JsonSerializable(typeof(ChangelogFileDto))]
[JsonSerializable(typeof(ChangelogDto))]
[JsonSerializable(typeof(ChangelogDayDto))]
[JsonSerializable(typeof(ChangelogEntryDto))]
[JsonSerializable(typeof(ActivityReportDto))]
[JsonSerializable(typeof(ChangelogMonthDto))]
[JsonSerializable(typeof(List<ProjectDto>))]
[JsonSerializable(typeof(List<ProjectFeedStandingDto>))]
[JsonSerializable(typeof(List<ProjectScreeningStandingDto>))]
[JsonSerializable(typeof(DreamDto))]
[JsonSerializable(typeof(AttentionDto))]
[JsonSerializable(typeof(WaitingDto))]
[JsonSerializable(typeof(RunnerMintedDto))]
[JsonSerializable(typeof(AttachmentDto))]
[JsonSerializable(typeof(CapabilityDto))]
[JsonSerializable(typeof(List<CapabilityDto>))]
[JsonSerializable(typeof(List<AreaDto>))]
[JsonSerializable(typeof(AreaNumberDto))]
[JsonSerializable(typeof(List<AreaNumberDto>))]
[JsonSerializable(typeof(AreaNumberBatchDto))]
[JsonSerializable(typeof(AreaNumbersRemovedDto))]
[JsonSerializable(typeof(AreaNumbersRefusedDto))]
[JsonSerializable(typeof(ReadinessDto))]
[JsonSerializable(typeof(ProjectLadderDto))]
[JsonSerializable(typeof(LadderProposalRequest))]
[JsonSerializable(typeof(LadderProposalDto))]
[JsonSerializable(typeof(List<LadderProposalDto>))]
[JsonSerializable(typeof(CapabilityVerdictDto))]
[JsonSerializable(typeof(List<ServedCapabilityDto>))]
[JsonSerializable(typeof(ChangeDto))]
[JsonSerializable(typeof(List<ChangeDto>))]
[JsonSerializable(typeof(ChangeOutcomeDto))]
[JsonSerializable(typeof(MineTodosDto))]

// What is written.
[JsonSerializable(typeof(IssueCreateRequest))]
[JsonSerializable(typeof(CreateRunnerRequest))]
[JsonSerializable(typeof(CommentCreateRequest))]
[JsonSerializable(typeof(AreaNumberRequest))]
[JsonSerializable(typeof(AreaNumberBatchRequest))]
[JsonSerializable(typeof(DreamCreateRequest))]
[JsonSerializable(typeof(MessageDeliverRequest))]
[JsonSerializable(typeof(IssueMoveRequest))]
[JsonSerializable(typeof(IssuePatchRequest))]
[JsonSerializable(typeof(HumanWorkRequest))]
[JsonSerializable(typeof(IssueDependencyRequest))]
[JsonSerializable(typeof(OnePrRequest))]
[JsonSerializable(typeof(DangerousRequest))]
[JsonSerializable(typeof(KnownFailureDto))]
[JsonSerializable(typeof(List<KnownFailureDto>))]
[JsonSerializable(typeof(KnownFailureRequest))]
[JsonSerializable(typeof(KnownFailureRetireRequest))]
[JsonSerializable(typeof(OmitRunnerRequest))]
[JsonSerializable(typeof(RunnerRefusedModelsWriteRequest))]
[JsonSerializable(typeof(NoCodeRequest))]
[JsonSerializable(typeof(StopgapRequest))]
[JsonSerializable(typeof(HumanNoteDto))]
[JsonSerializable(typeof(IssuePicksRequest))]
[JsonSerializable(typeof(WaitingPullRequestRequest))]
[JsonSerializable(typeof(ContributionRequest))]
[JsonSerializable(typeof(ContributionDto))]
[JsonSerializable(typeof(ReleaseNoteRequest))]
[JsonSerializable(typeof(WorkLogEntryRequest))]
[JsonSerializable(typeof(ClaimRequest))]
[JsonSerializable(typeof(ClaimHeartbeatRequest))]
[JsonSerializable(typeof(RunnerHeartbeatRequest))]
[JsonSerializable(typeof(MergeCheckRequest))]
[JsonSerializable(typeof(LandingWriteRequest))]
[JsonSerializable(typeof(BuildCheckRequest))]
[JsonSerializable(typeof(StallRequest))]
[JsonSerializable(typeof(VerdictCreateRequest))]
[JsonSerializable(typeof(TrainRestartHeardRequest))]
[JsonSerializable(typeof(TrunkBuildRequest))]
[JsonSerializable(typeof(PullRequestMergedRequest))]
[JsonSerializable(typeof(PullRequestClosedRequest))]
[JsonSerializable(typeof(PullRequestStateRequest))]
[JsonSerializable(typeof(SecondTriesRequest))]
[JsonSerializable(typeof(List<SecondTryOutcomeDto>))]
[JsonSerializable(typeof(BroughtCurrentRequest))]
[JsonSerializable(typeof(PullRequestPushbackRequest))]
[JsonSerializable(typeof(PullRequestEmptiedRequest))]
[JsonSerializable(typeof(NightState))]
[JsonSerializable(typeof(SessionRecord))]
[JsonSerializable(typeof(VersionReport))]
[JsonSerializable(typeof(BoardRecord))]
[JsonSerializable(typeof(BuildRequest))]
[JsonSerializable(typeof(UsageProbeVerdict))]
[JsonSerializable(typeof(List<ProjectRepositoryWriteRequest>))]
[JsonSerializable(typeof(PlaybookFileRequest))]
[JsonSerializable(typeof(DependencyFileRequest))]
[JsonSerializable(typeof(ChangelogFileRequest))]
[JsonSerializable(typeof(AreaCreateRequest))]
[JsonSerializable(typeof(AreaPatchRequest))]
[JsonSerializable(typeof(CapabilityCreateRequest))]
[JsonSerializable(typeof(CapabilityPatchRequest))]
[JsonSerializable(typeof(CapabilityOrderRequest))]
[JsonSerializable(typeof(CapabilityVerdictRequest))]
[JsonSerializable(typeof(IssueServesWriteRequest))]
[JsonSerializable(typeof(ChangeOutcomeRequest))]
[JsonSerializable(typeof(ConversationPiecesRequest))]
[JsonSerializable(typeof(ConversationEndRequest))]
[JsonSerializable(typeof(PartPassEndRequest))]

// What a hook prints for the session that ran it.
[JsonSerializable(typeof(PostToolUseOutput))]
[JsonSerializable(typeof(StopBlock))]
[JsonSerializable(typeof(ClampFact))]
internal sealed partial class HatchJson : JsonSerializerContext;
