import { consumptionFilterQuery, type ConsumptionFilterQuery } from '../lib/consumptionReport';
import { HttpError, refusalSentence } from '../lib/errors';
import { READ_RETRY_DELAY_MS, retriesRead } from '../lib/readRetry';
import type { PreApprovalOwn } from '../lib/preApproval';
import type { PriorityOwn } from '../lib/priority';
import type { HolidayAnswer } from '@hatch/ui/holiday';
import { handledRefusal } from '@hatch/ui/signIn';
import type {
  ActivityPage,
  PartAction,
  PartProposal,
  PartProposalPress,
  ActivityReport,
  Area,
  AreaCreateRequest,
  AreaShapeOutcome,
  AreaOrderRequest,
  AreaGoalRequest,
  AreaGoalsRequest,
  AreaGoalsResult,
  PitchVerdictBatchItem,
  PitchVerdictBatchResult,
  AreaNumber,
  AreaSlot,
  AreaPatchRequest,
  AmbitionChange,
  AmbitionChanges,
  AmbitionReport,
  AmbitionPass,
  ChangeDecisionRequest,
  ChangeOutcome,
  IssueBudget,
  CreateRunnerRequest,
  AssigneeDirectory,
  AssigneeRequest,
  Attachment,
  Attention,
  BackupStatus,
  Board,
  BoardHealth,
  Capability,
  CapabilityCreateRequest,
  CapabilityPatchRequest,
  LooseCapability,
  ChangelogReport,
  Comment,
  CommentCreateRequest,
  ConsumptionReport,
  Conversation,
  ConversationEvent,
  ConversationReceipt,
  ConversationRunner,
  CumulativeFlow,
  DecisionsOwed,
  Rework,
  DangerousRequest,
  NoCodeRequest,
  Dream,
  DreamCreateRequest,
  DreamPatchRequest,
  DreamsPage,
  Pitch,
  PitchCreateRequest,
  PitchVerdictRequest,
  PitchesPage,
  PitchSources,
  DreamShapeRequest,
  DreamWeaveRequest,
  HatchSettings,
  HatchSettingsWriteRequest,
  HumanWork,
  ImportRequest,
  ImportResult,
  HumanNote,
  Issue,
  List,
  LocalModel,
  PullInRequest,
  TitleLevel,
  IssueBulkEditRequest,
  IssueBulkResult,
  IssueCard,
  IssueCreateRequest,
  IssueDependencyRequest,
  IssueEvent,
  IssueMoveRequest,
  DreamRemandRequest,
  DreamRemandResult,
  SplitPlan,
  SplitPlanParams,
  SplitRequest,
  SplitResult,
  IssuePatchRequest,
  IssuePicksRequest,
  IssuePlaybookRequest,
  IssueRollup,
  IssueRunnerTagsWriteRequest,
  IssueSearch,
  Me,
  PeckState,
  RunningWorkSession,
  AuthMe,
  ParsedEpic,
  PastedPlan,
  AmbitionProgress,
  AmbitionRow,
  Ballot,
  Plan,
  Person,
  PersonSession,
  PersonVisit,
  ChatChannel,
  ChatManifest,
  ChatManifestChanges,
  ChatRoom,
  ChatRoomCreate,
  ChatRoomPatch,
  ChatReportNextPost,
  ChatReportPosted,
  ChatFlowNextPost,
  ChatFlowScheduleBody,
  ChatReadinessNextPost,
  ChatReadinessScheduleBody,
  ChatReadinessScheduleRow,
  ChatFlowScheduleRow,
  ChatReportScheduleBody,
  ChatReportScheduleRow,
  ChatTestResult,
  ChatDelivery,
  ChatWorkspace,
  ChatLinkRow,
  MeChat,
  MeChatLink,
  MeChatMember,
  MeChatSuggestion,
  PersonCreateRequest,
  PersonScope,
  PersonScopeWriteRequest,
  PersonWriteRequest,
  Playbook,
  LocalModelCreateRequest,
  LocalModelRow,
  PlaybookCreateRequest,
  PlaybookFilesDto,
  ChangelogFilesDto,
  DependencyFilesDto,
  PlaybookPatchRequest,
  PlaybookProposal,
  OmitRunnerRequest,
  ServedCapability,
  PlaybookProposalApproveResult,
  PlaybookProposalRejectResult,
  Project,
  ProjectCreateRequest,
  ProjectLandingWriteRequest,
  ProjectMember,
  ProjectPatchRequest,
  ProjectBindsTrackerResponse,
  ProjectBindsTrackerWriteRequest,
  ProjectStoriesOnEpicsWriteRequest,
  ProjectCheckApprovesMergeWriteRequest,
  ProjectNoCodeClosesWriteRequest,
  ProjectRunnersWorkContributionsWriteRequest,
  ProjectFilesContributionsWriteRequest,
  ProjectAllowsUnsignedCommitsWriteRequest,
  ProjectFilesSecondTryTicketsWriteRequest,
  ProjectKeysPickModelsWriteRequest,
  ProjectDecisionsLimitWriteRequest,
  ProjectShapingWriteRequest,
  ProjectClimbsWriteRequest,
  ProjectAgentAllowanceWriteRequest,
  ProjectQuestionClockWriteRequest,
  ProjectFeedStanding,
  ProjectScreeningStanding,
  ProjectFeedWriteRequest,
  ProjectScreeningWriteRequest,
  ProjectOnePrPolicyWriteRequest,
  ProjectPriorityWriteRequest,
  ProjectLadder,
  LadderProposal,
  LadderLevel,
  ProjectRepoSourcedWriteRequest,
  ProjectRepository,
  ProjectReportNote,
  KnownFailure,
  KnownFailureInput,
  ProjectRepositoryWriteRequest,
  ProjectRunnerTagsWriteRequest,
  Question,
  QuestionLevel,
  QuestionOverturn,
  QuestionPromote,
  ProjectEvent,
  QueueEntry,
  ReadinessAreaList,
  ReadinessAreaPage,
  ReadinessRead,
  SavedReadinessViews,
  Train,
  TrainRestart,
  TrainsRead,
  Revision,
  Runner,
  RunnerDownloads,
  RunnerFailures,
  RunnerMinted,
  RunnerOrderRequest,
  RunnerPatchRequest,
  RunnerSessionPatchRequest,
  GoToAnswer,
  SearchResult,
  SessionSort,
  Status,
  StatusCreateRequest,
  StatusPatchRequest,
  StatusRunnerTagsWriteRequest,
  Timeline,
  GooseAction,
  GooseFinding,
  GooseFindingBugRequest,
  GooseRun,
  GooseRunDetail,
  Part,
  PartLook,
  PartPassDetail,
  PartPassRow,
  PartThread,
  PartThreadPatchRequest,
  PartWriteRequest,
  WaitingItem,
  WaitWeeks,
  TrunkBuildBugRequest,
  TimeSplit,
  Utilization,
  WipReport,
  WipSection,
  WipSectionRequest,
  Work,
  WorkLog,
  WorkLogByPlaybook,
  WorkLogHistory,
  WorkLogSessions,
} from '../types';

async function fetchJson<T>(path: string, init?: RequestInit): Promise<T> {
  const request: RequestInit = {
    // Only a string body is ours to label. FormData sets its own content type
    // with the multipart boundary in it, and stating one here would produce a
    // header the server cannot parse the body against.
    headers: {
      Accept: 'application/json',
      ...(typeof init?.body === 'string' ? { 'Content-Type': 'application/json' } : {}),
    },
    ...init,
  };
  const method = init?.method ?? 'GET';
  const aborted = () => init?.signal?.aborted === true;
  // A read that lands while Hatch is being redeployed is tried once more, so
  // the page shows no error for a gap of a moment. A write never is.
  let res: Response | undefined;
  try {
    res = await fetch(path, request);
  } catch (e) {
    if (!(e instanceof TypeError) || !retriesRead(method, { threw: true }, aborted())) throw e;
  }
  if (res === undefined || retriesRead(method, { status: res.status }, aborted())) {
    await new Promise((resolve) => setTimeout(resolve, READ_RETRY_DELAY_MS));
    res = await fetch(path, request);
  }
  if (await handledRefusal(res)) {
    // Navigating away; this promise is abandoned with the document.
    return await new Promise<T>(() => {});
  }
  if (!res.ok) {
    const text = await res.text();
    const fallback = `${init?.method ?? 'GET'} ${path} failed: ${res.status} ${res.statusText}`;
    let body: unknown;
    try {
      body = JSON.parse(text);
    } catch {
      body = undefined;
    }
    throw new HttpError(refusalSentence(text, fallback), res.status, body);
  }
  // 204s (every DELETE here) have no body, and res.json() throws on empty input.
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

const asJson = (body: unknown): RequestInit => ({ body: JSON.stringify(body) });

/** The display key in a URL. Keys are ASCII by construction, but a malformed
    one must not be able to reach outside its path segment. */
const seg = (key: string) => encodeURIComponent(key);

/** The reader's minutes east of UTC. A read that answers `humanWorkState` sends
    it, so a date-only start is judged in the reader's day. */
const readerOffset = () => String(-new Date().getTimezoneOffset());

// ---- Board ----

export const getBoard = () => fetchJson<Board>(`/api/board?offsetMinutes=${readerOffset()}`);

/** The most keys `GET /api/board/cards` answers at once. */
const CARDS_AT_A_TIME = 100;

/**
 * The card for each key that exists and the caller's scope reaches, in no
 * particular order; a key the server leaves out is simply absent. No keys is
 * answered here with no request, as `getGoTo`'s empty query is. More than the
 * server takes at once go in several reads.
 */
export const getBoardCards = async (keys: string[], signal?: AbortSignal): Promise<IssueCard[]> => {
  if (keys.length === 0) return [];
  const reads: Promise<IssueCard[]>[] = [];
  for (let at = 0; at < keys.length; at += CARDS_AT_A_TIME) {
    const chunk = keys.slice(at, at + CARDS_AT_A_TIME);
    reads.push(fetchJson<IssueCard[]>(`/api/board/cards?keys=${chunk.join(',')}&offsetMinutes=${readerOffset()}`, { signal }));
  }
  return (await Promise.all(reads)).flat();
};

/** How many cards each Done column, and each limited column (Draft, Breakdown,
    Backlog), is asked for on the board page until a person presses "Show all". */
export const BOARD_LIMITED_CARDS = 30;

/** The board with each terminal column limited to its newest cards and each
    limited column to its first. The answer carries `terminalCounts`,
    `columnCounts` and `trimmedStories`. `fullColumns` names the columns a
    person pressed "Show all" on, which come whole. */
export const getBoardTrimmed = (fullColumns: readonly number[] = [], parked?: 'counts' | 'cards') =>
  fetchJson<Board>(
    `/api/board?terminalCards=${BOARD_LIMITED_CARDS}&columnCards=${BOARD_LIMITED_CARDS}` +
      (fullColumns.length > 0 ? `&fullColumns=${fullColumns.join(',')}` : '') +
      (parked ? `&parked=${parked}` : '') +
      `&offsetMinutes=${readerOffset()}`,
  );

// ---- Projects ----

export const getProjects = () => fetchJson<Project[]>('/api/projects');
export const createProject = (request: ProjectCreateRequest) =>
  fetchJson<Project>('/api/projects', { method: 'POST', ...asJson(request) });
export const patchProject = (id: number, request: ProjectPatchRequest) =>
  fetchJson<Project>(`/api/projects/${id}`, { method: 'PATCH', ...asJson(request) });
export const deleteProject = (id: number) =>
  fetchJson<void>(`/api/projects/${id}`, { method: 'DELETE' });
export const putProjectRepositories = (id: number, request: ProjectRepositoryWriteRequest[]) =>
  fetchJson<ProjectRepository[]>(`/api/projects/${id}/repositories`, { method: 'PUT', ...asJson(request) });
export const putProjectLanding = (id: number, request: ProjectLandingWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/landing`, { method: 'PUT', ...asJson(request) });
export const putProjectPlaybooksSource = (id: number, request: ProjectRepoSourcedWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/playbooks-source`, { method: 'PUT', ...asJson(request) });
/** The project's report note, or all three fields null where none is written. */
export const getProjectReportNote = (id: number) =>
  fetchJson<ProjectReportNote>(`/api/projects/${id}/report-note`);
/** Saves the project's report note; null clears it. A refusal carries the server's own sentence. */
export const putProjectReportNote = (id: number, note: string | null) =>
  fetchJson<ProjectReportNote>(`/api/projects/${id}/report-note`, { method: 'PUT', ...asJson({ note }) });
/** A project's known failures, newest confirmed first: the active ones, the retired ones, or all. */
export const getKnownFailures = (projectId: number, retired: 'false' | 'true' | 'all' = 'false') =>
  fetchJson<KnownFailure[]>(`/api/projects/${projectId}/known-failures?retired=${retired}`);
/** Records a known failure; an active one of the same name is re-confirmed instead. */
export const recordKnownFailure = (projectId: number, input: KnownFailureInput) =>
  fetchJson<KnownFailure>(`/api/projects/${projectId}/known-failures`, { method: 'POST', ...asJson(input) });
/** Retires a known failure, with an optional note. */
export const retireKnownFailure = (projectId: number, failureId: number, note: string | null) =>
  fetchJson<KnownFailure>(`/api/projects/${projectId}/known-failures/${failureId}/retire`, {
    method: 'POST',
    ...asJson({ note }),
  });
export const putProjectReflection = (id: number, cadenceDays: number | null) =>
  fetchJson<Project>(`/api/projects/${id}/reflection`, { method: 'PUT', ...asJson({ cadenceDays }) });
/** Files the reflection the dialog's *Reflect now* button asks for, or
    answers the one already filed - see ProjectsController.PostReflect.
    Owner-only, same gate as putProjectLanding. */
export const fileProjectReflection = (id: number) =>
  fetchJson<Issue>(`/api/projects/${id}/reflect`, { method: 'POST' });
export const putProjectRunnerTags = (id: number, request: ProjectRunnerTagsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/runner-tags`, { method: 'PUT', ...asJson(request) });
/** Sets whether a project binds the tracker's own repository, taking the flag
    from whichever project had it - see ProjectsController.PutBindsTracker. */
export const putProjectBindsTracker = (id: number, request: ProjectBindsTrackerWriteRequest) =>
  fetchJson<ProjectBindsTrackerResponse>(`/api/projects/${id}/binds-tracker`, { method: 'PUT', ...asJson(request) });
/** Sets whether a project's board shows stories on their epics. */
export const putProjectStoriesOnEpics = (id: number, request: ProjectStoriesOnEpicsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/stories-on-epics`, { method: 'PUT', ...asJson(request) });
/** Sets whether a green check on a pull request approves its merge. */
export const putProjectCheckApprovesMerge = (id: number, request: ProjectCheckApprovesMergeWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/check-approves-merge`, { method: 'PUT', ...asJson(request) });
/** Sets whether a no-code declaration closes the ticket. */
export const putProjectNoCodeCloses = (id: number, request: ProjectNoCodeClosesWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/no-code-closes`, { method: 'PUT', ...asJson(request) });
/** Sets whether runners work a contribution's branch. */
export const putProjectRunnersWorkContributions = (id: number, request: ProjectRunnersWorkContributionsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/runners-work-contributions`, { method: 'PUT', ...asJson(request) });
/** Sets whether outside pull requests are filed as contributions. */
export const putProjectFilesContributions = (id: number, request: ProjectFilesContributionsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/files-contributions`, { method: 'PUT', ...asJson(request) });
/** Sets whether a project allows unsigned commits. */
export const putProjectAllowsUnsignedCommits = (id: number, request: ProjectAllowsUnsignedCommitsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/allows-unsigned-commits`, { method: 'PUT', ...asJson(request) });
/** Sets whether the board files a bug for a test that keeps needing a second try. */
export const putProjectFilesSecondTryTickets = (id: number, request: ProjectFilesSecondTryTicketsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/files-second-try-tickets`, { method: 'PUT', ...asJson(request) });
/** Sets whether an API key may set or lower an issue's picks. */
export const putProjectKeysPickModels = (id: number, request: ProjectKeysPickModelsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/keys-pick-models`, { method: 'PUT', ...asJson(request) });
/** Sets, or with null clears, how many decisions a project may owe at once. */
export const putProjectDecisionsLimit = (id: number, request: ProjectDecisionsLimitWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/decisions-limit`, { method: 'PUT', ...asJson(request) });
/** Sets how many shaping tickets a project may file a day. */
export const putProjectShaping = (id: number, request: ProjectShapingWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/shaping`, { method: 'PUT', ...asJson(request) });
/** Sets how many of a project's areas climb at once. */
export const putProjectClimbs = (id: number, request: ProjectClimbsWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/climbs`, { method: 'PUT', ...asJson(request) });
/** Sets how many pitches a day an agent's yes may start in a project. */
export const putProjectAgentAllowance = (id: number, request: ProjectAgentAllowanceWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/agent-allowance`, { method: 'PUT', ...asJson(request) });
/** Sets, or with all three null clears, how long a project's questions wait before the board settles them. */
export const putProjectQuestionClock = (id: number, request: ProjectQuestionClockWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/question-clock`, { method: 'PUT', ...asJson(request) });
/** Sets, or with a null floor clears, a project's feed. */
export const putProjectFeed = (id: number, request: ProjectFeedWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/feed`, { method: 'PUT', ...asJson(request) });
/** Sets whether runners read a project's pitches from outside. */
export const putProjectScreening = (id: number, request: ProjectScreeningWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/screening`, { method: 'PUT', ...asJson(request) });
/** Sets whether a ticket's work must land in one pull request. */
export const putProjectOnePrPolicy = (id: number, request: ProjectOnePrPolicyWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/one-pr-policy`, { method: 'PUT', ...asJson(request) });
/** Sets how much a project matters to the loop. */
export const putProjectPriority = (id: number, request: ProjectPriorityWriteRequest) =>
  fetchJson<Project>(`/api/projects/${id}/priority`, { method: 'PUT', ...asJson(request) });
/** A project's ladder: the YAML to edit, and the version a write must say it was made from. */
export const getProjectLadder = (id: number) => fetchJson<ProjectLadder>(`/api/projects/${id}/ladder`);
/** Replaces the whole ladder from YAML; an empty string clears it. A refusal is a 400 with `{ faults }`, or a 409 where `basedOn` is stale. Owner-only. */
export const putProjectLadder = (id: number, yaml: string, basedOn: number) =>
  fetchJson<ProjectLadder>(`/api/projects/${id}/ladder`, { method: 'PUT', ...asJson({ basedOn, yaml }) });
/** Replaces the whole ladder from its parts: the stage names and levels by number. A refusal is a 400 with `{ faults }`, or a 409 where `basedOn` is stale. Owner-only. */
export const putProjectLadderFields = (
  id: number,
  basedOn: number,
  stages: Record<string, string>,
  levels: Record<string, LadderLevel>,
) => fetchJson<ProjectLadder>(`/api/projects/${id}/ladder`, { method: 'PUT', ...asJson({ basedOn, stages, levels }) });
/** The proposals to change a project's ladder that wait on an owner, oldest first. */
export const getLadderProposals = (id: number) => fetchJson<LadderProposal[]>(`/api/projects/${id}/ladder/proposals`);
/** Approves a pending proposal, which writes it as the ladder. Owner-only. */
export const approveLadderProposal = (id: number, proposalId: number) =>
  fetchJson<LadderProposal>(`/api/projects/${id}/ladder/proposals/${proposalId}/approve`, { method: 'POST' });
/** Rejects a pending proposal, out of date or not. Owner-only. */
export const rejectLadderProposal = (id: number, proposalId: number) =>
  fetchJson<LadderProposal>(`/api/projects/${id}/ladder/proposals/${proposalId}/reject`, { method: 'POST' });
/** Sets a member's role and, given, their forge account (`""` clears it) and pre-approval switch. A field left out is left alone. */
export const putProjectMember = (
  id: number,
  personId: string,
  role: string,
  extra?: { forgeLogin?: string; preApprovesPullRequests?: boolean },
) =>
  fetchJson<ProjectMember[]>(`/api/projects/${id}/members/${seg(personId)}`, {
    method: 'PUT',
    ...asJson({ role, ...extra }),
  });
export const deleteProjectMember = (id: number, personId: string) =>
  fetchJson<ProjectMember[]>(`/api/projects/${id}/members/${seg(personId)}`, { method: 'DELETE' });
export const claimProject = (id: number) =>
  fetchJson<ProjectMember[]>(`/api/projects/${id}/claim`, { method: 'POST' });
export const putProjectLogo = (id: number, blob: Blob) =>
  fetchJson<Project>(`/api/projects/${id}/logo`, { method: 'PUT', body: blob });
export const deleteProjectLogo = (id: number) =>
  fetchJson<Project>(`/api/projects/${id}/logo`, { method: 'DELETE' });

// ---- Attachments ----

/** Stores one file. Multipart, so the browser sets the boundary and this does
    not name its own content type, as with `previewImport`. `projectId`, given,
    is sent on the query string, so the attachment can be linked to the project
    the editor is in - left off `null` or `undefined`, as `getPlan`'s does. */
export const uploadAttachment = (blob: Blob, fileName: string, projectId?: number | null) => {
  const form = new FormData();
  form.append('file', blob, fileName);
  const qs = projectId !== null && projectId !== undefined ? `?projectId=${projectId}` : '';
  return fetchJson<Attachment>(`/api/attachments${qs}`, { method: 'POST', body: form });
};

/** The attachments among `ids` that still exist, in the order asked. Ids are
    guids, so no encoding. The route caps at 100 ids and drops any unknown or
    duplicate id from the answer. */
export const getAttachments = (ids: string[]) =>
  fetchJson<Attachment[]>(`/api/attachments?ids=${ids.join(',')}`);

export const deleteAttachment = (id: string) =>
  fetchJson<void>(`/api/attachments/${id}`, { method: 'DELETE' });

// ---- Statuses ----

export const getStatuses = () => fetchJson<Status[]>('/api/statuses');
export const createStatus = (request: StatusCreateRequest) =>
  fetchJson<Status>('/api/statuses', { method: 'POST', ...asJson(request) });
export const patchStatus = (id: number, request: StatusPatchRequest) =>
  fetchJson<Status>(`/api/statuses/${id}`, { method: 'PATCH', ...asJson(request) });
export const deleteStatus = (id: number) =>
  fetchJson<void>(`/api/statuses/${id}`, { method: 'DELETE' });

/** Which columns are work in progress, and how much of one slice of the board
    may sit across them at once. Its own route because a key must not write it
    - see WipController. */
export const getWip = () => fetchJson<WipSection>('/api/wip');
export const putWip = (request: WipSectionRequest) =>
  fetchJson<WipSection>('/api/wip', { method: 'PUT', ...asJson(request) });

/** Which columns an express issue is carried past with no session. Its own
    route rather than a field on the patch, and for the same reason the
    express issue flag has one: writing it is closed to an API key - see
    StatusesController.PutExpressSkips. */
export const setExpressSkips = (id: number, expressSkips: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/express-skips`, {
    method: 'PUT',
    ...asJson({ expressSkips }),
  });

/** Whether a child standing in this column is carried on to the next one with
    no session while its parent stands in the implementation column. Its own
    route for the same reason ExpressSkips has one: writing it is closed to an
    API key - see StatusesController.PutParentPulls. */
export const setParentPulls = (id: number, parentPulls: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/parent-pulls`, {
    method: 'PUT',
    ...asJson({ parentPulls }),
  });

/** Which column a program's own issues are born in, rather than the
    leftmost one. Its own route for the same reason ParentPulls has one:
    writing it is closed to an API key - see StatusesController.PutAgentFiles. */
export const setAgentFiles = (id: number, agentFiles: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/agent-files`, {
    method: 'PUT',
    ...asJson({ agentFiles }),
  });

/** Which column is where code gets written. Its own route for the same
    reason AgentFiles has one: writing it is closed to an API key - see
    StatusesController.PutImplementation. */
export const setImplementation = (id: number, isImplementation: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/implementation`, {
    method: 'PUT',
    ...asJson({ isImplementation }),
  });

/** Who may move work into this column: an owner or approver of the issue's
    project, never a key. Its own route for the reason the other four flag
    routes have one - see StatusesController.PutProtected. */
export const setProtected = (id: number, on: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/protected`, { method: 'PUT', ...asJson({ on }) });

/** Whether the runner merges an issue's pull request once it stands here,
    current and green, with no session. Requires Protected - see
    StatusesController.PutMergesPullRequest. */
export const setMergesPullRequest = (id: number, on: boolean) =>
  fetchJson<Status>(`/api/statuses/${id}/merges-pull-request`, { method: 'PUT', ...asJson({ on }) });

/** Replaces the runner tags a column requires; `[]` clears them. A person, not
    a key, writes it - see StatusesController.PutRunnerTags. */
export const setStatusRunnerTags = (id: number, request: StatusRunnerTagsWriteRequest) =>
  fetchJson<Status>(`/api/statuses/${id}/runner-tags`, { method: 'PUT', ...asJson(request) });

// ---- Issues ----

// ---- Playbooks ----
//
// Reading is all an API key may do here; the three writes are
// refused for one, which is why they exist only on this page and never in a
// script. See PlaybooksController.

export const getPlaybooks = () => fetchJson<Playbook[]>('/api/playbooks');
export const getPlaybookProposals = () => fetchJson<PlaybookProposal[]>('/api/playbook-proposals');
export const approveAllPlaybookProposals = (proposalIds: number[]) =>
  fetchJson<PlaybookProposalApproveResult>('/api/playbook-proposals/approve-all', { method: 'POST', ...asJson({ proposalIds }) });
export const rejectAllPlaybookProposals = (proposalIds: number[]) =>
  fetchJson<PlaybookProposalRejectResult>('/api/playbook-proposals/reject-all', { method: 'POST', ...asJson({ proposalIds }) });
export const createPlaybook = (request: PlaybookCreateRequest) =>
  fetchJson<Playbook>('/api/playbooks', { method: 'POST', body: JSON.stringify(request) });
export const patchPlaybook = (id: number, request: PlaybookPatchRequest) =>
  fetchJson<Playbook>(`/api/playbooks/${id}`, { method: 'PATCH', body: JSON.stringify(request) });
export const deletePlaybook = (id: number) =>
  fetchJson<void>(`/api/playbooks/${id}`, { method: 'DELETE' });

// ---- Local models ----
//
// Reading is open to a key, since a runner's own beat has to know the table;
// the two writes are a person's alone, like the playbook writes above. See
// LocalModelsController.

export const getLocalModels = () => fetchJson<LocalModelRow[]>('/api/local-models');
export const createLocalModel = (request: LocalModelCreateRequest) =>
  fetchJson<LocalModelRow>('/api/local-models', { method: 'POST', ...asJson(request) });
export const deleteLocalModel = (id: number) =>
  fetchJson<void>(`/api/local-models/${id}`, { method: 'DELETE' });

export const getPlaybookFiles = () => fetchJson<PlaybookFilesDto>('/api/playbook-files');

export const getDependencyFiles = () => fetchJson<DependencyFilesDto>('/api/dependency-files');
export const getChangelogFiles = () => fetchJson<ChangelogFilesDto>('/api/changelog-files');
export const getProjectFeeds = () => fetchJson<ProjectFeedStanding[]>('/api/projects/feeds');
export const getProjectScreenings = () => fetchJson<ProjectScreeningStanding[]>('/api/projects/screenings');

// ---- Runners ----
//
// Reading is open to a key, like the claim - a dispatcher that
// could not say it was alive would leave a page that could only ever be empty.
// The write is refused to one, for the reason the playbook writes are: an agent
// that could raise its own --max-spend could raise its own budget. See
// RunnersController.
//
// There is no heartbeat here. A browser is not a runner, and the only caller
// that could ever post one is the loop itself.

// Which read carries what. A list read (`getRunners`, `getAllRunners`) carries
// each runner's live sessions alone, because `ended=false` leaves out every ended
// one and a runner's whole past is most of the bytes. A runner's own read
// (`getRunnerByName`) carries every session it has had, and is how the Runners
// page learns the past of the one runner picked.

/** The live runners, each carrying its live sessions alone: `ended=false`
    leaves out every ended one, which the board and the issue page never draw.
    The Runners page lists every runner, so it reads `getAllRunners`. */
export const getRunners = () => fetchJson<Runner[]>('/api/runners?live=true&ended=false');
export const getRunnerFailures = (name: string) =>
  fetchJson<RunnerFailures>(`/api/runners/${seg(name)}/failures`);
export const patchRunner = (name: string, request: RunnerPatchRequest) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}`, { method: 'PATCH', ...asJson(request) });
export const putRunnerRefusedModels = (name: string, models: string[]) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}/refused-models`, { method: 'PUT', ...asJson({ models }) });
export const putRunnerConversations = (name: string, on: boolean) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}/conversations`, { method: 'PUT', ...asJson({ on }) });
export const deleteRunnerTakeover = (name: string) =>
  fetchJson<void>(`/api/runners/${seg(name)}/takeover`, { method: 'DELETE' });
export const orderRunner = (name: string, request: RunnerOrderRequest) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}/order`, { method: 'POST', ...asJson(request) });
export const withdrawOrder = (name: string) =>
  fetchJson<void>(`/api/runners/${seg(name)}/order`, { method: 'DELETE' });

// The runners page's own calls. Admin only, except the reads and the per-session
// writes a person owns - the controller decides, and a 403 is its answer.

/** Every runner, revoked and gone ones too: no `live` flag, unlike `getRunners`.
    Each carries its live sessions alone (`ended=false`); a runner's own `lastSeenAt`
    still covers every session it has had. The picked runner's past comes from
    `getRunnerByName`. */
export const getAllRunners = () => fetchJson<Runner[]>('/api/runners?ended=false');
/** One runner, whole: every session it has had, ended ones included. */
export const getRunnerByName = (name: string) => fetchJson<Runner>(`/api/runners/${seg(name)}`);
/** A name nobody has taken, answered as a bare string. */
export const suggestRunnerName = () => fetchJson<string>('/api/runners/suggest-name');
/** The response carries the secret, once. */
export const createRunner = (request: CreateRunnerRequest) =>
  fetchJson<RunnerMinted>('/api/runners', { method: 'POST', ...asJson(request) });
/** Replaces the runner's secret; the new one is in the response, once. */
export const rotateRunner = (name: string) =>
  fetchJson<RunnerMinted>(`/api/runners/${seg(name)}/rotate`, { method: 'POST' });
export const revokeRunner = (name: string) =>
  fetchJson<void>(`/api/runners/${seg(name)}/revoke`, { method: 'POST' });
/** Changes or clears whose tickets a runner's `--mine` reaches. */
export const setRunnerOwner = (name: string, personId: string | null) =>
  fetchJson<void>(`/api/runners/${seg(name)}/owner`, { method: 'PUT', ...asJson({ personId }) });
export const patchRunnerSession = (name: string, id: number, request: RunnerSessionPatchRequest) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}/sessions/${id}`, { method: 'PATCH', ...asJson(request) });
export const orderRunnerSession = (name: string, id: number, request: RunnerOrderRequest) =>
  fetchJson<Runner>(`/api/runners/${seg(name)}/sessions/${id}/order`, { method: 'POST', ...asJson(request) });
export const withdrawSessionOrder = (name: string, id: number) =>
  fetchJson<void>(`/api/runners/${seg(name)}/sessions/${id}/order`, { method: 'DELETE' });
/** Lifts a board pause, so the session's next heartbeat and next claim run as normal. */
export const liftBoardPause = (name: string, id: number) =>
  fetchJson<void>(`/api/runners/${seg(name)}/sessions/${id}/pause`, { method: 'DELETE' });
export const pauseAllSessions = (name: string) =>
  fetchJson<void>(`/api/runners/${seg(name)}/pause-all`, { method: 'POST' });
export const stopAllSessions = (name: string) =>
  fetchJson<void>(`/api/runners/${seg(name)}/stop-all`, { method: 'POST' });

export const getIssue = (key: string) => fetchJson<Issue>(`/api/issues/${seg(key)}?offsetMinutes=${readerOffset()}`);

export const getIssueQuestions = (key: string, open = true) =>
  fetchJson<Question[]>(`/api/issues/${seg(key)}/questions${open ? '' : '?open=false'}`);

/** How many cards one page of the issue list asks for. A page shorter than
    this is the last one. */
const ISSUE_PAGE_SIZE = 500;

/** Every issue a filter finds, as cards. An absent field is left off the query
    string entirely - an empty `parentKey` means "no parent" to the server, so
    sending one for a field nobody filled in would silently ask a different
    question. The server answers a page at a time, so this reads pages until one
    is short; a caller of this means every match. A Hatch older than the paging
    ignores `limit` and `offset` and answers everything each time, so a page that
    adds no card not seen already ends the read too. Cards are kept once by key,
    which also covers a row filed mid-read shifting an offset. */
export const searchIssues = async (filter: IssueSearch) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(filter)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, String(v));
    else params.set(name, String(value));
  }
  params.set('offsetMinutes', readerOffset());

  const seen = new Set<string>();
  const cards: IssueCard[] = [];
  for (let offset = 0; ; offset += ISSUE_PAGE_SIZE) {
    params.set('limit', String(ISSUE_PAGE_SIZE));
    params.set('offset', String(offset));
    const page = await fetchJson<IssueCard[]>(`/api/issues?${params.toString()}`);

    let added = 0;
    for (const card of page) {
      if (seen.has(card.key)) continue;
      seen.add(card.key);
      cards.push(card);
      added++;
    }

    if (page.length < ISSUE_PAGE_SIZE || added === 0) return cards;
  }
};

/**
 * The issues a typed number or key could mean, the first fifty. `projectIds` is
 * the tab's scope; none means every project. A `signal` lets a newer query
 * abandon this one.
 */
export const getGoTo = (query: string, projectIds: number[], signal?: AbortSignal) => {
  const params = new URLSearchParams({ q: query });
  for (const id of projectIds) params.append('projectId', String(id));
  return fetchJson<GoToAnswer>(`/api/go-to?${params.toString()}`, { signal });
};

/** The search page's data: `params` is already built, so the page and the
    test share one builder (lib/search.ts's `searchRequest`). */
export const getSearch = (params: URLSearchParams) =>
  fetchJson<SearchResult>(`/api/search?${params.toString()}`);

export const bulkEditIssues = (request: IssueBulkEditRequest) =>
  fetchJson<IssueBulkResult>('/api/issues/bulk', { method: 'POST', ...asJson(request) });
export const createIssue = (request: IssueCreateRequest) =>
  fetchJson<Issue>('/api/issues', { method: 'POST', ...asJson(request) });
export const patchIssue = (key: string, request: IssuePatchRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}`, { method: 'PATCH', ...asJson(request) });
/** The two things an issue overrides its playbooks with. Its own route because
    setting one is closed to an API key - see IssuePlaybookController. */
/** Everybody an issue could belong to, and who the caller is. One read, because
    the picker needs the first and **Assign to me** needs the second. */
export const getAssignees = () => fetchJson<AssigneeDirectory>('/api/assignees');

/** Give an issue to somebody, or - with both fields null - to nobody. Its own
    route rather than a field on the patch: writing one is closed to an API key,
    and that refusal is a property of the route. */
export const setAssignee = (key: string, request: AssigneeRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/assignee`, {
    method: 'PUT',
    body: JSON.stringify(request),
  });

/** *This one first, or further.* Its own route rather than a field on the
    patch, for the same reason the assignee has one: writing it is closed to
    an API key, because priority decides what the loop reaches for first and,
    at emergency, what it preempts - see IssueExpediteController.

    The level is sent by name rather than as a step, so two browsers looking
    at the same card cannot move it in conflicting directions and leave the
    answer depending on which request landed second. `from`, where given, is
    the level the caller believes the issue holds: the server refuses with a 409
    and changes nothing where it holds another. */
export const setPriority = (key: string, priority: PriorityOwn, from?: PriorityOwn) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/priority`, {
    method: 'PUT',
    ...asJson({ priority, from }),
  });

/** The day to look at a parked ticket again, a bare `yyyy-MM-dd`, or null to clear it. On `setPriority`'s shape:
    the day is sent, not toggled, and an empty `on` is what clears it - see IssueLookAgainController. */
export const setLookAgain = (key: string, on: string | null) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/look-again`, {
    method: 'PUT',
    ...asJson({ on: on ?? '' }),
  });

/** A story's own say over whether its tasks share its branch and one pull
    request: `on`, `off`, or `inherit` to follow the project's default. Open to
    an API key, unlike priority and express - it decides how a story is
    branched, not what the loop reaches for - see IssueOnePrController. */
export const setOnePr = (key: string, value: 'on' | 'off' | 'inherit') =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/one-pr`, {
    method: 'PUT',
    ...asJson({ value }),
  });

/** Its own route rather than a field on the patch, because the patch carries
    no field for it - see IssueReleaseNoteController. An empty string clears
    the note. */
export const setReleaseNote = (key: string, note: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/release-note`, {
    method: 'PUT',
    ...asJson({ note }),
  });

/** A ticket's note on its human work, replaced whole: all three parts empty clears it. Open to an API key, since it is
    information and not permission - see IssueHumanNoteController. */
export const setHumanNote = (key: string, note: HumanNote) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/human-note`, {
    method: 'PUT',
    ...asJson(note),
  });

/** The approve press given in advance. Its own route rather than a field on
    the patch, and for the same reason priority has one: writing it is closed
    to an API key, because pre-approval decides which gates the loop may pass
    unattended - see IssuePreApprovalController.

    The level is sent by name rather than as a step, for the same reason
    `setPriority` sends one. */
export const setPreApproval = (key: string, level: PreApprovalOwn) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/pre-approval`, {
    method: 'PUT',
    ...asJson({ level }),
  });

/** How far an issue leans on a local model. Its own route rather than a field
    on the patch, and for the same reason pre-approval has one: the level is
    walked live down the tree and is sent by name, and writing it is closed to
    an API key - see IssueLocalModelController. */
export const setLocalModel = (key: string, level: LocalModel) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/local-model`, {
    method: 'PUT',
    ...asJson({ level }),
  });

/** How far a session may change an issue's title. Its own route, as the local
    model's is, and open to any person who may edit the issue - see
    IssueTitleLevelController. */
export const setTitleLevel = (key: string, level: TitleLevel) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/title-level`, {
    method: 'PUT',
    ...asJson({ level }),
  });

/** How far a question is allowed to go on its recommendation - `hold`, `build`
    or `merge`. Its own route, and a person's alone: the level is the
    operator's say over how much runs ahead of an answer - see
    QuestionLevelController. A refusal comes back as a plain sentence. */
export const setQuestionLevel = (key: string, id: number, level: QuestionLevel) =>
  fetchJson<Question>(`/api/issues/${seg(key)}/questions/${id}/level`, {
    method: 'PUT',
    ...asJson({ level }),
  });

/** Stop a question's clock, so it never settles and waits for an answer. A
    person's alone; a refusal comes back as a plain sentence - see
    QuestionClockController. */
export const stopQuestionClock = (key: string, id: number) =>
  fetchJson<Question>(`/api/issues/${seg(key)}/questions/${id}/clock`, {
    method: 'PUT',
    ...asJson({ stopped: true }),
  });

/** **Leave it parked** on the card for a split a session made: a person has seen it.
    The question stays open and the pause stands. */
export const leaveSplitParked = (key: string) =>
  fetchJson<void>(`/api/issues/${seg(key)}/split/seen`, { method: 'POST' });

/** Overturn a look-back question: the person's own answer in place of the
    option the work went ahead on, and one task filed to bring the work in
    line. A refusal comes back as a plain sentence - see
    QuestionOverturnController. */
export const overturnQuestion = (key: string, id: number, answer: string) =>
  fetchJson<QuestionOverturn>(`/api/issues/${seg(key)}/questions/${id}/overturn`, {
    method: 'POST',
    ...asJson({ answer }),
  });

/** Promote a question's answer, or the sentence given instead, into a
    principle of the ambition above its issue. A refusal comes back as a
    plain sentence - see QuestionPromoteController. */
export const promoteQuestion = (key: string, id: number, principle: string) =>
  fetchJson<QuestionPromote>(`/api/issues/${seg(key)}/questions/${id}/promote`, {
    method: 'POST',
    ...asJson({ principle }),
  });

/** Who works an issue - `human`, `local`, `agent` or `inherit`. Its own route, closed
    to an API key the same way `setLocalModel`'s is - see
    IssueHumanWorkController. */
export const setHumanWork = (key: string, value: HumanWork) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/human-work`, {
    method: 'PUT',
    ...asJson({ value }),
  });

/** Marks an issue for a design session, or clears the mark. Person-only like
    `setHumanWork` - see IssueDesignController. */
export const setDesign = (key: string, on: boolean) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/design`, {
    method: 'PUT',
    ...asJson({ on }),
  });

/** Ticks an issue as the fix for its project's failing trunks, or lets go of
    it. Person-only like `setDesign` - see IssueTrunkFixController. */
export const setTrunkFix = (key: string, on: boolean) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/trunk-fix`, {
    method: 'PUT',
    ...asJson({ on }),
  });

export const setIssueRunnerTags = (key: string, request: IssueRunnerTagsWriteRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/runner-tags`, { method: 'PUT', ...asJson(request) });

export const setIssueDangerous = (key: string, request: DangerousRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/dangerous`, { method: 'PUT', ...asJson(request) });

export const setIssueNoCode = (key: string, request: NoCodeRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/no-code`, { method: 'PUT', ...asJson(request) });

export const omitRunner = (key: string, runner: string, request: OmitRunnerRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/omitted-runners/${seg(runner)}`, { method: 'PUT', ...asJson(request) });

export const liftRunnerOmission = (key: string, runner: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/omitted-runners/${seg(runner)}`, { method: 'DELETE' });

/** Mark a ticket stalled, with why - and, through the same panel, read back
    off. On `setPriority`'s shape: the state is sent, not toggled, and the
    route is its own rather than a field on the patch. Today only the runner
    and the board write this; nothing in the browser calls it yet. */
export const setStall = (key: string, why: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/stall`, {
    method: 'PUT',
    ...asJson({ why }),
  });

/** Hold a ticket for a person, or let it go - StallPanel's two buttons. On
    `setPriority`'s shape, matching HoldRequest(bool Held). */
export const setHold = (key: string, held: boolean) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/hold`, {
    method: 'PUT',
    ...asJson({ held }),
  });

/** Take a ticket back off a runner - the operator's clobber, with no token in
    it, which is why the server refuses it from an API key: a key may release
    only the lease it holds. Answers nothing (204), so the page re-reads rather
    than repainting from a response.

    There is deliberately no take and no heartbeat beside it. A person does not
    hold a lease; the only claim verb a browser gets is this one. */
export const clearClaim = (key: string) =>
  fetchJson<void>(`/api/issues/${seg(key)}/claim`, { method: 'DELETE' });

export const patchIssuePlaybook = (key: string, request: IssuePlaybookRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/playbook`, { method: 'PATCH', ...asJson(request) });
/** Sets, changes or clears an issue's planning and coding picks. */
export const patchIssuePicks = (key: string, request: IssuePicksRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/picks`, { method: 'PATCH', ...asJson(request) });
/** How many of an epic's stories may run at once. Its own route for
    IssuePlaybookController's reason: writing it is closed to an API key,
    because a key that could raise its own epic's ceiling could pull more of
    its own stories into progress at once - see IssueWipLimitController. */
export const setWipLimit = (key: string, limit: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/wip`, { method: 'PATCH', ...asJson({ limit }) });
/** What an issue waits on. Both verbs answer with the whole issue, so the page
    repaints from one response instead of composing the new state itself, and
    there is no GET: the two lists ride the issue. */
export const addDependency = (key: string, request: IssueDependencyRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/dependencies`, { method: 'POST', ...asJson(request) });
export const removeDependency = (key: string, dependsOnKey: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/dependencies/${seg(dependsOnKey)}`, { method: 'DELETE' });
export const deleteIssue = (key: string) =>
  fetchJson<void>(`/api/issues/${seg(key)}`, { method: 'DELETE' });
export const moveIssue = (key: string, request: IssueMoveRequest) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/move`, { method: 'POST', ...asJson(request) });
/** Shelve an issue and the work under it into a deferred column, and post a dream from it. */
/** How a ticket would be split at its blocker. Writes nothing. Each name is a
    repeated parameter, as the server reads them. */
export const getSplitPlan = (key: string, { blocked, stays }: SplitPlanParams) => {
  const params = new URLSearchParams();
  for (const k of blocked) params.append('blocked', k);
  for (const k of stays) params.append('stays', k);
  const query = params.toString();
  return fetchJson<SplitPlan>(`/api/issues/${seg(key)}/split${query ? `?${query}` : ''}`);
};
/** Mark the ticket to be split by a session, at an open question on it or at typed words. */
export const putSplitRequest = (key: string, request: { questionId: number } | { words: string }) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/split-request`, { method: 'PUT', ...asJson(request) });

/** Take the mark back. */
export const deleteSplitRequest = (key: string) =>
  fetchJson<Issue>(`/api/issues/${seg(key)}/split-request`, { method: 'DELETE' });

/** Makes the split the plan described. A `409` is a plan gone stale or refused. */
export const postSplit = (key: string, request: SplitRequest) =>
  fetchJson<SplitResult>(`/api/issues/${seg(key)}/split`, { method: 'POST', ...asJson(request) });

export const remandIssue = (key: string, request: DreamRemandRequest) =>
  fetchJson<DreamRemandResult>(`/api/issues/${seg(key)}/remand`, { method: 'POST', ...asJson(request) });

// ---- Progress ----

/** What one subtree adds up to, and what each of its direct children adds up
    to. Server-side arithmetic on purpose: a meter re-derived here would
    disagree with the CLI the first time a column was added. See Rollup.cs. */
export const getIssuePlan = (key: string) => fetchJson<IssueRollup>(`/api/plan/${seg(key)}`);

/** Every epic in the tracker and what it adds up to, plus what hangs under no
    epic at all. Its own read rather than a corner of the board: the board is
    refetched after every drag, and a rollup bolted onto it would be recomputed
    on every drop for a screen nobody is looking at. */
export const getPlan = (projectId?: number | number[]) => {
  const params = new URLSearchParams();
  for (const id of ([] as number[]).concat(projectId ?? [])) params.append('projectId', String(id));
  const qs = params.toString();
  return fetchJson<Plan>(`/api/plan${qs ? `?${qs}` : ''}`);
};

/** Every question waiting on a person, as a tree of the issues that enclose
    them. `projectId`, given, narrows to those projects - repeated per id, and
    left off when none, as `getPlan`'s is. */
export const getBallot = (projectId?: number | number[]) => {
  const params = new URLSearchParams();
  for (const id of ([] as number[]).concat(projectId ?? [])) params.append('projectId', String(id));
  const qs = params.toString();
  return fetchJson<Ballot>(`/api/ballot${qs ? `?${qs}` : ''}`);
};

/** Every ambition across projects, each with its capabilities counted four
    ways and the epics open under it. `projectId`, given, narrows to those
    projects - repeated per id, and left off when none, as `getBallot`'s is. */
/** Where each area stands on the readiness scale. The server takes one project or none: with none it reads every
    project in the caller's scope, so a page narrowed to several reads unscoped and keeps the ones it wants. `since`
    left out, the server reads what stood at the person's last visit, or seven days back where there is none. */
export const getReadiness = (projectId?: number, since?: string) => {
  const params = new URLSearchParams();
  if (projectId !== undefined) params.set('projectId', String(projectId));
  if (since !== undefined) params.set('since', since);
  const qs = params.toString();
  return fetchJson<ReadinessRead>(`/api/readiness${qs ? `?${qs}` : ''}`);
};

/** One page of the areas as rows: every project in scope, or the one named. `query` narrows and orders them, as
    lib/steerView writes it; empty is every area in the chart's order. */
export const getReadinessAreas = (projectId: number | undefined, offset: number, limit: number, query = '') => {
  const params = new URLSearchParams({ offset: String(offset), limit: String(limit) });
  if (projectId !== undefined) params.set('projectId', String(projectId));
  return fetchJson<ReadinessAreaList>(`/api/readiness/areas?${params}${query ? `&${query}` : ''}`);
};

/** Everything one area's page draws. A 404 for an area that is not there or that the caller cannot see. */
export const getAreaPage = (id: number) => fetchJson<ReadinessAreaPage>(`/api/readiness/areas/${id}`);

/** Every value posted on an area, oldest day first and then by name. */
export const getAreaNumbers = (areaId: number) => fetchJson<AreaNumber[]>(`/api/areas/${areaId}/numbers`);

/** A person's own saved views of the Steer list; a key is refused. Each write answers the fresh list. */
export const getReadinessViews = () => fetchJson<SavedReadinessViews>('/api/me/readiness-views');
export const addReadinessView = (name: string, query: string) =>
  fetchJson<SavedReadinessViews>('/api/me/readiness-views', { method: 'POST', ...asJson({ name, query }) });
export const renameReadinessView = (id: string, name: string) =>
  fetchJson<SavedReadinessViews>(`/api/me/readiness-views/${seg(id)}`, { method: 'PATCH', ...asJson({ name }) });
export const removeReadinessView = (id: string) =>
  fetchJson<SavedReadinessViews>(`/api/me/readiness-views/${seg(id)}`, { method: 'DELETE' });
/** Chooses the view the list opens with, `saved:<id>` or `built:<slug>`; null for none. */
export const putReadinessViewOpens = (open: string | null) =>
  fetchJson<SavedReadinessViews>('/api/me/readiness-views/opens', { method: 'PUT', ...asJson({ open }) });

/** What has happened to one area or the capabilities in it, newest first, unpaged. */
export const getAreaEvents = (areaId: number) => fetchJson<ProjectEvent[]>(`/api/areas/${areaId}/events`);

/** Adds an area to a project, last among its siblings. A person's call: the routes refuse a program. */
export const addArea = (projectId: number, request: AreaCreateRequest) =>
  fetchJson<Area>(`/api/projects/${projectId}/areas`, { method: 'POST', ...asJson(request) });
/** Renames an area, changes its summary, or moves it with `parentId`: another area's id, or an explicit null for the
    top level. */
export const editArea = (id: number, request: AreaPatchRequest) =>
  fetchJson<Area>(`/api/areas/${id}`, { method: 'PATCH', ...asJson(request) });
/** Puts the areas under one parent in the order given - every one, once. */
export const orderAreas = (projectId: number, request: AreaOrderRequest) =>
  fetchJson<Area[]>(`/api/projects/${projectId}/areas/order`, { method: 'PUT', ...asJson(request) });
/** Removes an area that holds no capability and has none under it; the server refuses otherwise, in words. */
export const removeArea = (id: number) => fetchJson<void>(`/api/areas/${id}`, { method: 'DELETE' });
/** Asks for the next levels of these areas, all of one project: an answer for each, in the order sent. A person's
    call, refused whole for a key and for a project with no shaping playbook row, in words. */
export const postAreaShape = (projectId: number, areaIds: number[]) =>
  fetchJson<AreaShapeOutcome[]>(`/api/projects/${projectId}/areas/shape`, { method: 'POST', ...asJson({ areaIds }) });
/** A project's areas in order, each top-level area followed by those under it. */
export const getProjectAreas = (projectId: number) => fetchJson<Area[]>(`/api/projects/${projectId}/areas`);
/** Sets, raises or clears the goal of many areas in one call (at most 500): one level and one day for all, `level` null
    to clear. An area that refuses is named in `failures` with its sentence and the rest are written. A person's call. */
export const putAreaGoals = (request: AreaGoalsRequest) =>
  fetchJson<AreaGoalsResult>('/api/areas/goals', { method: 'PUT', ...asJson(request) });
/** Withdraws an area's waiting ask. The server refuses one whose ticket is already filed, naming the ticket. */
export const deleteAreaShape = (areaId: number) => fetchJson<void>(`/api/areas/${areaId}/shape`, { method: 'DELETE' });
/** Sets or changes an area's goal: a level above its own, and a day or null. Answers the area. */
export const setAreaGoal = (id: number, request: AreaGoalRequest) =>
  fetchJson<Area>(`/api/areas/${id}/goal`, { method: 'PUT', ...asJson(request) });
/** Clears an area's goal. History keeps it. */
export const clearAreaGoal = (id: number) => fetchJson<void>(`/api/areas/${id}/goal`, { method: 'DELETE' });
/** Files an ambition for the uncovered part of an area's goal gap. The server refuses a key and an empty gap, in words. */
export const slotAreaGoal = (id: number) => fetchJson<AreaSlot>(`/api/areas/${id}/goal/slot`, { method: 'POST' });
/** Sets an area's note (1 to 300 characters, trimmed by the server) and stamps who and when. Every save restamps. */
export const setAreaNote = (id: number, text: string) =>
  fetchJson<Area>(`/api/areas/${id}/note`, { method: 'PUT', ...asJson({ text }) });
/** Clears an area's note. An area with none answers the same. */
export const clearAreaNote = (id: number) => fetchJson<void>(`/api/areas/${id}/note`, { method: 'DELETE' });

export const getAmbitions = (projectId?: number | number[]) => {
  const params = new URLSearchParams();
  for (const id of ([] as number[]).concat(projectId ?? [])) params.append('projectId', String(id));
  const qs = params.toString();
  return fetchJson<AmbitionRow[]>(`/api/ambitions${qs ? `?${qs}` : ''}`);
};

/** The progress report for those ambitions: each one the report counts, and
    the totals over them. `from` is an instant, or `start` for each ambition
    since it started; `to` is an instant for a period that ended, and left out for
    the server to read at now. The reader's offset is always sent, so the days
    it names are theirs. */
export const getAmbitionReport = (projectId: number | number[] | undefined, from: string, to: string | null = null) => {
  const params = new URLSearchParams();
  for (const id of ([] as number[]).concat(projectId ?? [])) params.append('projectId', String(id));
  params.set('from', from);
  if (to !== null) params.set('to', to);
  params.set('offsetMinutes', String(-new Date().getTimezoneOffset()));
  return fetchJson<AmbitionReport>(`/api/ambitions/report?${params.toString()}`);
};

/** What changed under those ambitions since an instant. `projectId` narrows as
    `getAmbitions`'s does. `since` left out, the server reads from the person's
    last visit, or seven days back where there is none. */
export const getAmbitionChanges = (projectId?: number | number[], since?: string) => {
  const params = new URLSearchParams();
  for (const id of ([] as number[]).concat(projectId ?? [])) params.append('projectId', String(id));
  if (since !== undefined) params.set('since', since);
  const qs = params.toString();
  return fetchJson<AmbitionChanges>(`/api/ambitions/changes${qs ? `?${qs}` : ''}`);
};

/** One ambition's own row - its stage, its capability bar and its limit - the
    same one its line on the Ambitions page shows, or null for a key that
    does not parse, names no ambition, or names an issue that is not one. */
export const getAmbitionRow = async (key: string): Promise<AmbitionRow | null> => {
  const rows = await fetchJson<AmbitionRow[]>(`/api/ambitions?key=${encodeURIComponent(key)}`);
  return rows[0] ?? null;
};

/** One ambition's progress: how far along it is and when it is likely done,
    over the two weeks up to now. `from` and `to` are left out for the server to
    read its own default; the reader's offset is always sent, so the days it
    names are theirs. Null for a key that names no ambition. */
export const getAmbitionProgress = async (key: string): Promise<AmbitionProgress | null> => {
  const params = new URLSearchParams({ key, offsetMinutes: String(-new Date().getTimezoneOffset()) });
  const rows = await fetchJson<AmbitionProgress[]>(`/api/ambitions/progress?${params.toString()}`);
  return rows[0] ?? null;
};

// ---- Work ----

/**
 * What an agent would pick up under this issue, and how it would be dispatched
 * - or null when nothing beneath it is an agent's to move.
 *
 * The rule for "next" is the server's and is not re-derived here: right to
 * left, top of the column down, folding past a ready date, an open question or
 * a terminal column. `ancestorKey` narrows the candidates to one subtree and
 * changes nothing else. See WorkController.
 *
 * A 204 arrives as an empty body, which `fetchJson` gives back as undefined;
 * it is normalised to null so a caller has one absent value rather than two.
 * It is not a failure - "nothing to do" is an answer.
 */
export const getNextWorkUnder = (ancestorKey: string) =>
  fetchJson<Work | undefined>(
    `/api/work/next?ancestorKey=${encodeURIComponent(ancestorKey)}&offsetMinutes=${-new Date().getTimezoneOffset()}`,
  ).then((work) => work ?? null);

/**
 * Every issue a pass would look at, in the order it looks, each with the
 * sentence saying why it cannot be advanced - or nothing, where it can. See
 * WorkController.GetQueue.
 *
 * No `ancestorKey`, `remote`, `standing` or `clones`: a browser holds no
 * checkouts and must not claim to, and nothing here narrows the scan to a
 * subtree yet. `asRunner`, given, answers off that runner's own declared row
 * instead of this undeclared read - see WorkController.GetQueue's own doc
 * comment for the four it still refuses alongside it.
 *
 * `takers`, given, adds to each clear row the live runners that could take its
 * step (`takers`) and, where fewer than two can, why each of the rest cannot
 * (`untaken`). It costs the server one scan per live runner; both callers ask
 * for it.
 *
 * `descriptions`, given `false`, leaves every entry's issue description and
 * Specification empty. Neither caller reads either off a queue entry, so
 * both pass `false`; the route's own default is `true`, for a caller - the
 * runner loop's own poll, `hatch queue` - that does.
 */
export const getQueue = (asRunner: string | null = null, takers = false, descriptions = true) => {
  const params = new URLSearchParams({ offsetMinutes: String(-new Date().getTimezoneOffset()) });
  if (asRunner !== null) params.set('asRunner', asRunner);
  if (takers) params.set('takers', 'true');
  if (!descriptions) params.set('descriptions', 'false');
  return fetchJson<QueueEntry[]>(`/api/work/queue?${params.toString()}`);
};

/** Every project's merge train, as the board reads it - `GET /api/trains`. */
export const getTrains = () => fetchJson<TrainsRead>('/api/trains');

/** Restarts a project's train. Merges, approves and moves nothing. A refusal carries the board's own sentence. */
export const restartTrain = (project: string) =>
  fetchJson<TrainRestart>(`/api/trains/${seg(project)}/restart`, { method: 'POST' });
/** Sets a runner aside from a project's train; answers with the project's entry. */
export const setRunnerAside = (project: string, runner: string) =>
  fetchJson<Train>(`/api/trains/${seg(project)}/aside/${seg(runner)}`, { method: 'PUT' });
/** Puts a runner set aside back. */
export const putRunnerBack = (project: string, runner: string) =>
  fetchJson<Train>(`/api/trains/${seg(project)}/aside/${seg(runner)}`, { method: 'DELETE' });
/** Chooses the runner that drives a project's train. */
export const chooseDriver = (project: string, runner: string) =>
  fetchJson<Train>(`/api/trains/${seg(project)}/driver`, { method: 'PUT', ...asJson({ runner }) });
/** Clears the chosen driver. */
export const clearDriver = (project: string) =>
  fetchJson<Train>(`/api/trains/${seg(project)}/driver`, { method: 'DELETE' });

// ---- Comments and events ----

export const getComments = (key: string) => fetchJson<Comment[]>(`/api/issues/${seg(key)}/comments`);
export const addComment = (key: string, request: CommentCreateRequest) =>
  fetchJson<Comment>(`/api/issues/${seg(key)}/comments`, { method: 'POST', ...asJson(request) });
/** The trail, newest first. With no `options` this sends no query at all - the
    server's own default is the newest page. `kind` is repeated for each value;
    `full` sends `text=full`, asking for an edit's texts whole. */
export const getEvents = (key: string, options?: { limit?: number; before?: number; kind?: string[]; full?: boolean }) => {
  const params = new URLSearchParams();
  if (options?.limit !== undefined) params.set('limit', String(options.limit));
  if (options?.before !== undefined) params.set('before', String(options.before));
  for (const k of options?.kind ?? []) params.append('kind', k);
  if (options?.full) params.set('text', 'full');
  const qs = params.toString();
  return fetchJson<IssueEvent[]>(`/api/issues/${seg(key)}/events${qs === '' ? '' : `?${qs}`}`);
};

// ---- Dreams ----

/** A page of dreams: `params` is already built, so the page and the test
    share one builder (lib/dreams.ts's `dreamsRequest`). */
export const getDreams = (params: URLSearchParams) =>
  fetchJson<DreamsPage>(`/api/dreams?${params.toString()}`);
export const addDream = (request: DreamCreateRequest) =>
  fetchJson<Dream>('/api/dreams', { method: 'POST', ...asJson(request) });
export const patchDream = (id: number, request: DreamPatchRequest) =>
  fetchJson<Dream>(`/api/dreams/${id}`, { method: 'PATCH', ...asJson(request) });
export const deleteDream = (id: number) =>
  fetchJson<void>(`/api/dreams/${id}`, { method: 'DELETE' });
export const getIssueDreams = (key: string) => fetchJson<Dream[]>(`/api/issues/${seg(key)}/dreams`);

// ---- Pitches ----

/**
 * A page of pitches: `params` carries projectId, state, sourceKind, source, limit, offset,
 * `order` (a PitchOrder) and `unjudged` (true drops what the caller has given a verdict on).
 */
export const getPitches = (params: URLSearchParams) =>
  fetchJson<PitchesPage>(`/api/pitches?${params.toString()}`);
/** The pitches counted by source: `params` carries projectId and state. */
export const getPitchSources = (params: URLSearchParams) =>
  fetchJson<PitchSources>(`/api/pitches/sources?${params.toString()}`);
/** One pitch, with its verdicts newest first and whether the caller may make the call. */
export const getPitch = (id: number) => fetchJson<Pitch>(`/api/pitches/${id}`);
/** Files a pitch, waiting. A `brainstormKey` names the brainstorm it came from. */
export const addPitch = (request: PitchCreateRequest) =>
  fetchJson<Pitch>('/api/pitches', { method: 'POST', ...asJson(request) });
/** Gives a verdict on a pitch and answers with it as it now stands. An approver's yes files its epic. */
export const addPitchVerdict = (id: number, request: PitchVerdictRequest) =>
  fetchJson<Pitch>(`/api/pitches/${id}/verdicts`, { method: 'POST', ...asJson(request) });

/** Many verdicts in one call (at most 100). All or nothing: a refusal anywhere writes none. A person's call. */
export const postPitchVerdictBatch = (verdicts: PitchVerdictBatchItem[]) =>
  fetchJson<PitchVerdictBatchResult>('/api/pitches/verdicts/batch', { method: 'POST', ...asJson({ verdicts }) });

// ---- Lists ----

/** The caller's lists, for Pull in's choice of where a todo lands. */
export const getLists = () => fetchJson<List[]>('/api/lists');
/** Makes a todo in the named list, filed from a board issue. */
export const addTodo = (listKey: string, request: PullInRequest) =>
  fetchJson<Issue>(`/api/lists/${seg(listKey)}/todos`, { method: 'POST', ...asJson(request) });
/** An ambition's capabilities, each with its state, its newest verdict and the
    epics serving it. 400 off an ambition - see IssueCapabilitiesController. */
export const getIssueCapabilities = (key: string) => fetchJson<Capability[]>(`/api/issues/${seg(key)}/capabilities`);
/** The capabilities of a project that no ambition drives, each with its state.
    Takes a person's session - see ProjectCapabilitiesController. */
export const getLooseCapabilities = (projectId: number) =>
  fetchJson<LooseCapability[]>(`/api/projects/${projectId}/capabilities?loose=true`);
/** Adds a capability, last unless the server is given a position. A
    refusal past the implementation column is a key's alone - see
    IssueCapabilitiesController. */
export const addCapability = (key: string, request: CapabilityCreateRequest) =>
  fetchJson<Capability>(`/api/issues/${seg(key)}/capabilities`, { method: 'POST', ...asJson(request) });
/** Edits a capability's statement, its how-to-tell line, or both. */
export const editCapability = (key: string, id: number, request: CapabilityPatchRequest) =>
  fetchJson<Capability>(`/api/issues/${seg(key)}/capabilities/${id}`, { method: 'PATCH', ...asJson(request) });
/** Puts the capabilities in the order given - every one, once. */
export const moveCapabilities = (key: string, ids: number[]) =>
  fetchJson<Capability[]>(`/api/issues/${seg(key)}/capabilities/order`, { method: 'PUT', ...asJson({ ids }) });
export const removeCapability = (key: string, id: number) =>
  fetchJson<void>(`/api/issues/${seg(key)}/capabilities/${id}`, { method: 'DELETE' });
/** Every capability of a project, an ambition's or not, in an area or not. */
export const getProjectCapabilities = (projectId: number) =>
  fetchJson<Capability[]>(`/api/projects/${projectId}/capabilities`);
/** Adds a capability no ambition drives, placed in an area where the request names one. */
export const addProjectCapability = (projectId: number, request: CapabilityCreateRequest) =>
  fetchJson<LooseCapability>(`/api/projects/${projectId}/capabilities`, { method: 'POST', ...asJson(request) });
/** Edits or places a capability by its id, whether or not an ambition drives it. */
export const editCapabilityById = (id: number, request: CapabilityPatchRequest) =>
  fetchJson<Capability>(`/api/capabilities/${id}`, { method: 'PATCH', ...asJson(request) });
export const removeCapabilityById = (id: number) => fetchJson<void>(`/api/capabilities/${id}`, { method: 'DELETE' });
/** What an issue serves, with each capability's ambition. Empty for any type
    that serves nothing - see IssueServesController. */
export const getIssueServes = (key: string) => fetchJson<ServedCapability[]>(`/api/issues/${seg(key)}/serves`);
/** Replaces the set of capabilities an epic serves with exactly these, and
    answers the set as saved. A person's call - see IssueServesController. */
export const putIssueServes = (key: string, capabilityIds: number[]) =>
  fetchJson<ServedCapability[]>(`/api/issues/${seg(key)}/serves`, { method: 'PUT', ...asJson({ capabilityIds }) });
/** An ambition's passes, newest first, each with the verdicts it recorded and
    the comments said while it ran. 400 off an ambition - see
    IssuePassesController. */
export const getIssuePasses = (key: string) => fetchJson<AmbitionPass[]>(`/api/issues/${seg(key)}/passes`);
/** What an ambition may cost and what it has cost. 400 off an ambition - see
    IssueBudgetController. */
export const getIssueBudget = (key: string) => fetchJson<IssueBudget>(`/api/issues/${seg(key)}/budget`);
/** An ambition's changes, newest first, each with what it did and the
    outcomes recorded so far. 400 off an ambition - see
    IssueChangesController. */
export const getIssueChanges = (key: string) => fetchJson<AmbitionChange[]>(`/api/issues/${seg(key)}/changes`);
/** A person's decision - shelve or keep running - on one recorded outcome.
    The route refuses a key. */
export const decideChangeOutcome = (key: string, outcomeId: number, request: ChangeDecisionRequest) =>
  fetchJson<ChangeOutcome>(`/api/issues/${seg(key)}/changes/outcomes/${outcomeId}/decision`, {
    method: 'POST',
    ...asJson(request),
  });
/** Sets, changes or clears an ambition's budget: a blank amount clears it. A
    person's call - the route refuses a key. */
export const setIssueBudget = (key: string, amount: string) =>
  fetchJson<IssueBudget>(`/api/issues/${seg(key)}/budget`, { method: 'PATCH', ...asJson({ amount }) });
export const putIssueDreams = (key: string, dreamIds: number[]) =>
  fetchJson<Dream[]>(`/api/issues/${seg(key)}/dreams`, { method: 'PUT', ...asJson({ dreamIds }) });
/** Files the epic a weave press asks for - see DreamWeaveController.PostWeave. */
export const weaveDreams = (request: DreamWeaveRequest) =>
  fetchJson<Issue>('/api/dreams/weave', { method: 'POST', ...asJson(request) });

/** Files the draft ambition a shaping press asks for - see
    DreamShapeController.PostShape. A person's press: the route refuses a key. */
export const shapeAmbition = (request: DreamShapeRequest) =>
  fetchJson<Issue>('/api/dreams/shape', { method: 'POST', ...asJson(request) });

/** The trail across every issue, newest first, a page at a time. `limit` is
    left at the server's own default when absent. */
export const getActivity = ({
  limit,
  offset,
  projectId,
}: {
  limit?: number;
  offset?: number;
  projectId?: number[] | null;
}) => {
  const params = new URLSearchParams();
  if (limit !== undefined) params.set('limit', String(limit));
  if (offset !== undefined) params.set('offset', String(offset));
  for (const id of projectId ?? []) params.append('projectId', String(id));
  const query = params.toString();
  return fetchJson<ActivityPage>(`/api/activity${query ? `?${query}` : ''}`);
};

// ---- The importer ----

/** What these files would become, without writing anything. Multipart because
    it is several files at once; the browser sets the boundary, so this is the
    one request here that does not name its own content type. */
export const previewImport = (files: File[]) => {
  const form = new FormData();
  for (const file of files) form.append('files', file, file.name);
  return fetchJson<ParsedEpic[]>('/api/import/preview', { method: 'POST', body: form });
};

/** The same look for a plan that was pasted rather than uploaded. Plain JSON:
    there is no file, so there is no multipart envelope to build. Comes back as
    one epic, which the page wraps in the array the upload path returns so that
    both roads meet at the same preview and the same import. */
export const previewText = (request: PastedPlan) =>
  fetchJson<ParsedEpic>('/api/import/preview-text', { method: 'POST', ...asJson(request) });

export const runImport = (request: ImportRequest) =>
  fetchJson<ImportResult>('/api/import', { method: 'POST', ...asJson(request) });

// ---- The battery ----

/**
 * My own Claude headroom, off whatever my own runners last reported on their
 * heartbeat.
 *
 * A 204 arrives as an empty body, which `fetchJson` gives back as undefined,
 * and it is normalised to null the way `getNextWorkUnder` normalises its own.
 * It is the answer this endpoint gives on a fresh install, and to anybody who
 * has never run a runner - and it is not a failure: it means there is no
 * battery here, and the component draws nothing at all.
 */
export const getUtilization = () =>
  fetchJson<Utilization | undefined>('/api/utilization').then((reading) => reading ?? null);

// ---- Conversations ----

/** The caller's own conversations, newest first, without their transcripts. */
export const getConversations = () => fetchJson<Conversation[]>('/api/conversations');

/** One conversation with every line of it. Anybody else's reads as a 404. */
export const getConversation = (id: string, signal?: AbortSignal) =>
  fetchJson<Conversation>(`/api/conversations/${seg(id)}`, { signal });

/** The lines after `after`. With `wait`, in seconds, the request is held until
    one arrives, and answers an empty list where none does. */
export const getConversationEvents = (id: string, after: number, wait: number, signal?: AbortSignal) =>
  fetchJson<ConversationEvent[]>(`/api/conversations/${seg(id)}/events?after=${after}&wait=${wait}`, { signal });

/** What the conversation's turns did to the board, oldest first. */
export const getConversationReceipts = (id: string, signal?: AbortSignal) =>
  fetchJson<ConversationReceipt[]>(`/api/conversations/${seg(id)}/receipts`, { signal });

/** The runners the caller can talk to, idle ones first. */
export const getConversationRunners = () => fetchJson<ConversationRunner[]>('/api/conversations/runners');

export const startConversation = (runner: string) =>
  fetchJson<{ id: string }>('/api/conversations', { method: 'POST', ...asJson({ runner }) });

/** `subject` is the issue key in view: the runner is told it on a conversation's first message only. */
export const sendConversationMessage = (id: string, text: string, subject?: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}/messages`, {
    method: 'POST',
    ...asJson(subject ? { text, subject } : { text }),
  });

export const stopConversation = (id: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}/stop`, { method: 'POST' });

/** Asks for the machine the conversation runs on: after the ticket its loop holds, or now. */
export const takeOverConversation = (id: string, when: 'after' | 'now') =>
  fetchJson<void>(`/api/conversations/${seg(id)}/takeover`, { method: 'POST', ...asJson({ when }) });

/** Gives the machine back, or withdraws an ask that is still waiting. */
export const giveBackConversation = (id: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}/takeover`, { method: 'DELETE' });

export const renameConversation = (id: string, title: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}`, { method: 'PATCH', ...asJson({ title }) });

export const deleteConversation = (id: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}`, { method: 'DELETE' });

export const markConversationSeen = (id: string) =>
  fetchJson<void>(`/api/conversations/${seg(id)}/seen`, { method: 'POST' });

/** How many of the caller's conversations have a reply they have not seen, and which runners are held. */
export const getUnseenCount = () => fetchJson<{ count: number; holding?: string[] }>('/api/conversations/unseen');

// ---- What is waiting on a person ----

/**
 * Whether the loop is waiting on a person, and on what.
 *
 * One request for both halves rather than a board read and a questions read.
 * Two polls can be a poll interval apart, and the disagreement shows up as a
 * lit control whose panel is empty - the one failure a widget like this does
 * not recover from, because after it happens twice nobody reads it again.
 */
export const getAttention = () => fetchJson<Attention>('/api/attention');

/** Files the bug a failing trunk row's *File a bug* button asks for, or answers
    the one already filed - see TrunkBuildBugController. Person-only: a key is
    refused `403`, because the bug it files is expedited. */
export const fileTrunkBuildBug = (id: number, request?: TrunkBuildBugRequest) =>
  fetchJson<Issue>(`/api/trunk-builds/${id}/bug`, { method: 'POST', ...(request ? asJson(request) : {}) });

/** The goose's runs, newest first, without the per-check detail. A caller
    whose scope is narrower is answered an empty list - a run holds what was
    seen across every project. */
export const getGooseRuns = () => fetchJson<GooseRun[]>('/api/goose/runs');

/** One run, with what each check looked at and concluded. */
export const getGooseRun = (id: number) => fetchJson<GooseRunDetail>(`/api/goose/runs/${id}`);

/** Every finding the caller's projects have: open ones first, then closed ones, newest first. */
export const getGooseFindings = () => fetchJson<GooseFinding[]>('/api/goose/findings');

/** What the board did by itself - pauses it set on runners, questions it asked
    about tickets - newest first, scoped to the caller by the server. */
export const getGooseActions = () => fetchJson<GooseAction[]>('/api/goose/actions');

// ---- The Chief of Staiff ----

/** The board's part: how it is set, and the board's judgement of it. A caller
    whose scope is narrower is answered `404`, so the page does not ask. */
export const getStaiff = () => fetchJson<Part>('/api/parts/board');

/** Passes newest first, without their texts. */
export const getStaiffPasses = () => fetchJson<PartPassRow[]>('/api/parts/board/passes');

/** One pass with the texts it was given, said and did. */
export const getStaiffPass = (id: number) => fetchJson<PartPassDetail>(`/api/parts/passes/${id}`);

/** The runs of looks that made no pass, newest first. */
export const getStaiffLooks = () => fetchJson<PartLook[]>('/api/parts/board/looks');

/** The threads the part is watching, soonest to look first. */
export const getStaiffThreads = () => fetchJson<PartThread[]>('/api/parts/board/threads');

/** A person's correction to a thread. Answers the thread as it now stands. */
export const patchStaiffThread = (id: number, request: PartThreadPatchRequest) =>
  fetchJson<PartThread>(`/api/parts/board/threads/${id}`, { method: 'PATCH', ...asJson(request) });

/** Deletes a thread, open or closed. */
export const deleteStaiffThread = (id: number) => fetchJson<void>(`/api/parts/board/threads/${id}`, { method: 'DELETE' });

/** Asks the part for a look now. A `409` carries the sentence saying why it will not. */
export const askStaiffToLook = () => fetchJson<void>('/api/parts/board/look', { method: 'POST' });

/** Replaces the part's settings (admin only), and makes the row the first time. */
export const putStaiff = (request: PartWriteRequest) =>
  fetchJson<Part>('/api/parts/board', { method: 'PUT', ...asJson(request) });

/** Each kind of action with its level and its last 30 days. */
export const getStaiffActions = () => fetchJson<PartAction[]>('/api/parts/board/actions');

/** Sets a kind's level (admin only). A refusal carries the sentence saying why. Answers the kind as it now stands. */
export const putStaiffLevel = (kind: string, level: string) =>
  fetchJson<PartAction>(`/api/parts/board/actions/${seg(kind)}/level`, { method: 'PUT', ...asJson({ level }) });

/** The part's proposals: the open ones, or with `done-alone` what it did by itself in the last 30 days. */
export const getStaiffProposals = (state?: 'done-alone') =>
  fetchJson<PartProposal[]>(`/api/parts/proposals${state ? `?state=${state}` : ''}`);

/** A person's answer, `do` or `no`. A `403` or `409` has a `PartProposalPress` as its error's body. */
export const pressStaiffProposal = (id: number, choice: 'do' | 'no') =>
  fetchJson<PartProposalPress>(`/api/parts/proposals/${id}/press`, { method: 'POST', ...asJson({ choice }) });

/** Puts back what the part did by itself. Refused as a press is. */
export const undoStaiffProposal = (id: number) =>
  fetchJson<PartProposalPress>(`/api/parts/proposals/${id}/undo`, { method: 'POST' });

/** What waits on the caller, the item that holds the most first. */
export const getWaitingForMe = () => fetchJson<{ items: WaitingItem[] }>('/api/waiting?for=me');

/** The projects a read is narrowed to, as a query: empty for every project. */
const projectQuery = (projectIds: number[] | undefined): string => {
  const params = new URLSearchParams();
  for (const id of projectIds ?? []) params.append('projectId', String(id));
  const qs = params.toString();
  return qs ? '?' + qs : '';
};

/** Everything that waits on any person, in the projects named or in all of them. */
export const getWaiting = (projectIds?: number[]) =>
  fetchJson<{ items: WaitingItem[] }>('/api/waiting' + projectQuery(projectIds));

/** The hours finished tickets waited on a person, week by week, for the last twelve weeks. */
export const getWaitWeeks = (projectIds?: number[]) =>
  fetchJson<WaitWeeks>('/api/reports/time-split/weeks' + projectQuery(projectIds));

/** Files the bug a goose finding's *File a bug* button asks for, or answers the
    one already filed - see GooseFindingBugController. Person-only, as
    `fileTrunkBuildBug` is of a key: the bug it files is expedited. */
export const fileGooseFindingBug = (id: number, request?: GooseFindingBugRequest) =>
  fetchJson<Issue>(`/api/goose/findings/${id}/bug`, { method: 'POST', ...(request ? asJson(request) : {}) });

// ---- Who is sitting here ----

/**
 * Who Hatch thinks is at this machine, or null.
 *
 * Null is the 204 and is not a failure: it means this install has a wall, so
 * the question does not arise and the bar draws nothing at all - the same
 * shape `getUtilization` takes and for the same reason.
 */
export const getMe = () => fetchJson<Me | undefined>('/api/me').then((me) => me ?? null);

/** Whether Peck is on. Any signed-in person may read it; the bar asks once per
    page load to decide whether to draw its link. */
export const getPeck = () => fetchJson<PeckState>('/api/peck');

/** Which holidays this installation keeps. Any signed-in person or key may read it; each page asks once per load
    and keeps the answer, so the looks follow what an admin chose. */
export const getHolidays = () => fetchJson<HolidayAnswer>('/api/holidays');

/** An admin's change to the holidays, answered with the whole value. A field left out is left alone, and `null`
    forgets that holiday's choice so it takes its kind's default again. */
export const patchHolidays = (body: { enabled?: boolean; choices?: Record<string, boolean | null> }) =>
  fetchJson<HolidayAnswer>('/api/holidays', { method: 'PATCH', ...asJson(body) });

/** The person's running work session, if any. The board reads it to draw the clocked-in mark; a person with no
    role, or a key, is refused, and the mark reads that as not clocked in. */
export const getRunningWorkSession = () => fetchJson<RunningWorkSession>('/api/me/work-sessions/running');

/** Ends the grant and clears the cookie; the caller navigates to sign in. */
export const signOut = () => fetchJson<void>('/api/auth/sign-out', { method: 'POST' });

// ---- Settings ----
//
// Person only, both verbs: unlike every other route in this file, an API key
// is refused here. One of these two settings is a credential and the
// other is the name every event a browser writes is signed with. See
// Hatch.Api.Modules.Hatch.SettingsController.

export const getHatchSettings = () => fetchJson<HatchSettings>('/api/settings');

/** Answers with the settings as they now read, so a save needs no reload. */
export const putHatchSettings = (request: HatchSettingsWriteRequest) =>
  fetchJson<HatchSettings>('/api/settings', { method: 'PUT', ...asJson(request) });

// ---- Backups ----

export const getBackup = () => fetchJson<BackupStatus>('/api/backup');
export const runBackup = () => fetchJson<BackupStatus>('/api/backup/run', { method: 'POST' });

// ---- The runner ----
//
// A person at a browser setting a machine up, or a runner's own key, unlike
// Settings above it: the key lane is what lets a runner check its own build
// against the sha256 this answer carries. The download itself is a plain
// link on the page - it is a file, and a fetch would only mean holding 12MB
// in memory to hand it straight back to the browser. See
// Hatch.Api.Modules.Hatch.RunnerController.

/** Which platforms this image can hand out, and the revision all of them were built from. */
export const getRunner = () => fetchJson<RunnerDownloads>('/api/runner');

// ---- The work log ----

/**
 * What every session run against this issue cost, and what the whole subtree
 * beneath it cost.
 *
 * Read-only, and that is the guarantee rather than a convention: there is no
 * `postWorkLog` here, no patch and no delete, because a work log entry is
 * written by the dispatcher with an API key and by nothing else. The server
 * refuses a browser outright - see IssueWorkLogController.NotAKey - and the absence
 * of a function that could is the client half of the same statement. Do not add
 * one for symmetry.
 */
export const getWorkLog = (key: string) => fetchJson<WorkLog>(`/api/issues/${seg(key)}/work-log`);

/** What a range of the log holds, ranked - and what that whole range cost.

    The leaderboard asks this once over its range: the table at the URL's own
    sort in `sessions`, and with `top` the heaviest by tokens in `top`. The
    server ranks the second rather than the browser re-sorting the first,
    because a browser re-ranking a capped hundred rows would be ranking a
    sample and calling it a leaderboard.

    Anything null or undefined is left out rather than sent empty - the rule
    `searchIssues` states, and it matters here for the same reason: an empty
    `ancestorKey` is not the same question as no `ancestorKey`. */
export const getWorkLogSessions = (query: WorkLogSessionQuery) => {
  const { projectId, ...rest } = query;
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(rest)) {
    if (value !== null && value !== undefined) params.set(name, String(value));
  }
  for (const id of projectId ?? []) params.append('projectId', String(id));
  return fetchJson<WorkLogSessions>(`/api/work-log/sessions?${params.toString()}`);
};

/** The same rows, folded along a time axis - one bucket per bar.

    **No bucket size is sent.** The server chooses it from the length of the
    range and names it back, and the graph labels its axis from that rather than
    from what it asked for. `offsetMinutes` is the same value the page's range
    presets were computed on, so the daily grid the page aligned to and the
    daily grid the server buckets on are one grid. */
export const getWorkLogHistory = (query: WorkLogHistoryQuery) => {
  const { projectId, ...rest } = query;
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(rest)) {
    if (value !== null && value !== undefined) params.set(name, String(value));
  }
  for (const id of projectId ?? []) params.append('projectId', String(id));
  return fetchJson<WorkLogHistory>(`/api/work-log/history?${params.toString()}`);
};

export interface WorkLogHistoryQuery {
  from: string;
  to: string;
  ancestorKey?: string | null;
  /** Any of these projects; omitted or empty means every project. */
  projectId?: number[] | null;
  /** Minutes east of UTC. It puts a daily bucket on the reader's midnight; an
      overnight run split across UTC midnight is two half-nights nobody
      worked. */
  offsetMinutes: number;
  /** One of the claim outcomes, or `none` for sessions with no outcome; left
      out of the URL rather than sent empty when unset. */
  outcome?: string | null;
}

/** When the work happened: the top-level epics active in a range and the work
    beneath each, as stretches along one axis.

    The server defaults `to` to now and `from` to ninety days before it.
    `projectId` and `createdBy` narrow the top-level rows only - what stands
    beneath a row that stays is not filtered again.

    Anything null or undefined is left out rather than sent empty, as
    `getWorkLogHistory` does, and the `?` is left off when nothing is left. */
export const getTimeline = (query: TimelineQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, String(v));
    else params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<Timeline>('/api/reports/timeline' + (qs ? '?' + qs : ''));
};

/** The timeline route's query string; it has no DTO. An unset field is left out
    of the URL, not sent empty. `projectId` repeats once per id when given a list. */
export interface TimelineQuery {
  from?: string | null;
  to?: string | null;
  projectId?: number | number[] | null;
  createdBy?: string | null;
}

/** How many issues sat in each board column over time, read off the same
    status history as `getTimeline`. The route takes no `createdBy`: a column's
    count is a fact about the board, not about any one creator. `project` scopes
    it to a set of projects, repeated once per key.

    Anything null or undefined is left out rather than sent empty, as
    `getTimeline` does. */
export const getCumulativeFlow = (query: CumulativeFlowQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, v);
    else params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<CumulativeFlow>('/api/reports/cumulative-flow' + (qs ? '?' + qs : ''));
};

/** The cumulative-flow route's query string; it has no DTO. An unset field is
    left out of the URL, not sent empty. */
export interface CumulativeFlowQuery {
  from?: string | null;
  to?: string | null;
  /** Narrows the read to these projects' issues; every project when null,
      undefined or empty. */
  project?: string[] | null;
  /** Counts only tickets of this category: `feature`, `bug` or `none`. */
  category?: string | null;
}

/** How much work came back, per project and for the board, over a window and
    the window before it of the same length, from `GET /api/reports/rework`.

    Anything null or undefined is left out rather than sent empty, as
    `getTimeline` does, and `projectId` repeats once per id. */
export const getRework = (query: ReworkQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, String(v));
    else params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<Rework>('/api/reports/rework' + (qs ? '?' + qs : ''));
};

/** The rework route's query string; it has no DTO. An unset field is left out
    of the URL, not sent empty. */
export interface ReworkQuery {
  from?: string | null;
  to?: string | null;
  /** Narrows the read to these projects; every project when null, undefined or empty. */
  projectId?: number[] | null;
}

/** What waited on a person, per project and for the board, over a window, from
    `GET /api/reports/decisions`. Unset fields are left out, and `projectId`
    repeats once per id, as `getRework` does. */
export const getDecisionsOwed = (query: DecisionsOwedQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, String(v));
    else params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<DecisionsOwed>('/api/reports/decisions' + (qs ? '?' + qs : ''));
};

/** The decisions route's query string; it has no DTO. An unset field is left out
    of the URL, not sent empty. */
export interface DecisionsOwedQuery {
  from?: string | null;
  to?: string | null;
  /** Narrows the read to these projects; every project when null, undefined or empty. */
  projectId?: number[] | null;
}

/** How full each WIP slice was, how much was exempt, and how many runners
    sat idle, over a window, from `GET /api/reports/wip`. House-wide: no
    project narrows it. Unset fields are left out, as `getDecisionsOwed`
    does. */
export const getWipReport = (query: WipReportQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<WipReport>('/api/reports/wip' + (qs ? '?' + qs : ''));
};

/** The WIP report's query string; it has no DTO. An unset field is left out
    of the URL, not sent empty. */
export interface WipReportQuery {
  from?: string | null;
  to?: string | null;
}

/** How the time of finished tickets split between an agent working and each
    kind of waiting, over a window, from `GET /api/reports/time-split`. Unset
    fields are left out, and `projectId` repeats once per id, as `getRework`
    does. */
export const getTimeSplit = (query: TimeSplitQuery) => {
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(query)) {
    if (value === null || value === undefined) continue;
    if (Array.isArray(value)) for (const v of value) params.append(name, String(v));
    else params.set(name, String(value));
  }
  const qs = params.toString();
  return fetchJson<TimeSplit>('/api/reports/time-split' + (qs ? '?' + qs : ''));
};

/** The time split's query string; it has no DTO. An unset field is left out of
    the URL, not sent empty. */
export interface TimeSplitQuery {
  from?: string | null;
  to?: string | null;
  /** Narrows the read to these projects; every project when null, undefined or empty. */
  projectId?: number[] | null;
  /** Counts only tickets of this board type. */
  type?: string | null;
  /** Counts only tickets of this category: `feature`, `bug` or `none`. */
  category?: string | null;
}

/** The board's health over a window, from `GET /api/board/health`. `window` and
    `project` are sent only when set, `project` repeated once per key, so the
    server's own window and every project stand when they are left out. */
export const getBoardHealth = (query: BoardHealthQuery) => {
  const params = new URLSearchParams();
  if (query.window) params.set('window', query.window);
  for (const key of query.project ?? []) params.append('project', key);
  const qs = params.toString();
  return fetchJson<BoardHealth>('/api/board/health' + (qs ? '?' + qs : ''));
};

/** The board health route's query string. */
export interface BoardHealthQuery {
  window?: string | null;
  project?: string[] | null;
}

/** One actor's events over a range. `actor` is always sent, exactly as given
    (`URLSearchParams` does the encoding); `from` and `to` only when set, so the
    server's own fourteen days stand; `projectId` is repeated once per id.
    `offsetMinutes` is always sent, so daily buckets align to the reader's
    midnight and not UTC's; `window` only when set, so the server's own default
    stands; `includeKeys` only when true. */
export const getActivityReport = (query: ActivityReportQuery) => {
  const params = new URLSearchParams();
  params.set('actor', query.actor);
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  for (const id of query.projectId ?? []) params.append('projectId', String(id));
  params.set('offsetMinutes', String(query.offsetMinutes));
  if (query.window != null) params.set('window', String(query.window));
  params.set('gap', String(query.gap));
  params.set('lead', String(query.lead));
  if (query.includeKeys === true) params.set('includeKeys', 'true');
  return fetchJson<ActivityReport>('/api/reports/activity?' + params.toString());
};

export interface ActivityReportQuery {
  actor: string;
  from?: string | null;
  to?: string | null;
  projectId?: number[] | null;
  /** Minutes east of UTC, the reader's. */
  offsetMinutes: number;
  /** The rolling mean's width, in buckets; 1..90. */
  window?: number | null;
  /** Minutes between two consecutive events that still counts as one working
      session - always resolved by the caller, as `offsetMinutes` is elsewhere. */
  gap: number;
  /** Minutes added to every session's estimated length - always resolved by
      the caller. */
  lead: number;
  /** Also count what a hand typed under the actor's own keys; sent only when true. */
  includeKeys?: boolean;
}

/** Closed epics bucketed over a window. Each parameter is set only when it
    says something: a null, undefined or empty `from`/`to`/`bucket` is left off
    so the server's own default stands, `projectId` is repeated once per id,
    and `loose` is sent only when true. `level` and `offsetMinutes` are always
    sent - the page's default level is not the API's bare default. */
export const getChangelogReport = (query: ChangelogReportQuery) => {
  const params = new URLSearchParams();
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  for (const id of query.projectId ?? []) params.append('projectId', String(id));
  if (query.bucket) params.set('bucket', query.bucket);
  params.set('level', query.level);
  params.set('offsetMinutes', String(query.offsetMinutes));
  if (query.loose === true) params.set('loose', 'true');
  const qs = params.toString();
  return fetchJson<ChangelogReport>('/api/reports/changelog' + (qs ? '?' + qs : ''));
};

/** The changelog report route's query string. `offsetMinutes` is minutes east
    of UTC, the reader's. */
export interface ChangelogReportQuery {
  from?: string | null;
  to?: string | null;
  projectId?: number[] | null;
  bucket?: string | null;
  level: string;
  loose?: boolean | null;
  offsetMinutes: number;
}

/** What each issue of a type consumed over a window. `projectId` and `statusId`
    are repeated once per id; `type` and `sort` are left to the server's default
    when unset, and `limit` and `offsetMinutes` are always sent. */
export const getConsumptionReport = (query: ConsumptionReportQuery) => {
  const params = consumptionFilterQuery(query);
  params.set('limit', String(query.limit));
  const qs = params.toString();
  return fetchJson<ConsumptionReport>('/api/reports/consumption' + (qs ? '?' + qs : ''));
};

/** The consumption report route's query string: `ConsumptionFilterQuery` -
    shared with the CSV download (`lib/consumptionReport.ts`) - plus the row
    cap the CSV has none of. */
export interface ConsumptionReportQuery extends ConsumptionFilterQuery {
  limit: number;
}

export interface WorkLogSessionQuery {
  from: string;
  to: string;
  /** One issue and everything beneath it, that issue included. */
  ancestorKey?: string | null;
  /** Any of these projects; omitted or empty means every project. */
  projectId?: number[] | null;
  sort?: SessionSort;
  /** 1 to 500; the server refuses anything outside it. */
  limit?: number;
  /** One of the claim outcomes, or `none` for sessions with no outcome; left
      out of the URL rather than sent empty when unset. */
  outcome?: string | null;
  /** How many of the heaviest sessions by tokens to answer in `top`, 1 to 500,
      whatever `sort` and `limit` are; left out of the URL when unset, and
      `top` comes back null. */
  top?: number | null;
}

/** One row per playbook/transition/type/model/effort/outcome/reason
    combination in a range, heaviest first - and what each cost.

    Anything null or undefined is left out rather than sent empty, as
    `getWorkLogSessions` does. */
export const getWorkLogByPlaybook = (query: WorkLogByPlaybookQuery) => {
  const { projectId, ...rest } = query;
  const params = new URLSearchParams();
  for (const [name, value] of Object.entries(rest)) {
    if (value !== null && value !== undefined) params.set(name, String(value));
  }
  for (const id of projectId ?? []) params.append('projectId', String(id));
  return fetchJson<WorkLogByPlaybook>(`/api/work-log/by-playbook?${params.toString()}`);
};

export interface WorkLogByPlaybookQuery {
  from: string;
  to: string;
  /** One issue and everything beneath it, that issue included. */
  ancestorKey?: string | null;
  /** Any of these projects; omitted or empty means every project. */
  projectId?: number[] | null;
  /** One of the claim outcomes, or `none` for sessions with no outcome; left
      out of the URL rather than sent empty when unset. */
  outcome?: string | null;
}

/** A person's own home screen; a key is refused. Answers the fresh `/api/me`. */
export const putMyHome = (home: 'board' | 'ambitions' | 'readiness') =>
  fetchJson<Me>('/api/me/home', { method: 'PUT', ...asJson({ home }) });

/** A person's own away date: they are back at `until` (an ISO instant). A key is refused. Answers the fresh `/api/me`. */
export const putMyAway = (until: string) => fetchJson<Me>('/api/me/away', { method: 'PUT', ...asJson({ until }) });

/** Ends the person's away early; a key is refused. Answers the fresh `/api/me`. */
export const clearMyAway = () => fetchJson<Me>('/api/me/away', { method: 'DELETE' });

/** Records that the person opened the Ambitions page just now; a key is refused. */
export const putAmbitionsVisit = () => fetchJson<PersonVisit>('/api/me/visits/ambitions', { method: 'PUT' });

/** The same for the Readiness page. */
export const putReadinessVisit = () => fetchJson<PersonVisit>('/api/me/visits/readiness', { method: 'PUT' });

/**
 * The caller's own Slack links; person-only, a key is refused. The secret of a
 * confirmation link goes up in the body, never in the address.
 */
export const getMyChat = () => fetchJson<MeChat>('/api/me/chat');
export const getChatSuggestion = (workspaceId: number) =>
  fetchJson<MeChatSuggestion>(`/api/me/chat/workspaces/${seg(String(workspaceId))}/suggestion`);
export const getChatMembers = (workspaceId: number) =>
  fetchJson<MeChatMember[]>(`/api/me/chat/workspaces/${seg(String(workspaceId))}/members`);
export const linkChatMember = (workspaceId: number, memberId: string) =>
  fetchJson<MeChatLink>('/api/me/chat/links', { method: 'POST', ...asJson({ workspaceId, memberId }) });
export const confirmChatLink = (secret: string) =>
  fetchJson<MeChatLink>('/api/me/chat/links/confirm', { method: 'POST', ...asJson({ secret }) });
export const unlinkChat = (linkId: number) =>
  fetchJson<void>(`/api/me/chat/links/${seg(String(linkId))}`, { method: 'DELETE' });
/** Writes what a link is for. `assistantRunner` is a runner's name; an empty string clears the choice. */
export const setChatLinkSwitches = (
  linkId: number,
  body: { runnerFailures?: boolean; stuckTickets?: boolean; assistantRunner?: string },
) =>
  fetchJson<MeChatLink>(`/api/me/chat/links/${seg(String(linkId))}`, { method: 'PUT', ...asJson(body) });

/** Every person's Slack links, for an admin; a key is refused. */
export const getChatLinks = () => fetchJson<ChatLinkRow[]>('/api/chat/links');
/** Removes anybody's link, waiting or linked. The person can link again. */
export const deleteChatLink = (linkId: number) =>
  fetchJson<void>(`/api/chat/links/${seg(String(linkId))}`, { method: 'DELETE' });

// ---- People ----
//
// Admin-only on the server, every one of them; a User's `/users` is not in the
// nav and these answer 403 if it is reached anyway.

export const getPeople = () => fetchJson<Person[]>('/api/people');
export const createPerson = (request: PersonCreateRequest) =>
  fetchJson<Person>('/api/people', { method: 'POST', ...asJson(request) });
export const putPerson = (id: string, request: PersonWriteRequest) =>
  fetchJson<Person>(`/api/people/${seg(id)}`, { method: 'PUT', ...asJson(request) });
export const deletePerson = (id: string) => fetchJson<void>(`/api/people/${seg(id)}`, { method: 'DELETE' });
export const getScopes = () => fetchJson<PersonScope[]>('/api/scopes');
export const putScope = (personId: string, request: PersonScopeWriteRequest) =>
  fetchJson<PersonScope>(`/api/scopes/${seg(personId)}`, { method: 'PUT', ...asJson(request) });
export const getPersonSessions = (id: string) =>
  fetchJson<PersonSession[]>(`/api/people/${seg(id)}/sessions`);
export const revokeGrant = (id: string) => fetchJson<void>(`/api/auth/grants/${seg(id)}`, { method: 'DELETE' });

// ---- Chat ----
//
// Admin-only on the server, and person-only: a key is refused. A bot token goes
// up in a body and is never sent back.

export const getChatWorkspaces = () => fetchJson<ChatWorkspace[]>('/api/chat/workspaces');
export const createChatWorkspace = (token: string) =>
  fetchJson<ChatWorkspace>('/api/chat/workspaces', { method: 'POST', ...asJson({ token }) });
export const replaceChatToken = (id: number, token: string) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/token`, { method: 'PUT', ...asJson({ token }) });
export const setChatAppToken = (id: number, token: string) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/app-token`, { method: 'PUT', ...asJson({ token }) });
export const setChatTypeEmoji = (id: number, pattern: string) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/type-emoji`, { method: 'PUT', ...asJson({ pattern }) });
export const setChatFilingColumn = (id: number, statusId: number | null) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/filing-column`, { method: 'PUT', ...asJson({ statusId }) });
export const setChatFilingEmoji = (id: number, name: string) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/filing-emoji`, { method: 'PUT', ...asJson({ name }) });

export const setChatJoinPublicChannels = (id: number, on: boolean) =>
  fetchJson<ChatWorkspace>(`/api/chat/workspaces/${seg(String(id))}/join-public-channels`, { method: 'PUT', ...asJson({ on }) });
export const removeChatAppToken = (id: number) =>
  fetchJson<void>(`/api/chat/workspaces/${seg(String(id))}/app-token`, { method: 'DELETE' });
export const deleteChatWorkspace = (id: number) =>
  fetchJson<void>(`/api/chat/workspaces/${seg(String(id))}`, { method: 'DELETE' });
export const getChatManifest = () => fetchJson<ChatManifest>('/api/chat/manifest');
export const getChatManifestChanges = (id: number) =>
  fetchJson<ChatManifestChanges>(`/api/chat/workspaces/${seg(String(id))}/manifest-changes`);
export const getChatDelivery = () => fetchJson<ChatDelivery>('/api/chat/delivery');
export const setChatProjects = (id: number, projectIds: number[]) =>
  fetchJson<number[]>(`/api/chat/workspaces/${seg(String(id))}/projects`, { method: 'PUT', ...asJson({ projectIds }) });
export const getChatChannels = (id: number) =>
  fetchJson<ChatChannel[]>(`/api/chat/workspaces/${seg(String(id))}/channels`);
export const getChatRooms = (id: number) => fetchJson<ChatRoom[]>(`/api/chat/workspaces/${seg(String(id))}/rooms`);
export const createChatRoom = (id: number, body: ChatRoomCreate) =>
  fetchJson<ChatRoom>(`/api/chat/workspaces/${seg(String(id))}/rooms`, { method: 'POST', ...asJson(body) });
export const updateChatRoom = (roomId: number, patch: ChatRoomPatch) =>
  fetchJson<ChatRoom>(`/api/chat/rooms/${seg(String(roomId))}`, { method: 'PATCH', ...asJson(patch) });
export const deleteChatRoom = (roomId: number) =>
  fetchJson<void>(`/api/chat/rooms/${seg(String(roomId))}`, { method: 'DELETE' });
export const testChatRoom = (roomId: number) =>
  fetchJson<ChatTestResult>(`/api/chat/rooms/${seg(String(roomId))}/test`, { method: 'POST' });

/** The rooms that carry a project the caller may see, each with its report schedule or null.
    `projectIds` narrows them to the rooms that carry one of those projects. */
export const getReportSchedules = (projectIds?: number[]) => {
  const params = new URLSearchParams();
  for (const id of projectIds ?? []) params.append('projectId', String(id));
  const query = params.toString();
  return fetchJson<ChatReportScheduleRow[]>(`/api/chat/report-schedules${query ? `?${query}` : ''}`);
};
export const putReportSchedule = (roomId: number, body: ChatReportScheduleBody) =>
  fetchJson<ChatReportScheduleRow>(`/api/chat/rooms/${seg(String(roomId))}/report-schedule`, {
    method: 'PUT',
    ...asJson(body),
  });
export const deleteReportSchedule = (roomId: number) =>
  fetchJson<void>(`/api/chat/rooms/${seg(String(roomId))}/report-schedule`, { method: 'DELETE' });
/** When a schedule that is not saved would next post: the one reckoning the dialog's line is drawn from. */
export const getReportNextPost = (
  roomId: number,
  q: { every: number; weekday: string; at: string; timeZone: string },
) => {
  const params = new URLSearchParams({ every: String(q.every), weekday: q.weekday, at: q.at, timeZone: q.timeZone });
  return fetchJson<ChatReportNextPost>(`/api/chat/rooms/${seg(String(roomId))}/report-schedule/next?${params}`);
};
export const postReportNow = (
  roomId: number,
  body: { written: 'client' | 'team'; every: number; timeZone: string; attachPdf: boolean },
) =>
  fetchJson<ChatReportPosted>(`/api/chat/rooms/${seg(String(roomId))}/report`, { method: 'POST', ...asJson(body) });

/** The rooms that carry a project the caller may see, each with its flow schedule or null. */
export const getFlowSchedules = () => fetchJson<ChatFlowScheduleRow[]>('/api/chat/flow-schedules');
export const putFlowSchedule = (roomId: number, body: ChatFlowScheduleBody) =>
  fetchJson<ChatFlowScheduleRow>(`/api/chat/rooms/${seg(String(roomId))}/flow-schedule`, {
    method: 'PUT',
    ...asJson(body),
  });
export const deleteFlowSchedule = (roomId: number) =>
  fetchJson<void>(`/api/chat/rooms/${seg(String(roomId))}/flow-schedule`, { method: 'DELETE' });
/** When a flow schedule that is not saved would next post: the one reckoning the card's line is drawn from. */
export const getFlowNextPost = (roomId: number, q: { everyHours: number; startsAt: string; timeZone: string }) => {
  const params = new URLSearchParams({ everyHours: String(q.everyHours), startsAt: q.startsAt, timeZone: q.timeZone });
  return fetchJson<ChatFlowNextPost>(`/api/chat/rooms/${seg(String(roomId))}/flow-schedule/next?${params}`);
};
/** Queues the room's flow report at once, with the seven-day chart. The schedule is left alone. */
export const postFlowNow = (roomId: number, body: { everyHours: number; timeZone: string }) =>
  fetchJson<ChatReportPosted>(`/api/chat/rooms/${seg(String(roomId))}/flow-report`, {
    method: 'POST',
    ...asJson({ ...body, includeWeek: true }),
  });

/** The rooms that carry a project the caller may see, each with its readiness schedule or null.
    `projectIds` narrows them to the rooms that carry one of those projects. */
export const getReadinessSchedules = (projectIds?: number[]) => {
  const params = new URLSearchParams();
  for (const id of projectIds ?? []) params.append('projectId', String(id));
  const query = params.toString();
  return fetchJson<ChatReadinessScheduleRow[]>(`/api/chat/readiness-schedules${query ? `?${query}` : ''}`);
};
export const putReadinessSchedule = (roomId: number, body: ChatReadinessScheduleBody) =>
  fetchJson<ChatReadinessScheduleRow>(`/api/chat/rooms/${seg(String(roomId))}/readiness-schedule`, {
    method: 'PUT',
    ...asJson(body),
  });
export const deleteReadinessSchedule = (roomId: number) =>
  fetchJson<void>(`/api/chat/rooms/${seg(String(roomId))}/readiness-schedule`, { method: 'DELETE' });
/** When a readiness schedule that is not saved would next post, and where that post reads what moved from. */
export const getReadinessNextPost = (
  roomId: number,
  q: { every: number; weekday: string; at: string; timeZone: string },
) => {
  const params = new URLSearchParams({ every: String(q.every), weekday: q.weekday, at: q.at, timeZone: q.timeZone });
  return fetchJson<ChatReadinessNextPost>(`/api/chat/rooms/${seg(String(roomId))}/readiness-schedule/next?${params}`);
};
/** Queues the room's readiness post at once, leaving out the areas named. The schedule is left alone. */
export const postReadinessNow = (
  roomId: number,
  body: { written: 'client' | 'team'; every: number; timeZone: string; leaveOut: number[]; attachPdf: boolean },
) => fetchJson<ChatReportPosted>(`/api/chat/rooms/${seg(String(roomId))}/readiness`, { method: 'POST', ...asJson(body) });

/**
 * The grant this browser holds - how the Users page knows which session row is
 * "this browser". Null when there is no grant (the wall is off), which is a
 * 401 off this one route rather than the refusal every other fetch here
 * means it as: a wall-off deployment never holds a grant at all, so routing
 * that through `fetchJson` would read "no grant" as "signed out" and bounce
 * the browser to the sign-in shell for a caller the wall never asked to sign
 * in to begin with.
 */
export async function getAuthMe(): Promise<AuthMe | null> {
  const res = await fetch('/api/auth/me', { headers: { Accept: 'application/json' } });
  if (res.status === 401) return null;
  if (!res.ok) {
    const text = await res.text();
    throw new HttpError(refusalSentence(text, `GET /api/auth/me failed: ${res.status} ${res.statusText}`), res.status, undefined);
  }
  const text = await res.text();
  return (text ? JSON.parse(text) : null) as AuthMe | null;
}

// ---- Revision ----

/** The one call in this file that reaches outside `/api/*`, deliberately:
    `/api/hatch-revision` sits on AuthGate's allow-list so it answers even to a
    caller the wall has not let in yet, which is exactly the caller that most
    needs to discover it is running a stale build. */
export const getHatchRevision = () => fetchJson<Revision>('/api/hatch-revision');
