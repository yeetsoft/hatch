import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { Badge, Button, Card, Field, Modal, PageHeader, ProjectMark } from '@hatch/ui';
import {
  addComment,
  addDependency,
  clearClaim,
  deleteSplitRequest,
  deleteIssue,
  getAmbitionProgress,
  getAmbitionRow,
  getAssignees,
  getComments,
  getDreams,
  getEvents,
  getIssueBudget,
  getIssueCapabilities,
  getLooseCapabilities,
  getIssueChanges,
  getIssueDreams,
  getIssuePasses,
  getIssueQuestions,
  getIssueServes,
  getIssue,
  getIssuePlan,
  getNextWorkUnder,
  getRunners,
  getStatuses,
  getWorkLog,
  liftRunnerOmission,
  omitRunner,
  patchIssue,
  patchIssuePicks,
  patchIssuePlaybook,
  searchIssues,
  removeDependency,
  setAssignee,
  setPriority,
  setLookAgain,
  setLocalModel,
  setTitleLevel,
  setHumanWork,
  setHumanNote,
  setDesign,
  setTrunkFix,
  setPreApproval,
  setHold,
  setOnePr,
  setIssueRunnerTags,
  setIssueDangerous,
  setWipLimit,
} from '../api/client';
import { AmbitionCrumb, AmbitionHeader } from '../components/AmbitionHeader';
import { useHoldsUnsavedText } from '../lib/unsavedText';
import { useNearViewport } from '../lib/useNearViewport';
import { NeedsSubtree } from '../components/NeedsSubtree';
import { useFrameDrawn } from '../lib/useFrameGateContext';
import { AmbitionProgressSection } from '../components/AmbitionProgressSection';
import { AssigneeField } from '../components/AssigneeField';
import { AskedAgainLine, QuestionOptions, Waiting } from '../components/OpenQuestions';
import { OmittedRunners } from '../components/OmittedRunners';
import { RunnerTagsField } from '../components/RunnerTagsField';
import { NoCodeField } from '../components/NoCodeField';
import { OnePrControl, type OnePrSetting } from '../components/OnePrControl';
import { ClaimPanel } from '../components/ClaimPanel';
import { StallPanel } from '../components/StallPanel';
import { IssueScopeNotice } from '../components/IssueScopeNotice';
import { ClearClaimDialog } from '../components/ClearClaimDialog';
import { Choice } from '../components/Choice';
import { CloseSubtreeDialog } from '../components/CloseSubtreeDialog';
import { RemandDialog } from '../components/RemandDialog';
import { SplitDialog } from '../components/SplitDialog';
import { PullInDialog } from '../components/PullInDialog';
import { linkWords, peckTodoHref } from '../lib/linkedTodos';
import { pitchPath } from '../lib/pitches';
import { Command } from '../components/Command';
import { AddDescription } from '../components/AddDescription';
import { DescriptionEditor } from '../components/DescriptionEditor';
import { IssueFacts } from '../components/IssueFacts';
import { IssuePicker } from '../components/IssuePicker';
import { IssueSection } from '../components/IssueSection';
import {
  descriptionHeading,
  leftWholeLine,
  hasDescription,
  hasSpecification,
  specificationHeading,
  textPatch,
  type IssueText,
} from '../lib/issueTexts';
import { SectionNote } from '../components/SectionNote';
import { IssueSubheader } from '../components/IssueSubheader';
import { MarkdownEditor } from '../components/MarkdownEditor';
import { MessageState } from '../components/MessageState';
import { NewestFirstTitle } from '../components/NewestFirstGlyph';
import { promotableAnswer, PromotePress } from '../components/PromotePress';
import { StatusMeter } from '../components/StatusMeter';
import { StatusPicker } from '../components/StatusPicker';
import { StatusPill } from '../components/StatusPill';
import { HumanWorkBelow } from '../components/HumanWorkBelow';
import { HumanWorkStrip } from '../components/HumanWorkStrip';
import { IssueStatusBar } from '../components/IssueStatusBar';
import { HumanNote } from '../components/HumanNote';
import { ContributionBadge } from '../components/ContributionMark';
import { ContributionMoveDialog } from '../components/ContributionMoveDialog';
import { WipOverrideDialog } from '../components/WipOverrideDialog';
import { MomentField } from '../components/MomentField';
import { MoveProjectDialog } from '../components/MoveProjectDialog';
import { ProseClamp } from '../components/ProseClamp';
import { ReleaseNote } from '../components/ReleaseNote';
import { TypeBadge } from '../components/TypeBadge';
import { ChildComposer } from '../components/ChildComposer';
import { TypeControl } from '../components/TypeControl';
import { WorkLog } from '../components/WorkLog';
import { assigneeHint } from '../lib/assignee';
import { onePrSaid } from '../lib/onePr';
import { releaseFailureWords } from '../lib/runners';
import { childTypes } from '../lib/childTypes';
import { parentEmptyMessage, parentHint, parentLookupFilter } from '../lib/parents';
import { repoSourcedOverrideHint, shortSha } from '../lib/playbookFiles';
import { capabilityStateLabel, capabilityStateTone, listsCapabilities, specificationTableNote } from '../lib/capabilities';
import { submitOmission } from '../lib/runnerOmissions';
import { joinTags, runnerTagsDraft, runnerTagsFromLabel, runnerTagsRequest, sameTags } from '../lib/runnerTags';
import { dangerousDraft, dangerousRequest } from '../lib/dangerous';
import { originChain } from '../lib/contribution';
import { bulkBlocked, columnBlocked, confirmMove, moveBlocked } from '../lib/protectedColumns';
import { aboveHumanWork, humanWorkBeneath } from '../lib/awaitsHuman';
import { blockedReasons, isBlockedHumanWork, isReadyHumanWork } from '../lib/humanWorkState';
import { closeOffer, closeSubtree } from '../lib/closeSubtree';
import type { CloseOffer } from '../lib/closeSubtree';
import type { PreApprovalOwn } from '../lib/preApproval';
import type { PriorityOwn } from '../lib/priority';
import {
  decideOutcome,
  decisionWord,
  entryLabel,
  entryTone,
  latestChange,
  outcomeTone,
  outcomeWord,
  shelveSentence,
  showsPresses,
} from '../lib/latestChange';
import { implementation, isObviated, isSettled, tileFill } from '../lib/columns';
import { dependencyLookupFilter } from '../lib/dependencies';
import { filedFromLookupFilter } from '../lib/filedFrom';
import { deleteQuestion } from '../lib/deletion';
import { firstLine } from '../lib/dreams';
import { describe, kindBadge } from '../lib/events';
import { hasOlder, mergeEvents, olderCursor, refreshEvents } from '../lib/eventPages';
import { message } from '../lib/errors';
import { agoPhrase } from '../lib/claim';
import { DatedAt } from '../components/DatedAt';
import { ParkedLine } from '../components/ParkedMark';
import { SplitLineageLines } from '../components/SplitLineageLines';
import { heldBy } from '../lib/stall';
import { CLAIM_WATCH_MS, claimMessages, messageState, watchEvery, watching } from '../lib/messages';
import { mayRefresh } from '../lib/refresh';
import { waitingChild } from '../lib/next';
import { projectLogoUrl } from '../lib/projectLogo';
import { fromComment, openQuestions } from '../lib/questions';
import { barFraction, budgetDraft, budgetRequest, holdsLine, percentSpent, unpricedLine, writeBudget } from '../lib/budget';
import { canMoveDown, canMoveUp, implementationNote, reordered, writeCapabilityOrder } from '../lib/capabilityEdit';
import { CapabilityAddForm, CapabilityEditForm, CapabilityRemoveDialog } from '../components/CapabilityEditor';
import { homeCardApplies } from '../lib/homeScreen';
import { useMe } from '../lib/useMe';
import { issueTitle, scopedPath } from '../lib/scope';
import { usePageTitle } from '../lib/usePageTitle';
import { useScope } from '../lib/useScope';
import { findAmbitionAbove, sameSet, servedIds, toggleId, writeServes } from '../lib/serves';
import { writeNoCode } from '../lib/noCode';
import { writeReleaseNote } from '../lib/releaseNote';
import { newestFirst } from '../lib/thread';
import { moneyPhrase } from '../lib/workLog';
import { useCloseSubtree } from '../lib/useCloseSubtree';
import { useRemand } from '../lib/useRemand';
import { useSplit } from '../lib/useSplit';
import { deferredNames, notNowAsk, splitAskedConfirmation, splitConfirmation } from '../lib/split';
import { SplitAskedLine } from '../components/SplitAsked';
import { useIssueConfirmations } from '../lib/useIssueConfirmations';
import { remandOffer } from '../lib/remand';
import { usePullIn } from '../lib/usePullIn';
import { usePeck } from '../lib/usePeck';
import { cardFromIssue } from '../lib/peekCard';
import { subtreeBoard } from '../lib/subtree';
import { useBoardCards } from '../lib/useBoardCards';
import { useOriginAncestors } from '../lib/useOriginAncestors';
import { useConsoleMoves } from '../lib/useConsole';
import type { MoveResult } from '../lib/useConsole';
import { useMoveProject } from '../lib/useMoveProject';
import { hasMultipleProjects, useProjects } from '../lib/useProjects';
import { useCoarsePointer } from '../lib/viewport';
import { useMoveConfirmation } from '../lib/useMoveConfirmation';
import { useBulkMove } from '../lib/useBulkMove';
import { moveNotes, tickedCards } from '../lib/childBulk';
import { headTick } from '../lib/search';
import { ticketPictures } from '../lib/ticketPictures';
import { summarize } from '../lib/bulk';
import { BulkMoveDialog } from '../components/BulkMoveDialog';
import { useWipOverride } from '../lib/useWipOverride';
import { wipLimitDraft, wipLimitHint, wipLimitLabel, wipLimitPlaceholder, wipLimitRequest } from '../lib/wip';
import { overridden, wipRefusal } from '../lib/wipOverride';
import { LEGAL_PARENT_TYPES, PICK_MODELS, PLAYBOOK_EFFORTS, PLAYBOOK_MODELS, runsChildren } from '../types';
import type {
  AmbitionChange,
  AmbitionPass,
  AmbitionPassVerdict,
  AmbitionProgress,
  AmbitionRow,
  AssigneeDirectory,
  AssigneeRequest,
  Capability,
  HumanNote as HumanNoteValue,
  LooseCapability,
  ChangeEntry,
  ChangeOutcome,
  IssueBudget,
  ChildRollup,
  Comment,
  Dream,
  Issue,
  IssueBulkResult,
  IssueCard,
  IssueEvent,
  IssueRollup,
  IssueType,
  LinkedTodo,
  LocalModel,
  TitleLevel,
  Category,
  HumanWork,
  Project,
  Question,
  RunnerTagSource,
  ServedCapability,
  Status,
  Work,
  WorkLog as WorkLogData,
} from '../types';

/** History's own page size - the server's default, so hasOlder and olderCursor agree with what it actually answers. */
const EVENTS_LIMIT = 100;

export function IssuePage() {
  const { key = '' } = useParams();
  const navigate = useNavigate();
  const { hash } = useLocation();
  const { me } = useMe();
  const scope = useScope();
  const { setTitle: setPageTitle } = usePageTitle();

  const [issue, setIssue] = useState<Issue | null>(null);
  // The frame's own reads (the attention bar, the battery) start once the issue has drawn.
  useFrameDrawn(issue !== null);
  /* The cards under this issue at any depth, read apart from the issue - never
     the whole board, which the page does not ask for. Null until it answers.
     What closing, remanding and the human work beneath it are worked out
     from. */
  const [subtree, setSubtree] = useState<IssueCard[] | null>(null);
  const [subtreeError, setSubtreeError] = useState<string | null>(null);
  /* The columns have a read of their own. */
  const [statuses, setStatuses] = useState<Status[] | null>(null);
  const [statusesError, setStatusesError] = useState<string | null>(null);
  const [directory, setDirectory] = useState<AssigneeDirectory | null>(null);
  const { projects, byKey: projectsByKey } = useProjects();
  const move = useMoveProject((moved) => void navigate(`/issues/${moved.key}`));
  const [comments, setComments] = useState<Comment[]>([]);
  /* This issue's own answered questions, for the promote press under each
     answer comment - its own read, since the thread is built from comments
     and never reads a QuestionDto otherwise. A failure draws no press rather
     than an error. */
  const [answered, setAnswered] = useState<Question[]>([]);
  /* Null until History is first opened - see readEvents. The merged pages
     shown so far, newest first. */
  const [events, setEvents] = useState<IssueEvent[] | null>(null);
  const [eventsError, setEventsError] = useState<string | null>(null);
  /* Whether "Show older events" draws under the list - set from the newest
     page's own size until an older page has been read, and from the older
     page's size after. */
  const [olderMayExist, setOlderMayExist] = useState(false);
  const [olderLoading, setOlderLoading] = useState(false);
  const [olderError, setOlderError] = useState<string | null>(null);
  /* Who held the issue, read on its own - see heldBy below - since History
     may be unopened and the holder may be past its first page. */
  const [heldEvents, setHeldEvents] = useState<IssueEvent[]>([]);
  const [dreams, setDreams] = useState<Dream[]>([]);
  const [remandedDreams, setRemandedDreams] = useState<Dream[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [rollup, setRollup] = useState<IssueRollup | null>(null);
  const [rollupError, setRollupError] = useState<string | null>(null);
  const [next, setNext] = useState<NextAnswer | null>(null);
  const [workLog, setWorkLog] = useState<WorkLogData | null>(null);
  const [workLogError, setWorkLogError] = useState<string | null>(null);
  const [capabilities, setCapabilities] = useState<Capability[] | null>(null);
  const [capabilitiesError, setCapabilitiesError] = useState<string | null>(null);
  /* The one row the Ambitions page would show for this same ambition - its
     stage, bar counts and limit, read narrowed to this key so the two pages
     can never disagree. Null off a non-ambition, while still loading, and on
     a failed read - AmbitionHeader draws rowError instead, then. */
  const [ambitionRow, setAmbitionRow] = useState<AmbitionRow | null>(null);
  const [ambitionRowError, setAmbitionRowError] = useState<string | null>(null);
  /* The ambition's own forecast, read apart from the row so a failure of one
     leaves the other drawn. Null off a non-ambition and while loading. */
  const [ambitionProgress, setAmbitionProgress] = useState<AmbitionProgress | null>(null);
  const [ambitionProgressError, setAmbitionProgressError] = useState<string | null>(null);
  const [passes, setPasses] = useState<AmbitionPass[] | null>(null);
  const [passesError, setPassesError] = useState<string | null>(null);
  const [changes, setChanges] = useState<AmbitionChange[] | null>(null);
  const [changesError, setChangesError] = useState<string | null>(null);
  const [budget, setBudget] = useState<IssueBudget | null>(null);
  const [budgetError, setBudgetError] = useState<string | null>(null);
  const [serves, setServes] = useState<ServedCapability[] | null>(null);
  /* The ambition above an epic with its capabilities, and the project's loose ones, for the tick boxes in
     `Serves`. Null off an epic, and off an epic with neither an ambition nor a loose capability. Each read
     fails on its own, and one that did leaves the other half. */
  const [servable, setServable] = useState<ServableCapabilities | null>(null);
  const [servesBusy, setServesBusy] = useState(false);
  const [servesWriteError, setServesWriteError] = useState<string | null>(null);
  /* The speed bump in front of taking a ticket off a runner, and whether the
     clear is in flight. Two flags rather than one, because the dialog stays up
     while the request runs and says so on its own button. */
  const [clearingClaim, setClearingClaim] = useState(false);
  const [claimClearing, setClaimClearing] = useState(false);
  /* A priority press is already out: the picker stays open and stops
     answering, `aria-busy`, until the server replies - `PriorityControl`'s own
     flag, the way `StatusPicker`'s pill carries one. */
  const [priorityBusy, setPriorityBusy] = useState(false);
  const [lookAgainBusy, setLookAgainBusy] = useState(false);
  /* A one-PR press is already out - the same shape as `priorityBusy`. */
  const [onePrBusy, setOnePrBusy] = useState(false);
  /* The release note's own refusal - drawn inside the section, not in the
     page's `error`. */
  const [releaseNoteError, setReleaseNoteError] = useState<string | null>(null);
  /* A pre-approval press is already out - PreApprovalControl's own flag, the
     same shape priorityBusy is. */
  const [preApprovalBusy, setPreApprovalBusy] = useState(false);
  /* A local-model save is already out - the same shape as `preApprovalBusy`. */
  const [localModelBusy, setLocalModelBusy] = useState(false);
  const [titleLevelBusy, setTitleLevelBusy] = useState(false);
  const [categoryBusy, setCategoryBusy] = useState(false);
  /* A human-work save is already out - the same shape as `preApprovalBusy`. */
  const [humanWorkBusy, setHumanWorkBusy] = useState(false);
  /* A design save is already out - the same shape as `humanWorkBusy`. */
  const [designBusy, setDesignBusy] = useState(false);
  /* A trunk-fix save is already out - the same shape as `designBusy`. */
  const [trunkFixBusy, setTrunkFixBusy] = useState(false);
  /* A runner-tags save is already out - the same shape as `preApprovalBusy`. */
  const [runnerTagsBusy, setRunnerTagsBusy] = useState(false);
  /* A dangerous-reason save is already out - the same shape as `runnerTagsBusy`. */
  const [dangerousBusy, setDangerousBusy] = useState(false);
  const [humanNoteError, setHumanNoteError] = useState<string | null>(null);
  const [noCodeBusy, setNoCodeBusy] = useState(false);
  const [noCodeError, setNoCodeError] = useState<string | null>(null);
  /* A budget save is out, and the API's own refusal of the last one - drawn in
     the Budget card beside its field, never in the page's `error`. */
  const [budgetBusy, setBudgetBusy] = useState(false);
  const [budgetWriteError, setBudgetWriteError] = useState<string | null>(null);
  /* The runner whose lift is out, or null - OmittedRunners' own busy flag. */
  const [omissionLifting, setOmissionLifting] = useState<string | null>(null);
  /* Every live runner's name, null while unread - OmittedRunners uses this to
     flag a row naming a runner that is no longer on the board. */
  const [runnerNames, setRunnerNames] = useState<string[] | null>(null);
  /* The live runners' names, offered in the omit form's picker. The same list
     as `runnerNames`: one live-runners read feeds both. */
  const [pickable, setPickable] = useState<string[]>([]);
  /* A hold or a resume is already out - StallPanel's own busy flag, the same
     single-flag shape the pre-approval control uses rather than ClaimPanel's per-field one. */
  const [stallBusy, setStallBusy] = useState(false);
  /* A message to the agent is on its way to the server. */
  const [messageSending, setMessageSending] = useState(false);
  /* Whether the primary-info card shows its form or its read mode - deliberately
     not persisted (HA-334 §6.7: a speed bump that only works on the first page
     load is not a speed bump), so every fresh load opens read-only. */
  /* The assignee control is drawn only while the Details card is being edited, so a
     link to it (/issues/KEY#assignee) opens the card in that mode. */
  const [editingPrimary, setEditingPrimary] = useState(hash === '#assignee');

  /* Whether an older page of History has been read for this issue - once
     true, a refresh never touches olderMayExist, since the newest page says
     nothing about what is behind an older page already drawn. Reset along
     with the trail itself below, both on a key change and where a refresh
     replaces the list. */
  const olderRead = useRef(false);

  /* Another issue: what only the last one's reads filled is unread again, so
     nothing of it shows on this one while its own reads are out. Done while
     rendering, the way `IssueSection` re-seeds on a name change, so there is
     no frame that draws the old issue's trail under the new one. */
  const [seenKey, setSeenKey] = useState(key);
  // Select in the Progress section, and the children ticked in it. The page's
  // own: they are not in the address, and another issue starts with none.
  const [selecting, setSelecting] = useState(false);
  const [ticked, setTicked] = useState<ReadonlySet<string>>(new Set());
  if (seenKey !== key) {
    setSeenKey(key);
    setSelecting(false);
    setTicked(new Set());
    setSubtree(null);
    setSubtreeError(null);
    setEvents(null);
    setEventsError(null);
    setOlderMayExist(false);
    setOlderLoading(false);
    setOlderError(null);
    setHeldEvents([]);
    setWorkLog(null);
    setWorkLogError(null);
    setCapabilities(null);
    setCapabilitiesError(null);
    setAmbitionRow(null);
    setAmbitionRowError(null);
    setAmbitionProgress(null);
    setAmbitionProgressError(null);
    setBudget(null);
    setBudgetError(null);
    setPasses(null);
    setPassesError(null);
    setChanges(null);
    setChangesError(null);
  }

  /* The key the page is on now, so a read that outlives a navigation draws
     nothing onto the next issue. */
  const liveKey = useRef(key);
  useEffect(() => {
    liveKey.current = key;
    olderRead.current = false;
  }, [key]);

  /* What has been asked for so far, so a re-read goes only where the page has
     already drawn something. Each holds the key it was asked for, so the next
     issue starts unasked without anything having to clear it. */
  const eventsAskedFor = useRef<string | null>(null);
  /* The trail shown so far, mirrored out of state so a page read can merge
     against what is actually drawn without events in its own dependencies. */
  const eventsShown = useRef<IssueEvent[]>([]);
  useEffect(() => {
    eventsShown.current = events ?? [];
  }, [events]);
  const logAskedFor = useRef<string | null>(null);
  const ambitionReadFor = useRef<string | null>(null);
  /* The issue whose subtree has answered once, and whether a read of it is out. */
  const subtreeHeld = useRef<string | null>(null);
  const subtreeInFlight = useRef(false);

  /* What is under this issue, read apart from the issue: everything that draws
     from it says so itself until it lands. A failure is kept only while there
     is nothing to draw from. */
  const readSubtree = useCallback(() => {
    subtreeInFlight.current = true;
    return searchIssues({ ancestorKey: key })
      .then(
        (loaded) => {
          if (liveKey.current !== key) return;
          subtreeHeld.current = key;
          setSubtree(loaded);
          setSubtreeError(null);
        },
        (err: unknown) => {
          if (liveKey.current === key && subtreeHeld.current !== key) setSubtreeError(message(err));
        },
      )
      .finally(() => {
        subtreeInFlight.current = false;
      });
  }, [key]);

  /* A newly read newest page: merged against what is already shown, through
     refreshEvents, so an older page already read is never dropped. olderMayExist
     is set from this page's own size only while no older page has ever been
     read - once one has, a refresh of the newest page says nothing about what
     is behind it, so it is left alone. Where refreshEvents instead replaced the
     list outright (a gap opened behind a full page), olderRead goes back to
     false, since the older rows that made it true are gone. */
  const applyEventsPage = useCallback((page: IssueEvent[]) => {
    const merged = refreshEvents(eventsShown.current, page, EVENTS_LIMIT);
    if (merged === page) olderRead.current = false;
    if (!olderRead.current) setOlderMayExist(hasOlder(page, EVENTS_LIMIT));
    eventsShown.current = merged;
    setEvents(merged);
  }, []);

  /* History's own newest page, read only once somebody opens it. After that
     every refresh reads it again, through applyEventsPage. Who held the issue
     is read on its own now - see readHeldEvents below. */
  const readEvents = useCallback(() => {
    eventsAskedFor.current = key;
    return getEvents(key).then(
      (loaded) => {
        if (liveKey.current !== key) return;
        applyEventsPage(loaded);
        setEventsError(null);
      },
      (err: unknown) => {
        if (liveKey.current === key) setEventsError(message(err));
      },
    );
  }, [key, applyEventsPage]);

  /* Who held the issue, which only the trail says - heldBy (lib/stall.ts)
     reads the newest `held` event, which History's first page may not reach.
     Read on its own rather than through readEvents, so a held issue costs one
     small page rather than the newest hundred events of every kind. */
  const readHeldEvents = useCallback(() => {
    return getEvents(key, { kind: ['held'], limit: 1 }).then(
      (loaded) => {
        if (liveKey.current === key) setHeldEvents(loaded);
      },
      () => {},
    );
  }, [key]);

  /* "Show older events": the next page behind what is shown, merged under it.
     A failure leaves the list as it was, its sentence beside the button. */
  const readOlderEvents = useCallback(() => {
    const cursor = olderCursor(eventsShown.current);
    if (cursor === null) return;
    setOlderLoading(true);
    setOlderError(null);
    getEvents(key, { before: cursor })
      .then(
        (page) => {
          if (liveKey.current !== key) return;
          const merged = mergeEvents(eventsShown.current, page);
          eventsShown.current = merged;
          setEvents(merged);
          olderRead.current = true;
          setOlderMayExist(hasOlder(page, EVENTS_LIMIT));
        },
        (err: unknown) => {
          if (liveKey.current === key) setOlderError(message(err));
        },
      )
      .finally(() => {
        if (liveKey.current === key) setOlderLoading(false);
      });
  }, [key]);

  /* The meter, read once its place on the page is near enough to be seen. */
  const readWorkLog = useCallback(() => {
    logAskedFor.current = key;
    return getWorkLog(key).then(
      (loaded) => {
        if (liveKey.current !== key) return;
        setWorkLog(loaded);
        setWorkLogError(null);
      },
      (err: unknown) => {
        if (liveKey.current !== key) return;
        setWorkLog(null);
        setWorkLogError(message(err));
      },
    );
  }, [key]);

  /* The six reads only an ambition draws. Each is tolerant: a failure becomes
     that section's own line, never the page's error, which somebody came here
     to read past. Sent for an ambition and for nothing else - a story's page
     has no section for any of them. */
  const readAmbition = useCallback((ambitionKey: string) => {
    ambitionReadFor.current = ambitionKey;
    const tolerant = <T,>(read: Promise<T>, take: (value: T | null, failure: string | null) => void) =>
      read.then(
        (loaded) => {
          if (liveKey.current === ambitionKey) take(loaded, null);
        },
        (err: unknown) => {
          if (liveKey.current === ambitionKey) take(null, message(err));
        },
      );
    return Promise.allSettled([
      tolerant(getIssueCapabilities(ambitionKey), (loaded, failure) => {
        setCapabilities(loaded);
        setCapabilitiesError(failure);
      }),
      tolerant(getAmbitionRow(ambitionKey), (loaded, failure) => {
        setAmbitionRow(loaded);
        setAmbitionRowError(failure);
      }),
      tolerant(getAmbitionProgress(ambitionKey), (loaded, failure) => {
        setAmbitionProgress(loaded);
        setAmbitionProgressError(failure);
      }),
      tolerant(getIssueBudget(ambitionKey), (loaded, failure) => {
        setBudget(loaded);
        setBudgetError(failure);
      }),
      tolerant(getIssuePasses(ambitionKey), (loaded, failure) => {
        setPasses(loaded);
        setPassesError(failure);
      }),
      tolerant(getIssueChanges(ambitionKey), (loaded, failure) => {
        setChanges(loaded);
        setChangesError(failure);
      }),
    ]);
  }, []);

  /* Every read the page is made of, all sent at once, each drawing the moment
     it lands: the issue and its comments do not wait on the board, and
     nothing waits on the slowest. Resolves once every one has settled, so a
     caller that awaits it still means "the page is current".

     The issue, the comments and the two dream lists share the page's error;
     the rest are one card each, so a failure is handed to that card, or
     dropped where a card with no line of its own would only have gone blank.
     What only some pages draw is read only for them: an ambition's own six
     once the issue says it is one, the trail and the meter once asked for. */
  const load = useCallback(async () => {
    const live = () => liveKey.current === key;
    const failed: string[] = [];
    const after: Promise<unknown>[] = [];

    const issued = getIssue(key).then(
      (loaded) => {
        if (!live()) return;
        setIssue(loaded);
        /* Gated on what was read, never on the page's state: `issue` still
           holds the last key's issue until this one lands. */
        if (loaded.type === 'ambition') after.push(readAmbition(key));
        /* Which capabilities the epic could serve: those of the ambition above it, if any, and its project's
           loose ones. Read only for an epic, and a failure of either read is dropped - the other still draws,
           and with neither the section stays the read-only list. */
        after.push(
          servableAbove(loaded).then((servable) => {
            if (live()) setServable(servable);
          }),
        );
      },
      (err: unknown) => {
        if (!live()) return;
        failed.push(message(err));
        setError(message(err));
      },
    );

    const core = <T,>(read: Promise<T>, take: (loaded: T) => void) =>
      read.then(
        (loaded) => {
          if (live()) take(loaded);
        },
        (err: unknown) => {
          if (live()) failed.push(message(err));
        },
      );
    const drawn = Promise.allSettled([
      issued,
      core(getComments(key), setComments),
      core(getIssueDreams(key), setDreams),
      core(getDreams(new URLSearchParams({ remandedFromKey: key, limit: '50' })), (loaded) =>
        setRemandedDreams(loaded.dreams),
      ),
    ]).then(() => {
      if (live()) setError(failed[0] ?? null);
    });

    /* The tolerant reads. A directory that could not be read leaves the
       assignee field disabled with the assignee still drawn on it, which is
       the honest state of "I know whose this is and cannot offer to change
       it"; serves draws nothing until it arrives either way; and a failed
       answered-questions read draws no press rather than an error. */
    const others = Promise.allSettled([
      getStatuses().then(
        (loaded) => {
          if (!live()) return;
          setStatuses(loaded);
          setStatusesError(null);
        },
        (err: unknown) => {
          if (live()) setStatusesError(message(err));
        },
      ),
      getAssignees().then(
        (loaded) => {
          if (live()) setDirectory(loaded);
        },
        () => {
          if (live()) setDirectory(null);
        },
      ),
      getIssuePlan(key).then(
        (loaded) => {
          if (!live()) return;
          setRollup(loaded);
          setRollupError(null);
        },
        (err: unknown) => {
          if (!live()) return;
          setRollup(null);
          setRollupError(message(err));
        },
      ),
      /* What an agent would pick up under this issue. Sent unconditionally
         rather than after the issue arrives and says whether it has children:
         an issue with none has an empty subtree, which the server answers with
         the 204 that means "nothing to do". */
      getNextWorkUnder(key).then(
        (work) => {
          if (live()) setNext({ work, error: null });
        },
        (err: unknown) => {
          if (live()) setNext({ work: null, error: message(err) });
        },
      ),
      getIssueServes(key).then(
        (loaded) => {
          if (live()) setServes(loaded);
        },
        () => {
          if (live()) setServes(null);
        },
      ),
      getIssueQuestions(key, false).then(
        (loaded) => {
          if (live()) setAnswered(loaded);
        },
        () => {
          if (live()) setAnswered([]);
        },
      ),
      readSubtree(),
      eventsAskedFor.current === key ? readEvents() : null,
      logAskedFor.current === key ? readWorkLog() : null,
    ]);

    await Promise.allSettled([drawn, others]);
    await Promise.allSettled(after);
  }, [key, readAmbition, readSubtree, readEvents, readWorkLog]);

  /* A window focus: the two reads another person's work most often changes -
     the issue and its thread - and nothing else. What is under the issue is
     read again only where it never answered, which is the way out of a failed
     read. */
  const readAgain = useCallback(async () => {
    const live = () => liveKey.current === key;
    await Promise.allSettled([
      getIssue(key).then(
        (loaded) => {
          if (!live()) return;
          setIssue(loaded);
          setError(null);
        },
        (err: unknown) => {
          if (live()) setError(message(err));
        },
      ),
      getComments(key).then(
        (loaded) => {
          if (live()) setComments(loaded);
        },
        () => {},
      ),
      subtreeHeld.current === key || subtreeInFlight.current ? null : readSubtree(),
    ]);
  }, [key, readSubtree]);
  /* One refresh in flight, and whether another save asked for one meanwhile. */
  const refreshing = useRef(false);
  const queued = useRef(false);
  const refreshAmbition = useRef(false);

  /* What a write may have changed around the issue: the trail, the comments,
     what is under the issue, the rollup, the next work, the work log and the answered
     questions. The issue itself is already drawn by `drawSaved`, so nothing
     waits on this and a failure is dropped - the old value stays, as the claim
     poll drops a failed read. The reads `load` makes for an issue's type
     (capabilities, passes, budget, serves and the rest) are left to the focus
     read, except an ambition's row and forecast, which a move changes.

     One at a time: a save while one runs sets `queued`, and the running one
     goes round once more when it ends, so any number of saves cost one run. */
  /* A held issue names who held it, which only the trail knows - heldEvents is
     read for it without anybody opening History. */
  const heldHere = issue?.key === key && issue.held;

  const refreshAround = useCallback(
    (ambition: boolean) => {
      refreshAmbition.current = refreshAmbition.current || ambition;
      if (refreshing.current) {
        queued.current = true;
        return;
      }
      refreshing.current = true;
      const run = async () => {
        do {
          queued.current = false;
          const withAmbition = refreshAmbition.current;
          refreshAmbition.current = false;
          const [loadedComments, loadedEvents, loadedHeld, loadedDreams, loadedRemanded, loadedSubtree, loadedRollup, loadedNext, loadedLog, loadedAnswered, loadedRow, loadedForecast, loadedStuck] =
            await Promise.allSettled([
              getComments(key),
              eventsAskedFor.current === key ? getEvents(key) : Promise.reject(new Error('not read')),
              heldHere ? getEvents(key, { kind: ['held'], limit: 1 }) : Promise.reject(new Error('not read')),
              getIssueDreams(key),
              getDreams(new URLSearchParams({ remandedFromKey: key, limit: '50' })),
              searchIssues({ ancestorKey: key }),
              getIssuePlan(key),
              getNextWorkUnder(key),
              logAskedFor.current === key ? getWorkLog(key) : Promise.reject(new Error('not read')),
              getIssueQuestions(key, false),
              withAmbition ? getAmbitionRow(key) : Promise.reject(new Error('not read')),
              withAmbition ? getAmbitionProgress(key) : Promise.reject(new Error('not read')),
              getIssue(key),
            ]);
          if (liveKey.current !== key) return;
          if (loadedStuck.status === 'fulfilled') {
            const stuck = loadedStuck.value.stuck ?? null;
            const splitAskedBy = loadedStuck.value.splitAskedBy ?? null;
            const splitHeld = loadedStuck.value.splitHeld ?? null;
            setIssue((held) =>
              held?.key === key &&
              (held.stuck !== stuck || (held.splitAskedBy ?? null) !== splitAskedBy || (held.splitHeld ?? null) !== splitHeld)
                ? { ...held, stuck, splitAskedBy, splitHeld }
                : held,
            );
          }
          if (loadedComments.status === 'fulfilled') setComments(loadedComments.value);
          if (loadedEvents.status === 'fulfilled') applyEventsPage(loadedEvents.value);
          if (heldHere && loadedHeld.status === 'fulfilled') setHeldEvents(loadedHeld.value);
          if (loadedDreams.status === 'fulfilled') setDreams(loadedDreams.value);
          if (loadedRemanded.status === 'fulfilled') setRemandedDreams(loadedRemanded.value.dreams);
          if (loadedSubtree.status === 'fulfilled') {
            subtreeHeld.current = key;
            setSubtree(loadedSubtree.value);
            setSubtreeError(null);
          }
          if (loadedRollup.status === 'fulfilled') {
            setRollup(loadedRollup.value);
            setRollupError(null);
          }
          if (loadedNext.status === 'fulfilled') setNext({ work: loadedNext.value, error: null });
          if (loadedLog.status === 'fulfilled') {
            setWorkLog(loadedLog.value);
            setWorkLogError(null);
          }
          if (loadedAnswered.status === 'fulfilled') setAnswered(loadedAnswered.value);
          if (withAmbition && loadedRow.status === 'fulfilled') {
            setAmbitionRow(loadedRow.value);
            setAmbitionRowError(null);
          }
          if (withAmbition && loadedForecast.status === 'fulfilled') {
            setAmbitionProgress(loadedForecast.value);
            setAmbitionProgressError(null);
          }
        } while (queued.current);
      };
      void run().finally(() => {
        refreshing.current = false;
      });
    },
    [key, heldHere, applyEventsPage],
  );

  /* Draws what the server answered to a write, at once, and starts the refresh
     of what is around it. The server's answer and never the press: two people
     may press at the same moment, a rule may have bent the value, and a control
     that shows what was assumed is wrong in exactly the cases that matter. A
     good save also ends an old refusal, which `load` does the same way. */
  const drawSaved = useCallback(
    (saved: Issue) => {
      /* A write's answer carries no `stuck`, `splitAskedBy` or `splitHeld`, which only
         the single read says: keep the ones held for this issue, and `refreshAround`
         reads them again. */
      setIssue((held) => {
        if (held?.key !== saved.key) return saved;
        const next = saved.stuck === undefined ? { ...saved, stuck: held.stuck } : saved;
        return saved.splitAskedAt && saved.splitAskedAt === held.splitAskedAt
          ? { ...next, splitAskedBy: held.splitAskedBy, splitHeld: held.splitHeld }
          : next;
      });
      setError(null);
      /* An issue retyped into an ambition has not had the reads one draws from. */
      if (saved.type === 'ambition' && ambitionReadFor.current !== key) void readAmbition(key);
      refreshAround(saved.type === 'ambition');
    },
    [key, readAmbition, refreshAround],
  );

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    const onFocus = () => void readAgain();
    window.addEventListener('focus', onFocus);
    return () => window.removeEventListener('focus', onFocus);
  }, [readAgain]);

  /* Who held the issue, read once on becoming held - see readHeldEvents above. */
  useEffect(() => {
    if (heldHere) void readHeldEvents();
  }, [heldHere, readHeldEvents]);

  /* The work log is read when its place on the page comes near the screen.
     `logEl` is the marker drawn there: state rather than a ref, because the
     marker is not on the page until the issue and the columns have been read. */
  const [logEl, setLogEl] = useState<Element | null>(null);
  const nearLog = useNearViewport(logEl, key);
  useEffect(() => {
    if (nearLog) void readWorkLog();
  }, [nearLog, readWorkLog]);

  /* The one read OmittedRunners' picker and "not a runner" badge draw from.
     They are the same list because a browser person reads every runner
     (RunnersController.GetRunners scoping) - not true of a key, but this page
     is a browser's. Read once on mount, not keyed on `key`: it is not per issue. */
  useEffect(() => {
    getRunners()
      .then((rows) => {
        const names = rows.map((r) => r.name);
        setPickable(names);
        setRunnerNames(names);
      })
      .catch(() => {});
  }, []);

  /* While a claim is held: the issue, every fifteen seconds, so the heartbeat
     `claimHealth` judges is the one the board last saw rather than the one the
     page loaded with - left open, a page would otherwise say "not heard from
     lately" a half lease after it opened, whatever the runner was doing. While
     a message to the agent is also waiting, the comments too, every five
     seconds, so a message reads as read without a reload. This is the one
     thing on this page that polls, for the reason `useRunners` gives for
     polling at all: the state changes on its own and the person is watching
     for the change. It stops when the claim ends (`watchEvery` turns null),
     and while the tab is hidden - and a tab that comes back re-reads at once,
     since its timers were throttled to a stop.

     A failed read is dropped and the next tick tries again: the page already
     says what it knows, and an error line every few seconds would say it
     louder than a message that has not been read yet. */
  /* A marked ticket is watched too, claimed or not: a session answers the mark on its own. */
  const marked = issue?.key === key && !!issue.splitAskedAt;
  const every = watchEvery(comments, issue?.claim ?? null) ?? (marked ? CLAIM_WATCH_MS : null);
  const waiting = watching(comments, issue?.claim ?? null);
  useEffect(() => {
    if (every === null) return;

    const reread = async () => {
      try {
        if (waiting) {
          const [loadedComments, loadedIssue] = await Promise.all([getComments(key), getIssue(key)]);
          setComments(loadedComments);
          setIssue(loadedIssue);
        } else {
          setIssue(await getIssue(key));
        }
      } catch {
        /* The next tick asks again. */
      }
    };
    const refreshIf = () => {
      if (mayRefresh({ visible: document.visibilityState === 'visible', paused: false })) void reread();
    };

    const timer = setInterval(refreshIf, every);
    document.addEventListener('visibilitychange', refreshIf);

    return () => {
      clearInterval(timer);
      document.removeEventListener('visibilitychange', refreshIf);
    };
  }, [key, every, waiting]);

  /* When the mark goes - the split made, declined or taken back - the whole page reads again,
     for the comment, the question and the other half. */
  const markedFor = useRef<string | null>(null);
  useEffect(() => {
    if (marked) {
      markedFor.current = key;
    } else if (markedFor.current === key && issue?.key === key) {
      markedFor.current = null;
      void load();
    }
  }, [marked, issue?.key, key, load]);

  /* Sends what was typed into the Claim panel to the session holding the claim.
     Answers whether it went, so the box is emptied only when it did. */
  const sendMessage = useCallback(
    async (body: string): Promise<boolean> => {
      setMessageSending(true);
      try {
        await addComment(key, { body, kind: 'message' });
        await load();
        return true;
      } catch (err) {
        setError(message(err));
        return false;
      } finally {
        setMessageSending(false);
      }
    },
    [key, load],
  );

  /* Answers whether the patch went through. Every existing caller says
     `void save({ … })` and is unaffected; the one that asks is the status bar,
     because an offer to close a subtree must not follow a move the server
     refused. */
  const save = useCallback(
    async (patch: Parameters<typeof patchIssue>[1]): Promise<boolean> => {
      try {
        drawSaved(await patchIssue(key, patch));
        return true;
      } catch (err) {
        setError(message(err));
        return false;
      }
    },
    [key, drawSaved],
  );

  /* The two the ordinary patch route does not carry. Its own call because it
     is its own endpoint: setting an override is closed to an API key, and that
     refusal is a property of the route rather than of a rule anybody is asked
     to follow. Otherwise exactly `save` - it draws the answer, and a refusal lands in
     `error` above in the server's own words. */
  const savePlaybook = useCallback(
    async (patch: Parameters<typeof patchIssuePlaybook>[1]) => {
      try {
        drawSaved(await patchIssuePlaybook(key, patch));
      } catch (err) {
        setError(message(err));
      }
    },
    [key, drawSaved],
  );

  /* The picks, on their own route: a key may write them only downwards, which
     is that route's rule. Otherwise exactly `savePlaybook`. */
  const savePicks = useCallback(
    async (patch: Parameters<typeof patchIssuePicks>[1]) => {
      try {
        drawSaved(await patchIssuePicks(key, patch));
      } catch (err) {
        setError(message(err));
      }
    },
    [key, drawSaved],
  );

  /* How many of this epic's stories may run at once. Its own call for
     `savePlaybook`'s reason - it is its own endpoint, and writing one is
     closed to an API key - and otherwise exactly `savePlaybook`. */
  const saveWipLimit = useCallback(
    async (limit: string) => {
      try {
        drawSaved(await setWipLimit(key, limit));
      } catch (err) {
        setError(message(err));
      }
    },
    [key, drawSaved],
  );

  /* Who owns it. Its own call for the reason `savePlaybook` is - it is its own
     endpoint, and writing one is closed to an API key - and otherwise exactly
     `save`: it draws the answer at once, so the card and the hint redraw
     together, and a refusal lands in `error` above in
     the server's own words. */
  const saveAssignee = useCallback(
    async (request: AssigneeRequest) => {
      try {
        drawSaved(await setAssignee(key, request));
      } catch (err) {
        setError(message(err));
      }
    },
    [key, drawSaved],
  );

  /* Whether this one goes first. Its own call for the reason `saveAssignee` is -
     its own endpoint, closed to an API key - and otherwise exactly `save`: the
     control draws the server's answer as soon as it comes, rather than the
     assumption that the press worked, and the trail below and the board behind
     this page follow without anything waiting on them. A refusal lands in `error` above in the server's own
     words, and the control goes back to saying what the issue still holds. */
  const savePriority = useCallback(
    async (priority: PriorityOwn) => {
      setPriorityBusy(true);
      try {
        drawSaved(await setPriority(key, priority));
      } catch (err) {
        setError(message(err));
      } finally {
        setPriorityBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* The day to look at a parked ticket again, or none. Its own call, drawn from the server's answer on the
     shape of `savePriority`; a refusal lands in `error` above in the server's own words. */
  const saveLookAgain = useCallback(
    async (on: string | null) => {
      setLookAgainBusy(true);
      try {
        drawSaved(await setLookAgain(key, on));
      } catch (err) {
        setError(message(err));
      } finally {
        setLookAgainBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* A story's own say over whether its tasks share its branch and one pull
     request. Its own call for the reason `savePriority` is, though unlike it
     the write is open to an API key - and otherwise exactly it: the
     control draws the server's answer and the trail follows. */
  const saveOnePr = useCallback(
    async (setting: OnePrSetting) => {
      setOnePrBusy(true);
      try {
        drawSaved(await setOnePr(key, setting));
      } catch (err) {
        setError(message(err));
      } finally {
        setOnePrBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* Saves the release note through the sibling lib call, which never throws -
     its refusal goes to `releaseNoteError`, not the page's own `error`, since
     `ReleaseNote` draws it inside its own section. */
  const saveReleaseNote = useCallback(
    async (note: string): Promise<boolean> => {
      setReleaseNoteError(null);
      const refusal = await writeReleaseNote(key, note);
      if (refusal !== null) {
        setReleaseNoteError(refusal);
        return false;
      }
      await load();
      return true;
    },
    [key, load],
  );

  /* Saves the no-code reason through the sibling lib call, which never throws -
     its refusal goes to `noCodeError`, beside the field, not the page's own
     `error`. */
  const saveNoCode = useCallback(
    async (reason: string): Promise<boolean> => {
      setNoCodeError(null);
      setNoCodeBusy(true);
      try {
        const refusal = await writeNoCode(key, reason);
        if (refusal !== null) {
          setNoCodeError(refusal);
          return false;
        }
        await load();
        return true;
      } finally {
        setNoCodeBusy(false);
      }
    },
    [key, load],
  );

  /* Saves the budget through the sibling lib call, which never throws - its
     refusal goes to `budgetWriteError`, beside the field, not the page's own
     `error`. */
  const saveBudget = useCallback(
    async (draft: string): Promise<boolean> => {
      setBudgetWriteError(null);
      setBudgetBusy(true);
      try {
        const refusal = await writeBudget(key, draft);
        if (refusal !== null) {
          setBudgetWriteError(refusal);
          return false;
        }
        await load();
        return true;
      } finally {
        setBudgetBusy(false);
      }
    },
    [key, load],
  );

  /* Saves what an epic serves through the sibling lib call, which never throws
     - its refusal goes to `servesWriteError`, inside the section, with the
     ticks left as the person left them. */
  const saveServes = useCallback(
    async (ids: number[]): Promise<boolean> => {
      setServesWriteError(null);
      setServesBusy(true);
      try {
        const refusal = await writeServes(key, ids);
        if (refusal !== null) {
          setServesWriteError(refusal);
          return false;
        }
        await load();
        return true;
      } finally {
        setServesBusy(false);
      }
    },
    [key, load],
  );

  /* The approve press given in advance. Its own call for the reason
     `savePriority` is - its own endpoint, closed to an API key - and
     otherwise exactly it. */
  const savePreApproval = useCallback(
    async (level: PreApprovalOwn) => {
      setPreApprovalBusy(true);
      try {
        drawSaved(await setPreApproval(key, level));
      } catch (err) {
        setError(message(err));
      } finally {
        setPreApprovalBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* How far the issue leans on a local model. Its own call for the reason
     `savePreApproval` is - its own endpoint - and otherwise exactly it. */
  const saveLocalModel = useCallback(
    async (level: LocalModel) => {
      setLocalModelBusy(true);
      try {
        drawSaved(await setLocalModel(key, level));
      } catch (err) {
        setError(message(err));
      } finally {
        setLocalModelBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* How far a session may change the title. Its own call for the reason
     `savePreApproval` is - its own endpoint - and otherwise exactly
     `saveLocalModel`. */
  const saveTitleLevel = useCallback(
    async (level: TitleLevel) => {
      setTitleLevelBusy(true);
      try {
        drawSaved(await setTitleLevel(key, level));
      } catch (err) {
        setError(message(err));
      } finally {
        setTitleLevelBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* A ticket's category goes through the ordinary patch route, so there is no
     client function of its own: `save`, with a busy flag so the pill stops
     answering while the press is out. */
  const saveCategory = useCallback(
    async (category: Category) => {
      setCategoryBusy(true);
      try {
        await save({ category });
      } finally {
        setCategoryBusy(false);
      }
    },
    [save],
  );

  /* Who works the issue. Its own call for the reason `savePreApproval` is -
     its own endpoint - and otherwise exactly it. */
  const saveHumanWork = useCallback(
    async (value: HumanWork) => {
      setHumanWorkBusy(true);
      try {
        drawSaved(await setHumanWork(key, value));
      } catch (err) {
        setError(message(err));
      } finally {
        setHumanWorkBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* Whether a person marked the issue for a design session. Its own call for
     the reason `saveHumanWork` is, and otherwise exactly it. */
  const saveDesign = useCallback(
    async (on: boolean) => {
      setDesignBusy(true);
      try {
        drawSaved(await setDesign(key, on));
      } catch (err) {
        setError(message(err));
      } finally {
        setDesignBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* Whether the issue is ticked as the trunk's fix. Its own call for the reason
     `saveDesign` is, and otherwise exactly it. */
  const saveTrunkFix = useCallback(
    async (on: boolean) => {
      setTrunkFixBusy(true);
      try {
        drawSaved(await setTrunkFix(key, on));
      } catch (err) {
        setError(message(err));
      } finally {
        setTrunkFixBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* The own-tags save, the same shape savePreApproval is. */
  const saveRunnerTags = useCallback(
    async (tags: string[]) => {
      setRunnerTagsBusy(true);
      try {
        drawSaved(await setIssueRunnerTags(key, { tags }));
      } catch (err) {
        setError(message(err));
      } finally {
        setRunnerTagsBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* The dangerous-reason save, the same shape saveRunnerTags is. */
  const saveDangerous = useCallback(
    async (reason: string) => {
      setDangerousBusy(true);
      try {
        drawSaved(await setIssueDangerous(key, { reason }));
      } catch (err) {
        setError(message(err));
      } finally {
        setDangerousBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* The human note save: the whole note, as the route replaces it. The API's own sentence is shown where it refuses. */
  const saveHumanNote = useCallback(
    async (note: HumanNoteValue) => {
      setHumanNoteError(null);
      try {
        drawSaved(await setHumanNote(key, note));
      } catch (err) {
        setHumanNoteError(message(err));
      }
    },
    [key, drawSaved],
  );

  /* Lifting one of this issue's own omitted runners, the same shape saveDangerous is. */
  const liftOmission = useCallback(
    async (runner: string) => {
      setOmissionLifting(runner);
      try {
        drawSaved(await liftRunnerOmission(key, runner));
      } catch (err) {
        setError(message(err));
      } finally {
        setOmissionLifting(null);
      }
    },
    [key, drawSaved],
  );

  /* Posting a new omission. Resolves null once added, else the API's refusal
     sentence, so OmittedRunners draws it in place rather than in the page's
     `error`. */
  const addOmission = useCallback(
    async (runner: string, reason: string) => {
      const r = await submitOmission(omitRunner, key, runner, reason);
      if (r.ok) await load();
      return r.ok ? null : r.refusal;
    },
    [key, load],
  );

  /* Resume now or Hold for me - StallPanel's two buttons, both PutHold under
     the one busy flag, the same shape savePreApproval uses. */
  const saveHold = useCallback(
    async (held: boolean) => {
      setStallBusy(true);
      try {
        drawSaved(await setHold(key, held));
      } catch (err) {
        setError(message(err));
      } finally {
        setStallBusy(false);
      }
    },
    [key, drawSaved],
  );

  /* Taking the ticket back off a runner. Its own call for the reason
     `saveAssignee` is - its own endpoint, closed to an API key - and otherwise
     exactly `save`, except that the claim's own answer is nothing (a 204), so the
     issue is read alone and drawn, and the rest follows. A refusal lands in `error` above in the server's
     own words.

     The dialog is shut either way, including on a refusal - the page's error
     line is behind the scrim, and an explanation nobody can read until they
     dismiss the thing covering it is not an explanation. */
  const clearTheClaim = useCallback(async () => {
    setClaimClearing(true);
    try {
      await clearClaim(key);
      const loaded = await getIssue(key);
      drawSaved(loaded);
    } catch (err) {
      setError(message(err));
    } finally {
      setClaimClearing(false);
      setClearingClaim(false);
    }
  }, [key, drawSaved]);

  /* An edge added or taken off. Its own call rather than a field on the patch
     for the reason `savePlaybook` is - it is its own endpoint - and otherwise
     exactly `save`: it draws the answer, and a refusal lands in `error` above in the
     server's own words, which are the sentences naming which rule the edge
     broke. */
  const saveDependency = useCallback(
    async (write: () => Promise<Issue>) => {
      try {
        drawSaved(await write());
      } catch (err) {
        setError(message(err));
      }
    },
    [drawSaved],
  );

  // Handed `load`, so a confirmed cascade re-reads the rollup too and the
  // progress meter counts the children that closed. Declared with the other
  // hooks, above the guards below, because the rules of hooks are an error here.
  const closing = useCloseSubtree(load);

  // The dialog a status-bar press on "to a dream" raises. Reloads on confirm,
  // so the page shows where the dream went; there is no chicklet to raise here.
  const remanding = useRemand(load);

  // The dialog Split raises, on an epic or a ticket the board calls stuck under
  // one. The page reads again once it is made, and the corner says so.
  const { split: raiseSplit } = useIssueConfirmations();
  const splitting = useSplit(
    load,
    useCallback((result) => raiseSplit(splitConfirmation(result)), [raiseSplit]),
    useCallback((asked) => raiseSplit(splitAskedConfirmation(asked)), [raiseSplit]),
  );

  const [takingBack, setTakingBack] = useState(false);
  const takeBackSplit = useCallback(async () => {
    setTakingBack(true);
    try {
      drawSaved(await deleteSplitRequest(key));
    } catch (err) {
      setError(message(err));
    } finally {
      setTakingBack(false);
    }
  }, [key, drawSaved]);

  // The dialog "Pull in" raises, making a todo from this issue. Declared
  // with the other hooks for the same reason remanding is.
  const pullIn = usePullIn();
  const peck = usePeck();

  // The dialog a status-bar press into a full WIP section raises. No
  // `onLeave`: `moveStatus`'s own catch has already re-read the issue before asking.
  const wip = useWipOverride();

  // The second look at a contribution moving into a column that merges pull requests.
  const contributionMove = useMoveConfirmation();

  // The second look at moving the ticked children to one column. The ticks
  // clear once the request has answered and the page has read itself again.
  const bulkMove = useBulkMove(
    () => load(),
    () => setTicked(new Set()),
  );

  /* Declared above the guards, for hook order: the console moves this issue
     through the same two, and registers them below. `onOffer` is the console
     asking about what is under the issue its own way, and with it a refusal is
     the console's to show rather than this page's. `asked` is returned where a
     dialog took the move over. */
  /* `of` is a child's card, from a row of the Progress section: the same moves
     for a key the page holds beneath it. Absent, they act on the page's own issue. */
  const sendStatus = async (
    statusId: number,
    onOffer?: (offer: CloseOffer | null) => void,
    of?: IssueCard,
  ): Promise<MoveResult> => {
    if (!issue || !statuses || subtree === null) return 'moved';
    const targetKey = of?.key ?? key;
    // Computed before the patch, so it is the subtree the operator was looking
    // at when they pressed; asked after it, so a refused move asks nothing.
    const offer = closeOffer(
      subtreeBoard(cardFromIssue(issue, 0), subtree, statuses),
      targetKey,
      of?.statusId ?? issue.statusId,
      statusId,
    );
    try {
      if (of) {
        // The page's own issue did not change, so it is never redrawn from the child.
        await patchIssue(targetKey, { statusId });
        await load();
      } else {
        drawSaved(await patchIssue(key, { statusId }));
      }
      (onOffer ?? closing.ask)(offer);
      // The page's own offer is a dialog that took over: it returns focus itself.
      return !onOffer && offer ? 'asked' : 'moved';
    } catch (err) {
      const refusal = wipRefusal(err);
      if (refusal) {
        if (!of) setIssue(await getIssue(key));
        wip.ask(targetKey, refusal, async () => {
          if (of) {
            await patchIssue(targetKey, overridden({ statusId }));
            await load();
          } else {
            drawSaved(await patchIssue(key, overridden({ statusId })));
          }
        });
        return 'asked';
      }
      if (onOffer) throw err;
      setError(message(err));
      return 'moved';
    }
  };

  const moveStatus = async (
    statusId: number,
    onOffer?: (offer: CloseOffer | null) => void,
    of?: IssueCard,
  ): Promise<MoveResult> => {
    if (!issue || !statuses || subtree === null) return 'moved';
    // `moveBlocked` has already disabled a column that would be refused, so a
    // press that reaches here is one the server will take; a contribution going
    // where its merge happens is asked about first, and Leave it sends nothing.
    const target = statuses.find((s) => s.id === statusId);
    const sentence = target ? confirmMove(target, of ?? issue) : null;
    if (sentence) {
      contributionMove.ask(of?.key ?? key, sentence, async () => {
        await sendStatus(statusId, undefined, of);
      });
      return 'asked';
    }
    return sendStatus(statusId, onOffer, of);
  };

  /* A move from a row of the Progress section. `moving` holds the keys with a move
     out, so a row's pill cannot be pressed twice; `refocus` is the pill to put focus
     on once the row is enabled again - a disabled button drops it, and the row may
     have changed place. A move a dialog took over sets neither: the dialog returns focus. */
  const [moving, setMoving] = useState<ReadonlySet<string>>(new Set());
  const [refocus, setRefocus] = useState<string | null>(null);
  const moveChild = async (card: IssueCard, statusId: number) => {
    setMoving((held) => new Set(held).add(card.key));
    let result: MoveResult = 'asked';
    try {
      result = await moveStatus(statusId, undefined, card);
    } finally {
      setMoving((held) => {
        const next = new Set(held);
        next.delete(card.key);
        return next;
      });
    }
    if (result === 'moved') setRefocus(card.key);
  };
  const remandChild = (card: IssueCard, statusId: number) => {
    if (!statuses || subtree === null || !issue) return;
    remanding.ask(remandOffer(subtreeBoard(cardFromIssue(issue, 0), subtree, statuses), card.key, statusId));
  };

  /* The tab reads the issue's key and title; the key from the address stands
     in while it loads or when it is not found. Cleared on the way out, so
     AppShell puts the scope's title back. */
  const loadedTitle = issue?.title;
  useEffect(() => {
    setPageTitle(issueTitle(key, loadedTitle));
    return () => setPageTitle(null);
  }, [key, loadedTitle, setPageTitle]);

  /* A link that names a control (/issues/KEY#priority) lands on it, once the
     page has drawn: the assistant sends a person here for what only they may press. */
  const drawn = issue !== null && statuses !== null;
  const landedAt = useRef('');
  useEffect(() => {
    if (!drawn || hash.length < 2) return;
    if (hash === '#assignee' && !editingPrimary) {
      setEditingPrimary(true);
      return;
    }
    /* Once for each address: pressing Edit later must not pull the page back. */
    if (landedAt.current === key + hash) return;
    const target = document.getElementById(hash.slice(1));
    /* A comment is drawn once the thread is read, which can be after the page: wait for it. */
    if (hash.startsWith('#comment-')) {
      if (!target) return;
      for (let at = target.closest('details'); at; at = at.parentElement?.closest('details') ?? null) at.open = true;
    }
    landedAt.current = key + hash;
    target?.scrollIntoView({ block: 'center' });
  }, [drawn, hash, key, editingPrimary, comments]);

  const consoleCard = useMemo(() => (issue ? cardFromIssue(issue, 0) : null), [issue]);

  /* The cards for the keys the page already holds, read by key rather than out
     of the board: what this waits on, what waits on it, what it was filed from
     and what it filed, and the epics serving each capability. `capabilities`
     lands after the issue, so the set grows and is read again. */
  const { byKey: relatives } = useBoardCards([
    ...(issue?.dependsOnKeys ?? []),
    /* An ancestor's dependencies, which the human work strip lists and the issue's own do not. */
    ...(issue?.humanWorkState?.waitsOn ?? []),
    ...(issue?.dependentKeys ?? []),
    ...(issue?.filedKeys ?? []),
    ...(issue?.filedFromKey ? [issue.filedFromKey] : []),
    ...(capabilities ?? []).flatMap((capability) => capability.servedBy),
  ]);

  /* Every ancestor, climbed a card at a time, since how many there are is not
     known until the top is reached. */
  const { cards: ancestors } = useOriginAncestors(issue?.parentKey ?? null);

  useConsoleMoves({
    pageKey: key,
    peekedKey: null,
    card: consoleCard,
    statuses: statuses ?? undefined,
    projectsByKey,
    send: (_key, statusId, onOffer) => moveStatus(statusId, onOffer),
    reload: load,
  });

  if (error && !issue) return <p className="text-danger">{error}</p>;
  if (!issue || !statuses) {
    /* Neither list of columns could be read, and the issue is here: say so rather than wait for ever. */
    if (issue && statusesError) return <p className="text-danger">{statusesError}</p>;
    return <p className="text-muted">Loading…</p>;
  }

  const project = projectsByKey.get(issue.projectKey) ?? null;

  // What the dependency picker may not offer: itself, what is above it and what
  // is under it - the cards the page holds of its own line, not the board's.
  const ownLine: IssueCard[] = [cardFromIssue(issue, 0), ...ancestors, ...(subtree ?? [])];

  // What may be filed under this issue, read off the same table the server
  // refuses by - see lib/childTypes.ts. Empty on a task, which is what decides
  // both the composer and, with childKeys, whether the card is drawn at all.
  const filings = childTypes(issue.type);

  // Sitting in a column where the work has stopped - shipped or shelved - so
  // the due chip stops warning. The board follows the same rule for the half of
  // it that it can draw, and for the same reason: a date is only late if
  // somebody is still waiting on the thing.
  const stopped = isSettled(statuses.find((s) => s.id === issue.statusId));

  // Whether an open question on this issue is a record rather than a request:
  // true once the ticket has shipped, in a terminal column, or been deferred.
  // The card tells the two apart by `status.isDeferred`.
  const questionStatus = statuses.find((s) => s.id === issue.statusId);
  const obviated = isObviated(questionStatus);

  async function remove() {
    if (!confirm(deleteQuestion(key))) return;
    try {
      await deleteIssue(key);
      void navigate('/');
    } catch (err) {
      setError(message(err));
    }
  }

  return (
    <div className="hatch-issue-page">
      {issue.type === 'ambition' && <AmbitionCrumb title={issue.title} scopeKeys={scope.keys} />}

      <PageHeader
        title={<InlineTitle issue={issue} onSave={(title) => void save({ title })} />}
        description={<IssueSubheader issue={issue} project={project} stopped={stopped} />}
        actions={
          <IssueActions peck={peck} onPullIn={() => pullIn.start(issue.key, issue.title)} onDelete={() => void remove()} />
        }
      />

      {/* A block beside the subheader, which sits inside a <p>. */}
      <ParkedLine key={issue.key} card={issue} onLookAgain={(on) => void saveLookAgain(on)} busy={lookAgainBusy} />
      {/* From history, so it stays once the ticket is closed and no longer parked. */}
      <SplitLineageLines lineage={issue.splitLineage} />
      <SplitAskedLine
        issue={issue}
        busy={takingBack}
        onTakeBack={directory?.me?.kind === 'person' ? () => void takeBackSplit() : undefined}
      />

      <IssueScopeNotice projectKey={issue.projectKey} />

      {error && <p className="text-danger">{error}</p>}

      {/* Above everything the page lets you change, because it is the one thing
          on it that something else is waiting for. An issue holding an
          unanswered question is not dispatched at all - see WorkController - so
          until this card is empty the ticket does not move. And deliberately
          not an IssueSection: collapsing this would let a reader hide the
          thing that's stopping the ticket. */}
      <Waiting issueKey={key} questions={openQuestions(comments).map((t) => fromComment(t.question))} pictures={ticketPictures(issue.specification, issue.description)} obviated={obviated} deferred={questionStatus?.isDeferred} onAnswered={() => void load()} onLeveled={() => void load()} onError={setError} parked={!!issue.parked} lookBacks={new Set(answered.filter((q) => q.lookBack).map((q) => q.id))} onNotNow={(q) => splitting.ask({ ...notNowAsk(key, q), marked: !!issue.splitAskedAt })} />

      {/* Beside Waiting and for the same reason: something else is acting on
          this ticket right now, and that is worth knowing before pressing
          anything below. Draws nothing on the overwhelming majority of pages.
          And deliberately not an IssueSection: collapsing this would let a
          reader hide that somebody is working on it right now. */}
      <ClaimPanel
        issueKey={key}
        claim={issue.claim}
        messages={claimMessages(comments, issue.claim)}
        sending={messageSending}
        onSend={sendMessage}
        onClear={() => setClearingClaim(true)}
      />

      {/* Beside ClaimPanel, and for the same stated reason: a fact about the
          ticket that something else is or is not about to act on it. Draws
          nothing on the overwhelming majority of pages. */}
      <StallPanel
        issue={issue}
        heldBy={heldBy(heldEvents)}
        directory={directory}
        busy={stallBusy}
        onResume={() => void saveHold(false)}
        onHold={() => void saveHold(true)}
      />

      <ClearClaimDialog
        issueKey={key}
        claim={clearingClaim ? issue.claim : null}
        busy={claimClearing}
        onConfirm={() => void clearTheClaim()}
        onClose={() => setClearingClaim(false)}
      />

      {/* Beside Waiting, ClaimPanel and StallPanel, and for the same reason:
          where the work is going next is a fact about the ticket, and it is
          worth knowing before pressing anything below. Draws nothing on a page
          with no open human work beneath it. Deliberately not an
          IssueSection: folding it would let a reader hide what the ticket is
          waiting on. */}
      <NeedsSubtree cards={subtree} error={subtreeError} id="human-work" title="Human work" quiet when={subtreeError === null}>
        {(below) => <HumanWorkAtop cards={below} statuses={statuses} issueKey={key} scopeKeys={scope.keys} />}
      </NeedsSubtree>

      {/* Whether a person can do this now, or what it waits on. Draws nothing
          unless the ticket is open human work, and is not an IssueSection for
          the same reason as the blocks around it. */}
      <HumanWorkStrip
        subject={issue}
        cards={relatives}
        statuses={statuses}
        dependsOnKeys={issue.dependsOnKeys}
      />

      {/* Not an IssueSection either, the same reason as Waiting and ClaimPanel
          above it: the column this ticket is in right now is not content to
          be folded away. */}
      <IssueStatusBar
        issue={issue}
        statuses={statuses}
        directory={directory}
        canApprove={project?.canApprove ?? false}
        priorityBusy={priorityBusy}
        preApprovalBusy={preApprovalBusy}
        localModelBusy={localModelBusy}
        humanWorkBusy={humanWorkBusy}
        designBusy={designBusy}
        trunkFixBusy={trunkFixBusy}
        titleLevelBusy={titleLevelBusy}
        categoryBusy={categoryBusy}
        onMove={(statusId) => void moveStatus(statusId)}
        onRemand={(statusId) => {
          if (subtree !== null) remanding.ask(remandOffer(subtreeBoard(cardFromIssue(issue, 0), subtree, statuses), key, statusId));
        }}
        onSplit={() => splitting.ask({ key, marked: !!issue.splitAskedAt })}
        blocked={(status) =>
          subtree !== null ? moveBlocked(status, project, issue) : 'What is under this issue is still loading.'
        }
        onPriority={(priority) => void savePriority(priority)}
        onPreApproval={(level) => void savePreApproval(level)}
        onLocalModel={(level) => void saveLocalModel(level)}
        onHumanWork={(value) => void saveHumanWork(value)}
        onDesign={(on) => void saveDesign(on)}
        onTrunkFix={(on) => void saveTrunkFix(on)}
        onTitleLevel={(level) => void saveTitleLevel(level)}
        onCategory={(category) => void saveCategory(category)}
      />

      {/* Under the status bar, where who works the ticket is set: what a person will do is a fact about the ticket
          beside it. Drawn while the ticket is human work, or once it carries a note - a note stays when the ticket
          stops being human work. */}
      {(issue.humanWork === 'human' || issue.humanNote != null) && (
        <HumanNote note={issue.humanNote} error={humanNoteError} onSave={(note) => void saveHumanNote(note)} />
      )}

      <Card>
        <div className="hatch-section-head">
          <h2 className="hatch-section-title">Details</h2>
          <div className="hatch-section-actions">
            <Button onClick={() => setEditingPrimary(!editingPrimary)}>{editingPrimary ? 'Done' : 'Edit'}</Button>
          </div>
        </div>

        {!editingPrimary && <IssueFacts issue={issue} project={project} stopped={stopped} />}

        {editingPrimary && (
        <div className="hatch-issue-controls">
          <Field label="Type" as="div">
            <TypeControl issueKey={issue.key} type={issue.type} onChange={(type) => void save({ type })} />
          </Field>

          {/* `as="div"` for the reason the fields below it are - `ProjectMark`'s
              own `role="img" aria-label=...` would otherwise be folded into a
              <label>'s accessible name. */}
          <Field label="Project" as="div">
            <span className="hatch-issue-project">
              <ProjectMark
                size="sm"
                letters={project?.key ?? issue.projectKey}
                color={project?.color ?? null}
                icon={project?.icon ?? null}
                logoUrl={project ? projectLogoUrl(project) : null}
                title={project?.name ?? issue.projectKey}
              />
              {project?.name ?? issue.projectKey}
            </span>
            {directory?.me?.kind === 'person' && hasMultipleProjects(projects) && (
              <button type="button" className="hatch-issue-move-project" onClick={() => move.open(issue)}>
                Move…
              </button>
            )}
          </Field>

          {/* `as="div"`: Field wraps its children in a <label> for implicit
              association, and text inside a label joins the control's
              accessible name - with the popup inside it, the whole candidate
              list would be read out as the name of this control. The picker
              carries its own aria-label instead, which is why `label` is
              passed twice. The hint is unaffected: Field already draws it
              outside the label, for the same reason.

              The clear is still the empty string the API reads as "no parent"
              - see IssuePatchRequest - now the `— none —` row rather than an
              empty <option>. `save` is handed over rather than wrapped in
              `void`: the picker awaits it to know when the press is over, and
              `save` catches its own rejection and puts the server's sentence
              in `error` above. */}
          {LEGAL_PARENT_TYPES[issue.type].length > 0 && (
            <Field label="Parent" as="div" hint={parentHint(issue.type)}>
              <IssuePicker
                label="Parent"
                value={issue.parentKey}
                candidates={[]}
                emptyMessage={parentEmptyMessage(issue.projectKey, issue.type)}
                homeProject={issue.projectKey}
                lookup={{ projectIds: [], accept: parentLookupFilter(issue.type, issue.key) }}
                onChange={(parentKey) => save({ parentKey })}
              />
            </Field>
          )}

          {/* `as="div"` for the reason the Parent field is - see there. Set
              here, read in its own section below (FiledSection) - this is
              provenance only, so there is nothing for it to order or block. */}
          <Field
            label="Filed from"
            as="div"
            hint="Provenance only - it holds nothing, orders nothing and blocks nothing."
          >
            <IssuePicker
              label="Filed from"
              value={issue.filedFromKey ?? null}
              candidates={[]}
              emptyMessage="Type a key, a number or title words to find an issue."
              lookup={{ projectIds: [], accept: filedFromLookupFilter(issue.key) }}
              onChange={(filedFromKey) => save({ filedFromKey })}
            />
          </Field>

          {/* `as="div"` for the reason the Parent field is - see there: a
              <label> wrapping a control with text in it swallows the
              accessible name, and the field carries its own aria-label. */}
          <Field label={<span id="assignee">Assignee</span>} as="div" hint={assigneeHint(issue.assignee)}>
            <AssigneeField
              assignee={issue.assignee}
              directory={directory}
              onChange={(request) => void saveAssignee(request)}
            />
          </Field>

          <IssueRunnerTagsOwnField tags={issue.runnerTagsOwn} busy={runnerTagsBusy} onSave={(tags) => void saveRunnerTags(tags)} />
          <RunnerTagsInherited from={issue.runnerTagsFrom} />

          <DangerousOwnField reason={issue.dangerousOwn} busy={dangerousBusy} onSave={(reason) => void saveDangerous(reason)} />
          <DangerousInherited from={issue.dangerousFrom} reason={issue.dangerous} />
          <NoCodeField noCode={issue.noCode ?? null} busy={noCodeBusy} error={noCodeError} onSave={saveNoCode} />

          <OmittedRunners
            omissions={issue.omittedRunners}
            runnerNames={runnerNames}
            pickable={pickable}
            liftingRunner={omissionLifting}
            onLift={(runner) => void liftOmission(runner)}
            onAdd={addOmission}
          />

          {/* A story or a bug answers for its tasks, so it gets the control; a task under
              one that shares a pull request says so, since "why is there no PR
              on this" is the question that value answers. Anything else has no
              story or bug to share with and shows nothing. */}
          {(issue.type === 'story' || issue.type === 'bug') && (
            <Field
              label="One pull request"
              as="div"
              hint={`Whether this ${issue.type}'s tasks share its branch and open one pull request, merged once, instead of one each. Locked once any task under it has started: work begun on one branch cannot be moved onto the other.`}
            >
              <OnePrControl issue={issue} busy={onePrBusy} onChange={(setting) => void saveOnePr(setting)} />
            </Field>
          )}
          {issue.type !== 'story' && issue.type !== 'bug' && issue.onePr && (
            <Field label="One pull request" as="div" hint="This task shares its parent's branch; the parent opens the one pull request.">
              <span className="hatch-one-pr-said on">{onePrSaid(issue)}</span>
            </Field>
          )}

          <MomentField
            label="Ready"
            hint="Folded off the board until this day."
            value={issue.readyAt}
            onChange={(readyAt) => void save({ readyAt })}
          />

          <MomentField
            label="Due"
            hint="A past date is fine - nothing here argues with one."
            value={issue.dueAt}
            onChange={(dueAt) => void save({ dueAt })}
          />

          <PullRequestField
            url={issue.pullRequestUrl}
            onSave={(pullRequestUrl) => void save({ pullRequestUrl })}
          />

          {/* The playbook for a transition prices every ticket that makes it.
              These two say this one is different, and they beat every playbook
              that could speak for it - not one transition's worth. `— playbook —`
              is the empty string the route reads as "clear it", and is where
              every issue on the board starts.

              Drawn from the constants the Playbooks page draws from, so what an
              issue may be set to and what a playbook may be set to cannot drift
              apart. A pinned id somebody set through the API is
              offered back rather than swapped for an alias - that is Choice's
              own doing. */}
          {project?.repoSourced && <p className="text-muted">{repoSourcedOverrideHint(project)}</p>}

          <Field label="Model" hint="What an agent dispatched for this issue runs on. A pinned id picks which agent runs it.">
            <Choice
              value={issue.modelOverride ?? ''}
              options={PLAYBOOK_MODELS}
              placeholder="— playbook —"
              onChange={(model) => void savePlaybook({ model })}
            />
          </Field>

          <Field label="Effort" hint="How hard it thinks. Empty means the playbook decides.">
            <Choice
              value={issue.effortOverride ?? ''}
              options={PLAYBOOK_EFFORTS}
              placeholder="— playbook —"
              onChange={(effort) => void savePlaybook({ effort })}
            />
          </Field>

          {/* Picks only lower what the playbook's row says, one per kind of
              move; the overrides above beat them. `as="div"` because each
              holds two selects, which name themselves. */}
          {(['planning', 'coding'] as const).map((side) => {
            const title = side === 'planning' ? 'Planning' : 'Coding';
            const by = issue[`${side}PickBy`];
            return (
              <Field
                key={side}
                as="div"
                label={`${title} pick`}
                hint={`Lowers the playbook's model and effort on ${side} moves; never raises.${by ? ` Set by ${by}.` : ''}`}
              >
                <Choice
                  label={`${title} pick model`}
                  value={issue[`${side}Model`] ?? ''}
                  options={PICK_MODELS}
                  placeholder="— playbook —"
                  onChange={(model) => void savePicks({ [`${side}Model`]: model })}
                />
                <Choice
                  label={`${title} pick effort`}
                  value={issue[`${side}Effort`] ?? ''}
                  options={PLAYBOOK_EFFORTS}
                  placeholder="— playbook —"
                  onChange={(effort) => void savePicks({ [`${side}Effort`]: effort })}
                />
              </Field>
            );
          })}

          {/* Epics, reflections and work tickets with children only - every other type's page draws nothing
              here. Retyping one to something else leaves the value in place,
              unread. */}
          {runsChildren(issue.type, issue.childKeys.length > 0 || !!issue.childBeyondScope) && (
            <WipLimitField type={issue.type} limit={issue.wipLimit} onSetLimit={(limit) => void saveWipLimit(limit)} />
          )}
        </div>
        )}
      </Card>

      {/* An ambition's own words come before everything the rest of this page
          counts about it - see HA-2844. Its header card carries the same
          stage HA-2843 computed for the Ambitions row, read narrowed to this
          key, so the two can never disagree. */}
      {issue.type === 'ambition' && (
        <AmbitionHeader
          issue={issue}
          row={ambitionRow}
          rowError={ambitionRowError}
          project={project}
          passCount={passes ? passes.length : null}
          onSetLimit={(limit) => void saveWipLimit(limit)}
          onMoved={() => void load()}
        />
      )}

      <AmbitionProgressSection
        issue={issue}
        statuses={statuses}
        progress={ambitionProgress}
        error={ambitionProgressError}
      />

      {issue.type === 'ambition' && <Texts issue={issue} onSave={(which, next) => save(textPatch(which, next))} />}

      {/* Drawn where something may be filed under this issue, and where
          something already is. The second arm is not redundant: a retype does
          not re-check what already hangs below (StageEditAsync), so an epic
          with stories can be turned into a task, and that card must keep its
          list.

          Inside it, the meter and the list are gated on childKeys, which
          arrived with the issue, rather than on the rollup: the card's shape is
          settled on the first paint instead of rearranging itself under the
          reader a moment later. A task's meter, and an epic nobody has put
          anything under, could read 0% or 100% and nothing else - which says
          less than the status band already above it.

          It sits above the dependency chain and the description: an issue's
          children are the work, so "what is this made of" is read before
          "what is it waiting on". */}
      {issue.type === 'ambition' && (
        <Capabilities
          issue={issue}
          cards={relatives}
          statuses={statuses}
          capabilities={capabilities}
          error={capabilitiesError}
          canEdit={homeCardApplies(me)}
          running={issue.statusId === implementation(statuses)?.id}
          specification={issue.specification}
          shapingColumn={ambitionRow?.shapingStatusName ?? null}
          onChanged={load}
        />
      )}

      <Budget
        issue={issue}
        budget={budget}
        error={budgetError}
        capabilities={capabilities}
        busy={budgetBusy}
        writeError={budgetWriteError}
        onSave={saveBudget}
      />

      <LatestChange issue={issue} statuses={statuses} changes={changes} error={changesError} onDecided={load} />

      <EpicsInFlight
        issue={issue}
        rollup={rollup}
        error={rollupError}
        capabilities={capabilities}
        statuses={statuses}
      />

      <Passes issue={issue} passes={passes} error={passesError} />

      <NeedsSubtree
        cards={subtree}
        error={subtreeError}
        id="progress"
        domId="progress"
        title={issue.type === 'ambition' ? 'Epics' : 'Progress'}
        when={filings.length > 0 || issue.childKeys.length > 0}
      >
        {(below) => (
          <Progress
            rollup={rollup}
            error={rollupError}
            statuses={statuses}
            cards={below}
            next={next}
            hasChildren={issue.childKeys.length > 0}
            projectId={issue.projectId}
            project={project}
            parentKey={issue.key}
            parentType={issue.type}
            onFiled={() => void load()}
            moves={{
              projectsByKey,
              moving,
              refocus,
              onRefocused: () => setRefocus(null),
              onMove: (card, statusId) => void moveChild(card, statusId),
              onRemand: remandChild,
            }}
            bulk={{
              selecting,
              onSelecting: (on) => {
                setSelecting(on);
                setTicked(new Set());
                bulkMove.clearOutcome();
              },
              ticked,
              onTicked: setTicked,
              onMove: (cards, statusId) =>
                bulkMove.ask(
                  cards.map((card) => card.key),
                  statusId,
                ),
              outcome: bulkMove.outcome,
            }}
          />
        )}
      </NeedsSubtree>

      <Serves
        issue={issue}
        serves={serves}
        servable={servable}
        canEdit={directory?.me?.kind === 'person'}
        busy={servesBusy}
        writeError={servesWriteError}
        onSave={saveServes}
      />

      <OriginSection issue={issue} ancestors={ancestors} />

      <FiledForLine issue={issue} />

      <FiledSection issue={issue} cards={relatives} statuses={statuses} />

      <TodosSection todos={issue.todos ?? []} />

      <Dependencies
        issue={issue}
        cards={relatives}
        statuses={statuses}
        ownLine={ownLine}
        onAdd={(dependsOnKey) => saveDependency(() => addDependency(key, { dependsOnKey }))}
        onRemove={(dependsOnKey) => saveDependency(() => removeDependency(key, dependsOnKey))}
      />

      <DreamsDrawnOn dreams={dreams} issueKey={issue.key} />

      <DreamsRemandedTo
        dreams={remandedDreams}
        issue={issue}
        deferred={statuses.find((s) => s.id === issue.statusId)?.isDeferred ?? false}
      />

      {issue.type !== 'ambition' && <Texts issue={issue} onSave={(which, next) => save(textPatch(which, next))} />}

      <ReleaseNote issue={issue} onSave={saveReleaseNote} error={releaseNoteError} />

      <Comments
        issueKey={key}
        comments={comments}
        answered={answered}
        claim={issue.claim}
        onAdded={() => void load()}
        onError={setError}
      />

      {/* Between the thread and the trail, and visibly part of neither: a
          comment is somebody talking, an event is something happening, and this
          is the meter. */}
      {/* Drawn where the work log goes and takes no room of its own: a reading
          of where that place is, for `useNearViewport`, so the meter is read as
          it nears the screen and never for a page nobody scrolls. The negative
          margin takes back the gap a page of children puts beside any child. */}
      <div ref={setLogEl} aria-hidden="true" style={{ height: 0, marginBottom: 'calc(-1 * var(--sp-5))' }} />
      <WorkLog log={workLog} error={workLogError} statuses={statuses} />

      <EventTrail
        events={events}
        error={eventsError}
        onOpened={readEvents}
        olderMayExist={olderMayExist}
        olderLoading={olderLoading}
        olderError={olderError}
        onOlder={readOlderEvents}
      />

      <CloseSubtreeDialog
        offer={closing.offer}
        busy={closing.busy}
        error={closing.error}
        failures={closing.failures}
        onConfirm={closing.confirm}
        onClose={closing.close}
      />

      <RemandDialog
        offer={remanding.offer}
        busy={remanding.busy}
        error={remanding.error}
        onChoose={remanding.choose}
        onConfirm={remanding.confirm}
        onClose={remanding.close}
      />

      <SplitDialog split={splitting} deferred={deferredNames(statuses)} canAsk={directory?.me?.kind === 'person'} />

      <PullInDialog issueKey={issue.key} pullIn={pullIn} />

      <WipOverrideDialog
        asking={wip.asking}
        busy={wip.busy}
        error={wip.error}
        onConfirm={wip.confirm}
        onClose={wip.close}
      />

      <ContributionMoveDialog
        asking={contributionMove.asking}
        busy={contributionMove.busy}
        error={contributionMove.error}
        onConfirm={contributionMove.confirm}
        onClose={contributionMove.close}
      />

      <BulkMoveDialogFor
        asking={bulkMove.asking}
        listed={rollup?.children.map((child) => child.issue) ?? []}
        cards={subtree ?? []}
        statuses={statuses}
        busy={bulkMove.busy}
        error={bulkMove.error}
        onConfirm={bulkMove.confirm}
        onClose={bulkMove.close}
      />

      <MoveProjectDialog move={move} projects={projects} />
    </div>
  );
}

/**
 * The page header's row of buttons. Pull in is drawn only with Peck on - off,
 * the board has no queue of its own to add the todo to, and a key pulling it
 * open with no Peck is sent nowhere useful.
 */
export function IssueActions({
  peck,
  onPullIn,
  onDelete,
}: {
  peck: boolean;
  onPullIn: () => void;
  onDelete: () => void;
}) {
  return (
    <>
      {peck && <Button onClick={onPullIn}>Pull in</Button>}
      <Button variant="danger" onClick={onDelete}>
        Delete
      </Button>
    </>
  );
}

/** Which area and level a climb filed this issue for, the area's name opening its row on Readiness. Drawn apart from
    `FiledSection`: a climb files from no issue, so that section draws nothing for these. */
export function FiledForLine({ issue }: { issue: Issue }) {
  const climb = issue.climbLevel;
  if (!climb) return null;

  return (
    <p className="hatch-issue-filed-for">
      Filed for <Link to={`/portfolio?area=${climb.areaId}`}>{climb.areaName}</Link>, TRL {climb.level} ({climb.levelName})
    </p>
  );
}

/**
 * Provenance in both directions: the issue this one was filed from, and the
 * issues filed from it. Read-only - the picker that sets `filedFromKey` is
 * the Details edit view above, not here.
 *
 * Omitted entirely when there is neither a source nor anything filed, the
 * same way `Progress` is omitted when there is nothing to show.
 */
export function FiledSection({
  issue,
  cards,
  statuses,
}: {
  issue: Issue;
  cards: Map<string, IssueCard>;
  statuses: Status[];
}) {
  const filedKeys = issue.filedKeys ?? [];

  const pitchId = issue.pitchId ?? null;
  if (!issue.filedFromKey && pitchId === null && filedKeys.length === 0) return null;

  return (
    <>
      <IssueSection id="filed-from" title="Filed from">
        {issue.filedFromKey ? (
          <ul className="hatch-progress-list">
            <DependencyRow issueKey={issue.filedFromKey} cards={cards} statuses={statuses} />
          </ul>
        ) : (
          pitchId === null && <p className="text-muted">&mdash;</p>
        )}
        {pitchId !== null && (
          <p>
            From <Link to={pitchPath(pitchId)}>pitch {pitchId}</Link>
          </p>
        )}
      </IssueSection>

      <IssueSection id="filed" title="Filed" count={filedKeys.length}>
        {filedKeys.length === 0 ? (
          <p className="text-muted">&mdash;</p>
        ) : (
          <ul className="hatch-progress-list">
            {filedKeys.map((key) => (
              <DependencyRow key={key} issueKey={key} cards={cards} statuses={statuses} />
            ))}
          </ul>
        )}
      </IssueSection>
    </>
  );
}

/**
 * The todos tied to this issue, in the lists the reader is in: pulled in from
 * it, filed it, or waiting on it. Read only - a row opens its todo in Peck and
 * nothing here changes anything.
 *
 * Drawn only when the read has any. The API answers with none while Peck is
 * off and none for a reader outside every list, so this does not ask `usePeck`
 * again: one source of truth is enough.
 *
 * A plain `<a href>`, not a router link, as PullInDialog does: Peck is a
 * separate app served beside the board.
 */
export function TodosSection({ todos }: { todos: LinkedTodo[] }) {
  if (todos.length === 0) return null;

  return (
    <IssueSection id="todos" domId="todos" title="Todos" count={todos.length}>
      <ul className="hatch-progress-list">
        {todos.map((todo) => (
          <li key={todo.key} className="hatch-progress-row">
            <a href={peckTodoHref(todo.listKey, todo.key)} className="hatch-plan-key">
              {todo.key}
            </a>
            <span className="hatch-progress-title">{todo.title}</span>
            <span className="text-muted">{todo.listName}</span>
            <span className="text-muted">{todo.state}</span>
            <span className="text-muted">{todo.links.map(linkWords).join('; ')}</span>
          </li>
        ))}
      </ul>
    </IssueSection>
  );
}

/**
 * What this issue waits on, and what waits on it.
 *
 * Two lists of the same edges read from the two ends. Only the first is
 * editable here, because an edge is owned by the issue that waits: taking one
 * off from the blocker's page would be one issue deciding another issue's
 * order.
 *
 * A dependency gates one thing - the move into the column where the code gets
 * written - and gates it until the issue it names is in a terminal column. So
 * a blocker sitting in review still blocks, which is why each row wears the
 * column it is in: that pill is the answer to "why is this still waiting".
 */
export function Dependencies({
  issue,
  cards,
  statuses,
  ownLine,
  onAdd,
  onRemove,
}: {
  issue: Issue;
  cards: Map<string, IssueCard>;
  statuses: Status[];
  /** The cards of this issue's own line - itself, what is above it and what is
      under it - which say what it may not be made to wait on. */
  ownLine: IssueCard[];
  onAdd: (dependsOnKey: string) => Promise<unknown>;
  onRemove: (dependsOnKey: string) => Promise<unknown>;
}) {
  // Unscoped: an edge may cross a project where a parent may not, so the
  // lookup is asked about every project rather than the issue's own.
  const accept = dependencyLookupFilter(ownLine, issue.key, issue.dependsOnKeys);

  return (
    <>
      <IssueSection id="depends-on" domId="depends-on" title="Depends on" count={issue.dependsOnKeys.length}>
        <p className="hatch-section-hint text-muted">
          Done before this is implemented. Everything to the left of that still moves.
        </p>

        {issue.dependsOnKeys.length === 0 && !issue.dependsOnBeyondScope ? (
          <p className="text-muted">&mdash;</p>
        ) : (
          <ul className="hatch-progress-list">
            {issue.dependsOnKeys.map((key) => (
              <DependencyRow key={key} issueKey={key} cards={cards} statuses={statuses} onRemove={onRemove} />
            ))}
            {/* An edge the server withheld: no key, no link, no Remove, since taking an edge off needs its key. */}
            {issue.dependsOnBeyondScope && (
              <li className="hatch-progress-row hatch-depends-beyond text-muted">
                Waits on an issue in a project outside your scope
              </li>
            )}
          </ul>
        )}

        {/* `as="div"` for the reason the Parent field is - see there. `allowNone`
            off and a placeholder in its place: taking a row here adds an edge
            rather than replacing the one value a field holds, so there is
            nothing for a clear row to clear, and removing is the button on the
            row itself. */}
        <div className="hatch-depends-add">
          <Field label="Add a dependency" as="div">
            <IssuePicker
              label="Add a dependency"
              value={null}
              allowNone={false}
              placeholder="Add a dependency…"
              candidates={[]}
              emptyMessage="Type a key, a number or title words to find an issue."
              lookup={{ projectIds: [], accept }}
              onChange={onAdd}
            />
          </Field>
        </div>
      </IssueSection>

      <IssueSection id="blocks" title="Blocks" count={issue.dependentKeys.length}>
        <p className="hatch-section-hint text-muted">
          Waiting on this one. Taken off from their own pages &mdash; an edge belongs to the issue that
          waits.
        </p>

        {issue.dependentKeys.length === 0 ? (
          <p className="text-muted">&mdash;</p>
        ) : (
          <ul className="hatch-progress-list">
            {issue.dependentKeys.map((key) => (
              <DependencyRow key={key} issueKey={key} cards={cards} statuses={statuses} />
            ))}
          </ul>
        )}
      </IssueSection>
    </>
  );
}

function DreamsDrawnOn({ dreams, issueKey }: { dreams: Dream[]; issueKey: string }) {
  if (dreams.length === 0) return null; // drawn only when there are rows - no empty 'Drew on' section
  return (
    <IssueSection id="drew-on" title="Drew on" count={dreams.length}>
      <ul className="hatch-progress-list">
        {dreams.map((dream) => (
          <li key={dream.id} className="hatch-progress-row">
            <Link to={`/dreams?issue=${issueKey}`}>{firstLine(dream.body)}</Link>
          </li>
        ))}
      </ul>
    </IssueSection>
  );
}

/** The dream this issue's tree was shelved to, when `GET /api/dreams` finds
    one for it under `remandedFromKey`. Drawn whether the issue is still
    deferred or has come back onto a lane - `deferred` says which, and the
    sentence changes with it rather than the section disappearing. Omitted
    entirely when no dream was remanded from this issue. */
function DreamsRemandedTo({ dreams, issue, deferred }: { dreams: Dream[]; issue: Issue; deferred: boolean }) {
  if (dreams.length === 0) return null;

  const now = new Date();

  return (
    <IssueSection id="remanded-to" title="Remanded to a dream" count={dreams.length}>
      <ul className="hatch-progress-list">
        {dreams.map((dream) => {
          const root = dream.remandedFrom[0];
          return (
            <li key={dream.id} className="hatch-progress-row">
              <Link to={`/dreams?remandedFrom=${issue.key}`}>{firstLine(dream.body)}</Link>
              <span className="text-muted" title={new Date(dream.createdAt).toLocaleString()}>
                remanded {agoPhrase(dream.createdAt, now)} by {dream.author}
              </span>
              {root !== issue.key && (
                <span className="text-muted">
                  remanded with <Link to={`/issues/${root}`}>{root}</Link>
                </span>
              )}
              <span className="text-muted">{deferred ? 'It is still in a deferred column.' : 'It is back on the board.'}</span>
            </li>
          );
        })}
      </ul>
    </IssueSection>
  );
}

/** What an epic could serve: the capabilities of the ambition it hangs
    beneath, if any, and those of its project that no ambition drives. */
export interface ServableCapabilities {
  /** The ambition above the epic; null where it hangs beneath none. */
  ambitionKey: string | null;
  capabilities: Capability[];
  loose: LooseCapability[];
}

/** What `Serves` may offer for `issue`: its ambition's capabilities and its
    project's loose ones, or null off anything but an epic and where there is
    neither. The two reads fail on their own - one failing leaves the other. */
async function servableAbove(issue: Issue | null): Promise<ServableCapabilities | null> {
  if (!issue || issue.type !== 'epic') return null;

  let ambitionKey: string | null = null;
  let capabilities: Capability[] = [];
  if (issue.parentKey) {
    try {
      ambitionKey = await findAmbitionAbove(issue);
      if (ambitionKey) capabilities = await getIssueCapabilities(ambitionKey);
    } catch {
      ambitionKey = null;
      capabilities = [];
    }
  }

  let loose: LooseCapability[] = [];
  try {
    loose = await getLooseCapabilities(issue.projectId);
  } catch {
    loose = [];
  }

  if (!ambitionKey && loose.length === 0) return null;

  return { ambitionKey, capabilities, loose };
}

/**
 * What an epic serves: each capability it was filed to further, with the
 * ambition it belongs to and whether that capability holds.
 *
 * A person reads it as a list of tick boxes, one per capability of the
 * ambition above the epic, then one per loose capability of its project under
 * their own heading, and Save replaces the whole set at once - so an
 * epic filed by hand can be said to serve something without the CLI. Anybody
 * else reads the list as it is. Omitted entirely off any type but an epic, and
 * off an epic that serves nothing unless a person could tick something.
 */
export function Serves({
  issue,
  serves,
  servable = null,
  canEdit = false,
  busy = false,
  writeError = null,
  onSave,
}: {
  issue: Issue;
  serves: ServedCapability[] | null;
  servable?: ServableCapabilities | null;
  canEdit?: boolean;
  busy?: boolean;
  writeError?: string | null;
  onSave?: (ids: number[]) => Promise<boolean>;
}) {
  const saved = servedIds(serves);
  const [draft, setDraft] = useState<number[]>(saved);
  const [known, setKnown] = useState<number[]>(saved);

  // Re-syncs when the served set changes underneath - see Budget. A refusal
  // leaves the set alone, so the draft stays as the person left it.
  if (!sameSet(saved, known)) {
    setKnown(saved);
    setDraft(saved);
  }

  if (issue.type !== 'epic') return null;

  if (!(canEdit && servable)) {
    if (!serves?.length) return null;

    return (
      <IssueSection id="serves" title="Serves" count={serves.length} className="hatch-ambition-section">
        <ul className="hatch-progress-list">
          {serves.map((row) => (
            <li key={row.capabilityId} className="hatch-progress-row">
              {row.ambitionKey ? (
                <>
                  <Link to={`/issues/${row.ambitionKey}`} className="hatch-plan-key">
                    {row.ambitionKey}
                  </Link>
                  <span className="text-muted">#{row.position}</span>
                </>
              ) : (
                <span className="hatch-plan-key">{row.projectKey}</span>
              )}
              <span className="hatch-progress-title">{row.statement}</span>
              <Badge tone={capabilityStateTone(row.state)} className="hatch-capability-state">
                {capabilityStateLabel(row.state)}
              </Badge>
            </li>
          ))}
        </ul>
      </IssueSection>
    );
  }

  const choice = (capability: Capability | LooseCapability) => (
    <li key={capability.id} className="hatch-progress-row">
      <label className="hatch-serves-choice">
        <input
          type="checkbox"
          checked={draft.includes(capability.id)}
          disabled={busy}
          onChange={() => setDraft(toggleId(draft, capability.id))}
        />
        {capability.position !== null && <span className="text-muted">#{capability.position}</span>}
        <span className="hatch-progress-title">{capability.statement}</span>
      </label>
      <Badge tone={capabilityStateTone(capability.state)} className="hatch-capability-state">
        {capabilityStateLabel(capability.state)}
      </Badge>
    </li>
  );

  return (
    <IssueSection id="serves" title="Serves" count={saved.length} className="hatch-ambition-section">
      {servable.ambitionKey && (
        <p className="text-muted">
          The capabilities of <Link to={`/issues/${servable.ambitionKey}`}>{servable.ambitionKey}</Link> this epic is
          for.
        </p>
      )}

      {servable.ambitionKey && servable.capabilities.length === 0 && (
        <SectionNote kind="empty">This ambition has no capabilities yet.</SectionNote>
      )}

      {servable.ambitionKey && servable.capabilities.length > 0 && (
        <ul className="hatch-progress-list">{servable.capabilities.map(choice)}</ul>
      )}

      {servable.loose.length > 0 && (
        <>
          <p className="text-muted">Project capabilities no ambition drives.</p>
          <ul className="hatch-progress-list">{servable.loose.map(choice)}</ul>
        </>
      )}

      {writeError && <SectionNote kind="failed">{writeError}</SectionNote>}

      <div className="hatch-section-actions">
        <Button disabled={busy || !onSave || sameSet(draft, saved)} onClick={() => void onSave?.(draft)}>
          Save
        </Button>
      </div>
    </IssueSection>
  );
}

/**
 * The mirrored ancestors of this issue, root first, each with where it came
 * from - read off the parents' own records, so a person reading a task sees
 * the epic it came from. Omitted entirely when no ancestor has a record, as
 * FiledSection is when there is nothing to show; an ancestor that could not be
 * read is not listed, since there is no card to read.
 */
function OriginSection({ issue, ancestors }: { issue: Issue; ancestors: IssueCard[] }) {
  const chain = originChain(issue.parentKey, ancestors);
  if (chain.length === 0) return null;

  return (
    <IssueSection id="origin" title="Origin" count={chain.length}>
      <ul className="hatch-progress-list">
        {chain.map((card) => (
          <li key={card.key} className="hatch-progress-row">
            <Link to={`/issues/${card.key}`} className="hatch-plan-key">
              {card.key}
            </Link>
            <TypeBadge type={card.type} />
            <span className="hatch-progress-title">{card.title}</span>
            {card.contribution && <ContributionBadge contribution={card.contribution} />}
          </li>
        ))}
      </ul>
    </IssueSection>
  );
}

/**
 * One edge, drawn from the card the page has read for it: the key, what it is,
 * its title and the column it is in.
 *
 * A key without a card - not read yet - is drawn as its key alone rather than
 * dropped. A key with nothing behind it is a thing somebody has to be able to
 * see in order to take it off; a silently missing row is not. An edge to a
 * project outside the reader's scope never gets here: the server withholds
 * its key and says only that one exists, which the Depends on list draws as
 * its own line.
 */
function DependencyRow({
  issueKey,
  cards,
  statuses,
  onRemove,
}: {
  issueKey: string;
  cards: Map<string, IssueCard>;
  statuses: Status[];
  /** Absent on the Blocks list, which is read-only from this page. */
  onRemove?: (dependsOnKey: string) => Promise<unknown>;
}) {
  const [removing, setRemoving] = useState(false);
  const card: IssueCard | undefined = cards.get(issueKey);
  const status = statuses.find((s) => s.id === card?.statusId);

  return (
    <li className="hatch-progress-row">
      <Link to={`/issues/${issueKey}`} className="hatch-plan-key">
        {issueKey}
      </Link>
      {card && <TypeBadge type={card.type} />}
      <span className="hatch-progress-title">{card?.title ?? ''}</span>
      {status && <StatusPill status={status} />}
      {onRemove && (
        <Button
          className="hatch-depends-remove"
          loading={removing}
          aria-label={`Stop waiting on ${issueKey}`}
          onClick={() => {
            setRemoving(true);
            void onRemove(issueKey).finally(() => setRemoving(false));
          }}
        >
          Remove
        </Button>
      )}
    </li>
  );
}

/**
 * An ambition's capabilities: what must be true, how anyone would tell, and
 * what already holds.
 *
 * `canEdit` draws Add, Edit, Remove and Move - a person's, never a key's or
 * a browser nobody signed into; with it false the section is exactly what it
 * has always been, down to the `hatch capability add` command. Omitted
 * entirely off any type but an ambition.
 */
export function Capabilities({
  issue,
  cards,
  statuses,
  capabilities,
  error,
  canEdit = false,
  running = false,
  specification = null,
  shapingColumn = null,
  onChanged = async () => {},
}: {
  issue: Issue;
  /** The cards of the epics serving a capability, by key. */
  cards: Map<string, IssueCard>;
  statuses: Status[];
  capabilities: Capability[] | null;
  error: string | null;
  canEdit?: boolean;
  /** Whether this ambition has reached the implementation column, where a
      write here is a session's to work out the consequences of. */
  running?: boolean;
  /** The ambition's Specification, read for a stale `## Capabilities`
      heading. */
  specification?: string | null;
  /** The column that shapes a draft into capabilities, or null where the
      ambition's project has no such row. */
  shapingColumn?: string | null;
  onChanged?: () => Promise<void>;
}) {
  const [removing, setRemoving] = useState<Capability | null>(null);
  const [moving, setMoving] = useState(false);
  const [moveError, setMoveError] = useState<string | null>(null);

  if (issue.type !== 'ambition') return null;

  const now = new Date();
  const ids = capabilities?.map((c) => c.id) ?? [];

  async function move(id: number, direction: 'up' | 'down') {
    const next = reordered(ids, id, direction);
    if (next === null) return;

    setMoving(true);
    try {
      const refusal = await writeCapabilityOrder(issue.key, next);
      setMoveError(refusal);
      if (refusal === null) await onChanged();
    } finally {
      setMoving(false);
    }
  }

  return (
    <IssueSection id="capabilities" title="Capabilities" count={capabilities ? capabilities.length : undefined} className="hatch-ambition-section">
      {error && <SectionNote kind="failed">{error}</SectionNote>}
      {!capabilities && !error && <SectionNote kind="loading">Loading…</SectionNote>}

      {listsCapabilities(specification) && (
        <p className="text-muted hatch-ambition-note">{specificationTableNote(shapingColumn)}</p>
      )}

      {canEdit && running && <p className="text-muted hatch-ambition-note">{implementationNote}</p>}

      {capabilities && capabilities.length === 0 && (
        <>
          <SectionNote kind="empty">This ambition has no capabilities yet.</SectionNote>
          {canEdit ? (
            <CapabilityAddForm issueKey={issue.key} onAdded={onChanged} />
          ) : (
            <Command command={`hatch capability add ${issue.key} "<statement>" --how "<how to tell>"`} />
          )}
        </>
      )}

      {capabilities && capabilities.length > 0 && (
        <>
          <ul className="hatch-progress-list">
            {capabilities.map((capability, index) => (
              <CapabilityRow
                key={capability.id}
                capability={capability}
                cards={cards}
                statuses={statuses}
                now={now}
                issueKey={issue.key}
                index={index}
                count={capabilities.length}
                canEdit={canEdit}
                busy={moving}
                onChanged={onChanged}
                onMove={move}
                onRemove={setRemoving}
              />
            ))}
          </ul>
          {moveError && <p className="text-danger">{moveError}</p>}
          {canEdit && <CapabilityAddForm issueKey={issue.key} onAdded={onChanged} />}
        </>
      )}

      {canEdit && (
        <CapabilityRemoveDialog
          issueKey={issue.key}
          capability={removing}
          onRemoved={onChanged}
          onClose={() => setRemoving(null)}
        />
      )}
    </IssueSection>
  );
}

/**
 * What an ambition has cost and how much of its budget that is, with the
 * budget itself set, changed and cleared from the same card.
 *
 * The dollars come from the budget read, unsummed here. How many capabilities
 * hold comes from the capabilities the page already holds - no second read -
 * and is left off the line while those are still loading. A spent budget says
 * so in words, not by the bar's colour alone; with no budget there is no
 * warning at all, only what has been spent. Omitted entirely off any type but
 * an ambition.
 */
export function Budget({
  issue,
  budget,
  error,
  capabilities,
  busy,
  writeError,
  onSave,
}: {
  issue: Issue;
  budget: IssueBudget | null;
  error: string | null;
  capabilities: Capability[] | null;
  busy: boolean;
  writeError: string | null;
  onSave: (draft: string) => Promise<boolean>;
}) {
  const [draft, setDraft] = useState(budgetDraft(budget?.budgetUsd ?? null));
  const [known, setKnown] = useState(budget?.budgetUsd ?? null);

  // Re-syncs when the budget changes underneath - see WipLimitField.
  const current = budget?.budgetUsd ?? null;
  if (current !== known) {
    setKnown(current);
    setDraft(budgetDraft(current));
  }

  if (issue.type !== 'ambition') return null;

  const percent = budget ? percentSpent(budget) : null;
  const holds = capabilities?.filter((c) => c.state === 'holds').length ?? 0;
  const unpriced = budget ? unpricedLine(budget.unpricedSessions) : null;
  const amount = budgetRequest(draft);

  return (
    <IssueSection id="budget" title="Budget" className="hatch-ambition-section">
      {error && <SectionNote kind="failed">{error}</SectionNote>}
      {!budget && !error && <SectionNote kind="loading">Loading…</SectionNote>}

      {budget && percent !== null && (
        <>
          <div className="hatch-budget-bar">
            <span
              className={`hatch-budget-fill${budget.spent ? ' hatch-budget-spent' : ''}`}
              style={{ width: `${barFraction(budget)}%` }}
            />
          </div>
          <p>
            <strong>
              {capabilities
                ? holdsLine(percent, holds, capabilities.length)
                : `${percent}% spent`}
            </strong>
          </p>
          <p className="text-muted">
            {moneyPhrase(budget.spentUsd)} of {moneyPhrase(budget.budgetUsd ?? 0)}
          </p>
          <p className="text-muted">
            At 100% the ambition stops carving and asks. Work already in flight finishes.
          </p>
          {budget.spent && (
            <p>
              <strong>The budget is spent.</strong> This ambition has stopped carving and is asking.
            </p>
          )}
        </>
      )}

      {budget && percent === null && (
        <p className="text-muted">
          {moneyPhrase(budget.spentUsd)} spent so far. No budget is set.
        </p>
      )}

      {unpriced && <p className="text-muted">{unpriced}</p>}

      <Field
        label="Budget in dollars"
        as="div"
        hint="What this ambition may cost, to the cent. Leave it blank for no budget."
        error={writeError ?? undefined}
      >
        <input
          type="text"
          inputMode="decimal"
          value={draft}
          disabled={busy}
          onChange={(e) => setDraft(e.target.value)}
        />
        <div className="hatch-section-actions">
          <Button disabled={busy || amount === budgetDraft(current)} onClick={() => void onSave(draft)}>
            Save
          </Button>
          {current !== null && (
            <Button disabled={busy} onClick={() => void onSave('')}>
              Clear
            </Button>
          )}
        </div>
      </Field>
    </IssueSection>
  );
}

/**
 * The epics open under an ambition: which, what column each is in, which of
 * the ambition's capabilities each serves, and how many run at once.
 *
 * Drawn from the rollup Progress already fetched and the capabilities
 * Capabilities already fetched - nothing new is asked for. Open means a column
 * that is neither terminal nor deferred; a status the board does not carry
 * counts as closed. Omitted entirely off any type but an ambition.
 */
export function EpicsInFlight({
  issue,
  rollup,
  error,
  capabilities,
  statuses,
}: {
  issue: Issue;
  rollup: IssueRollup | null;
  error: string | null;
  capabilities: Capability[] | null;
  statuses: Status[];
}) {
  if (issue.type !== 'ambition') return null;

  const open = (rollup?.children ?? []).flatMap((child) => {
    const status = statuses.find((s) => s.id === child.issue.statusId);
    return status && !status.isTerminal && !status.isDeferred ? [{ card: child.issue, status }] : [];
  });
  const runs = issue.wipLimit ?? 1;

  return (
    <IssueSection id="epics-in-flight" title="Epics in flight" count={rollup ? open.length : undefined} className="hatch-ambition-section">
      {error && <SectionNote kind="failed">{error}</SectionNote>}
      {!rollup && !error && <SectionNote kind="loading">Loading…</SectionNote>}

      {rollup && open.length === 0 && <SectionNote kind="empty">No epic is open under this ambition.</SectionNote>}

      {rollup && open.length > 0 && (
        <>
          <p className="text-muted">
            {open.length} open, runs {runs} at once
          </p>
          <ul className="hatch-progress-list">
            {open.map(({ card, status }) => {
              const served = (capabilities ?? [])
                .filter((c) => c.servedBy.includes(card.key))
                .sort((a, b) => a.position - b.position);

              return (
                <li key={card.key} className="hatch-progress-row">
                  <Link to={`/issues/${card.key}`} className="hatch-plan-key">
                    {card.key}
                  </Link>
                  <span className="hatch-progress-title">{card.title}</span>
                  <span className="hatch-epics-in-flight-meta hatch-ambition-aside">
                    <StatusPill status={status} size="sm" />
                    {served.length === 0 ? (
                      <span className="text-muted">&mdash;</span>
                    ) : (
                      served.map((c) => (
                        <span key={c.id} className="hatch-capability-badge" title={c.statement}>
                          #{c.position}
                        </span>
                      ))
                    )}
                  </span>
                </li>
              );
            })}
          </ul>
        </>
      )}
    </IssueSection>
  );
}

/**
 * Every pass an ambition has had, newest first: the verdict it gave each
 * capability, what changed since the pass before, and the comments said
 * while it ran. Omitted entirely off any type but an ambition.
 */
export function Passes({
  issue,
  passes,
  error,
}: {
  issue: Issue;
  passes: AmbitionPass[] | null;
  error: string | null;
}) {
  if (issue.type !== 'ambition') return null;

  const now = new Date();

  return (
    <IssueSection id="passes" title="Passes" count={passes ? passes.length : undefined} className="hatch-ambition-section">
      {error && <SectionNote kind="failed">{error}</SectionNote>}
      {!passes && !error && <SectionNote kind="loading">Loading…</SectionNote>}

      {passes && passes.length === 0 && <SectionNote kind="empty">This ambition has had no pass yet.</SectionNote>}

      {passes && passes.length > 0 && (
        <ul className="hatch-progress-list">
          {passes.map((pass, i) => (
            <PassEntry key={pass.rowId ?? `loose-${pass.verdicts[0]?.id ?? i}`} pass={pass} now={now} />
          ))}
        </ul>
      )}
    </IssueSection>
  );
}

/**
 * One pass: its title or the word Pass, its date and the sha it judged
 * against, one line per capability it judged (or the sentence saying why
 * there is none), and its comments. A pass with no session (`rowId` null) is
 * one verdict recorded with nothing around it.
 */
function PassEntry({ pass, now }: { pass: AmbitionPass; now: Date }) {
  const loose = pass.rowId === null;

  return (
    <li className="hatch-progress-row hatch-pass">
      <div className="hatch-pass-head">
        <strong>{pass.title ?? 'Pass'}</strong>
        <DatedAt at={pass.endedAt} now={now} />
        {pass.sha && <span className="text-muted">{shortSha(pass.sha)}</span>}
      </div>

      {loose && (
        <>
          <ul className="hatch-pass-verdicts">
            {pass.verdicts.map((verdict) => (
              <PassVerdictLine key={verdict.id} verdict={verdict} now={now} />
            ))}
          </ul>
          <p className="text-muted">Recorded outside a pass.</p>
        </>
      )}

      {!loose && !pass.canRecordVerdicts && <p className="text-muted">Verdicts not recorded as data.</p>}

      {!loose && pass.canRecordVerdicts && pass.verdicts.length === 0 && (
        <p className="text-muted">This pass judged no capability.</p>
      )}

      {!loose && pass.canRecordVerdicts && pass.verdicts.length > 0 && (
        <ul className="hatch-pass-verdicts">
          {pass.verdicts.map((verdict) => (
            <PassVerdictLine key={verdict.id} verdict={verdict} now={now} />
          ))}
        </ul>
      )}

      {!loose && pass.comments.length > 0 && (
        <ul className="hatch-comments">
          {pass.comments.map((comment) => (
            <li key={comment.id} className="hatch-comment">
              <div className="hatch-comment-head">
                <strong>{comment.author}</strong>
                <span className="text-muted">{new Date(comment.createdAt).toLocaleString()}</span>
              </div>
              <ProseClamp source={comment.body} limit={null} />
            </li>
          ))}
        </ul>
      )}
    </li>
  );
}

/** One capability's verdict within a pass: its position, the state word, a
    mark where that word changed from the pass before, and what was looked
    at, the sha, the author and the date behind it. */
function PassVerdictLine({ verdict, now }: { verdict: AmbitionPassVerdict; now: Date }) {
  return (
    <li className="hatch-pass-verdict">
      <div className="hatch-pass-verdict-head">
        <span className="hatch-capability-badge" title={verdict.statement}>
          #{verdict.position}
        </span>
        <Badge tone={capabilityStateTone(verdict.verdict)} className="hatch-capability-state">
          {capabilityStateLabel(verdict.verdict)}
        </Badge>
        {verdict.changed && <Badge className="hatch-pass-changed">changed</Badge>}
      </div>
      <p className="text-muted">
        {verdict.lookedAt}, {shortSha(verdict.sha)}, by {verdict.author}, <DatedAt at={verdict.at} now={now} />
      </p>
    </li>
  );
}

/**
 * What happened to an ambition's capabilities most recently, and what that
 * does to each epic beneath it - see docs/hatch.md, "ChangeOutcome" and
 * apps/hatch/docs/ambitions.md, "Changing an ambition". Omitted entirely off any
 * type but an ambition, and off an ambition that was never changed.
 *
 * Reads `GET /issues/{key}/changes` on the same tolerant terms `Passes` reads
 * its own route: a failure is a sentence in the section, not the page's
 * error. `changes` answers newest first, so the section is only ever the
 * first entry - an older change's own outcomes are never drawn here.
 */
export function LatestChange({
  issue,
  statuses,
  changes,
  error,
  onDecided,
}: {
  issue: Issue;
  statuses: Status[];
  changes: AmbitionChange[] | null;
  error: string | null;
  onDecided: () => Promise<void>;
}) {
  const [shelving, setShelving] = useState<ChangeOutcome | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [refusals, setRefusals] = useState<Record<number, string>>({});
  /* What is under the epic being shelved - its own, not this page's - read when
     the dialog opens. `failed` is a read that did not come back. */
  const [under, setUnder] = useState<{ epicKey: string; cards: IssueCard[] | null; failed: boolean } | null>(null);
  const shelvingKey = shelving?.epicKey ?? null;
  useEffect(() => {
    if (shelvingKey === null) return;
    let live = true;
    searchIssues({ ancestorKey: shelvingKey }).then(
      (cards) => {
        if (live) setUnder({ epicKey: shelvingKey, cards, failed: false });
      },
      () => {
        if (live) setUnder({ epicKey: shelvingKey, cards: null, failed: true });
      },
    );
    return () => {
      live = false;
    };
  }, [shelvingKey]);

  if (issue.type !== 'ambition') return null;

  const change = latestChange(changes);
  if (!error && !change) return null;

  const now = new Date();

  const clearRefusal = (outcomeId: number) =>
    setRefusals((prev) => {
      if (!(outcomeId in prev)) return prev;
      const next = { ...prev };
      delete next[outcomeId];
      return next;
    });

  const keep = async (outcome: ChangeOutcome) => {
    setBusyId(outcome.id);
    const refusal = await decideOutcome(issue.key, outcome.id, 'keep');
    setBusyId(null);
    if (refusal) {
      setRefusals((prev) => ({ ...prev, [outcome.id]: refusal }));
    } else {
      clearRefusal(outcome.id);
      await onDecided();
    }
  };

  const confirmShelve = async () => {
    if (!shelving) return;
    const outcome = shelving;
    setBusyId(outcome.id);
    const refusal = await decideOutcome(issue.key, outcome.id, 'shelve');
    setBusyId(null);
    setShelving(null);
    if (refusal) {
      setRefusals((prev) => ({ ...prev, [outcome.id]: refusal }));
    } else {
      clearRefusal(outcome.id);
      await onDecided();
    }
  };

  const deferredColumn = statuses.find((s) => s.isDeferred);
  const counted = under !== null && under.epicKey === shelvingKey ? under : null;

  return (
    <IssueSection id="latest-change" title="Latest change" className="hatch-ambition-section">
      {error && <SectionNote kind="failed">{error}</SectionNote>}

      {change && (
        <>
          <ul className="hatch-progress-list">
            {change.entries.map((entry) => (
              <ChangeEntryLine key={entry.eventId} entry={entry} />
            ))}
          </ul>

          {!change.workedOut && (
            <SectionNote kind="empty">
              This change has not been worked out yet. A session will work out what it does to each epic.
            </SectionNote>
          )}

          {change.workedOut && change.outcomes.length > 0 && (
            <ul className="hatch-progress-list">
              {change.outcomes.map((outcome) => (
                <ChangeOutcomeLine
                  key={outcome.id}
                  outcome={outcome}
                  statuses={statuses}
                  now={now}
                  busy={busyId === outcome.id}
                  refusal={refusals[outcome.id] ?? null}
                  onKeep={() => void keep(outcome)}
                  onShelve={() => setShelving(outcome)}
                />
              ))}
            </ul>
          )}
        </>
      )}

      <Modal
        open={shelving !== null}
        onClose={() => setShelving(null)}
        title="Shelve it?"
      >
        {shelving && (
          <div className="hatch-change-shelve">
            <p>
              {counted?.cards
                ? shelveSentence(
                    shelving.epicKey,
                    closeSubtree(counted.cards, shelving.epicKey, statuses).length,
                    deferredColumn?.name ?? 'the shelf',
                  )
                : counted?.failed
                  ? `Shelve ${shelving.epicKey}? What is under it could not be counted.`
                  : `Shelve ${shelving.epicKey}? Counting what is under it…`}
            </p>

            <div className="hatch-form-actions">
              <Button onClick={() => setShelving(null)}>Leave it</Button>
              <Button
                variant="primary"
                loading={busyId === shelving.id}
                disabled={counted === null}
                onClick={() => void confirmShelve()}
              >
                Shelve it
              </Button>
            </div>
          </div>
        )}
      </Modal>
    </IssueSection>
  );
}

/** One entry within the latest change: a badge for what happened, and the
    words it changed - the old struck through beside the new, or alone on a
    removal, or just the new words on an add. */
function ChangeEntryLine({ entry }: { entry: ChangeEntry }) {
  return (
    <li className="hatch-progress-row hatch-change-entry">
      <Badge tone={entryTone(entry.kind)}>{entryLabel(entry.kind)}</Badge>
      <span className="hatch-change-entry-words">
        {entry.statementBefore && <s>{entry.statementBefore}</s>}
        {entry.statementAfter && <span>{entry.statementAfter}</span>}
      </span>
    </li>
  );
}

/**
 * One epic's outcome on the latest change: the key, the title and the
 * outcome word with its why. An outcome that serves nothing and is still
 * open and undecided gets the two presses; once decided, the decided line
 * takes their place; an epic that has since closed or been deferred by
 * another door shows its column instead.
 */
function ChangeOutcomeLine({
  outcome,
  statuses,
  now,
  busy,
  refusal,
  onKeep,
  onShelve,
}: {
  outcome: ChangeOutcome;
  statuses: Status[];
  now: Date;
  busy: boolean;
  refusal: string | null;
  onKeep: () => void;
  onShelve: () => void;
}) {
  const column = statuses.find((s) => s.name === outcome.epicColumn);

  return (
    <li className="hatch-progress-row hatch-change-outcome">
      <Link to={`/issues/${outcome.epicKey}`} className="hatch-plan-key">
        {outcome.epicKey}
      </Link>
      <span className="hatch-progress-title">{outcome.epicTitle}</span>
      <div className="hatch-change-outcome-meta hatch-ambition-aside">
        <Badge tone={outcomeTone(outcome.outcome)}>{outcomeWord(outcome.outcome)}</Badge>
        <span className="text-muted">{outcome.why}</span>

        {outcome.outcome === 'serves_nothing' && (
          <div className="hatch-change-decision">
            {outcome.decision ? (
              <span className="text-muted">
                {decisionWord(outcome.decision.decision)} by {outcome.decision.decidedBy},{' '}
                <DatedAt at={outcome.decision.decidedAt} now={now} />
              </span>
            ) : showsPresses(outcome, statuses) ? (
              <div className="hatch-change-presses">
                <Button disabled={busy} onClick={onKeep}>
                  Keep it running
                </Button>
                <Button disabled={busy} onClick={onShelve}>
                  Shelve it
                </Button>
              </div>
            ) : (
              column && <StatusPill status={column} size="sm" />
            )}

            {refusal && <p className="text-danger">{refusal}</p>}
          </div>
        )}
      </div>
    </li>
  );
}

/**
 * One capability: its name where one was written, its statement and how to
 * tell, its state and, where the state came from a verdict, that verdict's own
 * trail - and the epics serving it.
 *
 * `canEdit` adds Edit, Remove, Move up and Move down - the first row has no
 * Move up, the last no Move down. Editing swaps the name, statement and
 * how-to-tell lines for CapabilityEditForm in place; the row's other three
 * pieces stay drawn, since only those lines are open for writing.
 */
function CapabilityRow({
  capability,
  cards,
  statuses,
  now,
  issueKey,
  index,
  count,
  canEdit,
  busy,
  onChanged,
  onMove,
  onRemove,
}: {
  capability: Capability;
  cards: Map<string, IssueCard>;
  statuses: Status[];
  now: Date;
  issueKey: string;
  index: number;
  count: number;
  canEdit: boolean;
  /** A reorder is in flight - every row's move buttons wait for it together,
      since a press here changes everyone's position. */
  busy: boolean;
  onChanged: () => Promise<void>;
  onMove: (id: number, direction: 'up' | 'down') => Promise<void>;
  onRemove: (capability: Capability) => void;
}) {
  const [editing, setEditing] = useState(false);
  const verdict = capability.newestVerdict;

  return (
    <li className="hatch-progress-row hatch-capability-row">
      <span className="text-muted">#{capability.position}</span>

      <div className="hatch-progress-title">
        {editing ? (
          <CapabilityEditForm
            issueKey={issueKey}
            capability={capability}
            onSaved={async () => {
              setEditing(false);
              await onChanged();
            }}
            onCancel={() => setEditing(false)}
          />
        ) : (
          <>
            {capability.name && <p className="hatch-capability-name">{capability.name}</p>}
            <p>{capability.statement}</p>
            {capability.areaId != null && (
              <p className="hatch-capability-area">
                {capability.areaName}, TRL {capability.level}
              </p>
            )}
            <p className="text-muted">{capability.howToTell}</p>
          </>
        )}
      </div>

      <div>
        <Badge tone={capabilityStateTone(capability.state)} className="hatch-capability-state">
          {capabilityStateLabel(capability.state)}
        </Badge>
        {verdict && (
          <p className="text-muted">
            {verdict.lookedAt}, {shortSha(verdict.sha)}, by {verdict.author}, <DatedAt at={verdict.at} now={now} />
          </p>
        )}
      </div>

      <div className="hatch-capability-served-by">
        {capability.servedBy.length === 0 ? (
          <span className="text-muted">&mdash;</span>
        ) : (
          capability.servedBy.map((key) => <ServedByLink key={key} issueKey={key} cards={cards} statuses={statuses} />)
        )}
      </div>

      {canEdit && !editing && (
        <div className="hatch-capability-controls">
          {canMoveUp(index) && (
            <Button disabled={busy} onClick={() => void onMove(capability.id, 'up')} aria-label={`Move up: ${capability.statement}`}>
              Move up
            </Button>
          )}
          {canMoveDown(index, count) && (
            <Button disabled={busy} onClick={() => void onMove(capability.id, 'down')} aria-label={`Move down: ${capability.statement}`}>
              Move down
            </Button>
          )}
          <Button disabled={busy} onClick={() => setEditing(true)} aria-label={`Edit: ${capability.statement}`}>
            Edit
          </Button>
          <Button variant="danger" disabled={busy} onClick={() => onRemove(capability)} aria-label={`Remove: ${capability.statement}`}>
            Remove
          </Button>
        </div>
      )}
    </li>
  );
}

/** One epic serving a capability, drawn from the card the page has read for it -
    the key and its status pill where there is one, the bare key otherwise,
    the same fallback DependencyRow uses. */
function ServedByLink({
  issueKey,
  cards,
  statuses,
}: {
  issueKey: string;
  cards: Map<string, IssueCard>;
  statuses: Status[];
}) {
  const card = cards.get(issueKey);
  const status = statuses.find((s) => s.id === card?.statusId);

  if (!card) return <span className="hatch-plan-key">{issueKey}</span>;

  return (
    <>
      <Link to={`/issues/${issueKey}`} className="hatch-plan-key">
        {issueKey}
      </Link>
      {status && <StatusPill status={status} size="sm" />}
    </>
  );
}

/**
 * The ready human work beneath this issue, at the top of its page.
 *
 * The page's own use of the list the card's peek draws. A component rather than
 * a hook in `IssuePage`, since the page returns early while it loads and a hook
 * must sit above that. "and N more" jumps to the Progress section, where the
 * whole subtree is, keeping the scope in the address.
 */
export function HumanWorkAtop({
  cards,
  statuses,
  issueKey,
  scopeKeys,
}: {
  cards: IssueCard[];
  statuses: Status[];
  issueKey: string;
  scopeKeys: string[];
}) {
  const below = useMemo(() => humanWorkBeneath(cards, statuses, issueKey), [cards, statuses, issueKey]);

  return <HumanWorkBelow cards={below} moreTo={`${scopedPath(`/issues/${issueKey}`, scopeKeys)}#progress`} />;
}

/** What the Progress section needs to tick several children and move them at once. */
export interface ChildBulk {
  /** Select is on: every row draws a tick, and the line under the head is drawn. */
  selecting: boolean;
  onSelecting: (on: boolean) => void;
  /** The keys ticked. A key no longer listed is read as not ticked. */
  ticked: ReadonlySet<string>;
  onTicked: (next: ReadonlySet<string>) => void;
  /** A column was chosen for the ticked children: ask before sending. */
  onMove: (cards: IssueCard[], statusId: number) => void;
  /** What the last move did, drawn under the head until Select goes off. */
  outcome: IssueBulkResult | null;
}

/** The confirmation for a bulk move: which children, which column, and what it leaves be. */
function BulkMoveDialogFor({
  asking,
  listed,
  cards,
  statuses,
  busy,
  error,
  onConfirm,
  onClose,
}: {
  asking: { keys: string[]; statusId: number } | null;
  /** The direct children the section lists. */
  listed: IssueCard[];
  /** Every card beneath the page's issue, at any depth. */
  cards: IssueCard[];
  statuses: Status[];
  busy: boolean;
  error: string | null;
  onConfirm: () => void;
  onClose: () => void;
}) {
  const column = asking ? (statuses.find((s) => s.id === asking.statusId) ?? null) : null;
  const named = asking ? tickedCards(listed, new Set(asking.keys)) : null;
  const notes = column && named ? moveNotes(named, column, cards, statuses) : { already: [], withWork: [] };

  return (
    <BulkMoveDialog
      cards={named}
      column={column}
      notes={notes}
      busy={busy}
      error={error}
      onConfirm={onConfirm}
      onClose={onClose}
    />
  );
}

/** What a row of the Progress section needs to move its child from its pill. */
export interface ChildMoves {
  /** Every project by key: a child may sit in another project than the page's. */
  projectsByKey: Map<string, Project>;
  /** The keys with a move out, whose pills cannot be pressed again. */
  moving: ReadonlySet<string>;
  /** The child whose pill takes focus once its row is enabled again. */
  refocus: string | null;
  onRefocused: () => void;
  onMove: (card: IssueCard, statusId: number) => void;
  onRemand: (card: IssueCard, statusId: number) => void;
}

/**
 * How far along this issue is, and what it is made of.
 *
 * The card an epic or a story grows the moment something is filed under it: the
 * whole subtree's meter across the top, and a line per direct child beneath.
 *
 * It replaces the list of child keys this card used to be rather than sitting
 * beside it. Two lists of the same children on one page is one list going
 * stale, and the keys are still here - each row starts with one.
 */
export function Progress({
  rollup,
  error,
  statuses,
  cards,
  next,
  hasChildren,
  projectId,
  project,
  parentKey,
  parentType,
  onFiled,
  moves,
  bulk,
}: {
  rollup: IssueRollup | null;
  error: string | null;
  statuses: Status[];
  /** The cards under this issue, which say where ready human work sits beneath it
      at any depth - the rollup only carries the direct children, and not their
      `humanWorkState`. */
  cards: IssueCard[];
  next: NextAnswer | null;
  /** Whether anything is filed under this issue, off the issue rather than off
      the rollup, so the card does not change shape when the fifth read lands. */
  hasChildren: boolean;
  projectId: number;
  /** The issue's own project, for ChildComposer's mark - null while the list is
      still loading or failed to. */
  project: Project | null;
  parentKey: string;
  /** The issue's own type: what may be filed here is read from it, and a task
      draws no composer - it takes nothing. */
  parentType: IssueType;
  onFiled: () => void;
  /** What a row's pill needs to move its child. Absent, the rows are read-only. */
  moves?: ChildMoves;
  /** Select, the ticks and the pill that moves the ticked children. Needs `moves`
      too, for the projects a refusal is read against. Absent, there is no Select. */
  bulk?: ChildBulk;
}) {
  // Every card with ready human work beneath it, settled and human ones too: each
  // row marks the way to drill. The section asks downward instead, since `cards`
  // does not hold the issue itself and the climb up would end below it.
  const above = aboveHumanWork(cards, statuses);
  const marked = humanWorkBeneath(cards, statuses, parentKey).length > 0;
  // A row's own state is read off these: the rollup's child cards carry none.
  const byKey = new Map(cards.map((card) => [card.key, card]));

  return (
    <IssueSection
      id="progress"
      domId="progress"
      title={
        <>
          {parentType === 'ambition' ? 'Epics' : 'Progress'}
          {marked && <span className="hatch-human-below"> - human work ready below</span>}
        </>
      }
      count={rollup ? rollup.children.length : undefined}
      className={marked ? 'hatch-issue-section--human' : undefined}
    >
      {hasChildren && (
        <>
          {/* Said here, where the thing that failed was going to be. The rest of
              the page is already readable without it, so this is not the page's
              error - and it is not nothing, either, which is what a card that
              quietly stayed empty would be. */}
          {error && <p className="text-danger">{error}</p>}
          {!rollup && !error && <p className="text-muted">Loading…</p>}

          {rollup && (
            <>
              {bulk && moves && rollup.children.length > 0 && (
                <ChildSelect
                  listed={rollup.children.map((child) => child.issue)}
                  statuses={statuses}
                  moves={moves}
                  bulk={bulk}
                />
              )}

              <StatusMeter rollup={rollup.rollup} statuses={statuses} size="lg" counts />

              <Next answer={next} rollup={rollup} />

              {/* Rank order, as the server sent them - the order they sit in on
                  the board's column, so the two screens agree about what is
                  next. */}
              <ul className="hatch-progress-list">
                {rollup.children.map((child) => (
                  <ChildRow
                    key={child.issue.key}
                    child={child}
                    card={byKey.get(child.issue.key)}
                    statuses={statuses}
                    below={above.has(child.issue.key)}
                    moves={moves}
                    bulk={bulk}
                  />
                ))}
              </ul>
            </>
          )}
        </>
      )}

      {/* Last in the card, and not waiting on the rollup: it is drawn from the
          issue, which has already arrived. */}
      {childTypes(parentType).length > 0 && (
        <ChildComposer
          projectId={projectId}
          project={project}
          parentKey={parentKey}
          parentType={parentType}
          onFiled={onFiled}
        />
      )}
    </IssueSection>
  );
}

/**
 * Select, and with it on the line that moves the ticked children: a tick for
 * every row, how many are ticked, and a status pill. The pill opens the same
 * band a row's does, with every column disabled that any ticked child would be
 * refused, and no press to remand to a dream.
 */
function ChildSelect({
  listed,
  statuses,
  moves,
  bulk,
}: {
  /** The direct children the section lists. */
  listed: IssueCard[];
  statuses: Status[];
  moves: ChildMoves;
  bulk: ChildBulk;
}) {
  const chosen = tickedCards(listed, bulk.ticked);
  const head = headTick(listed.length, chosen.length);
  const headRef = useRef<HTMLInputElement>(null);
  // `indeterminate` is a DOM property, not an attribute.
  useEffect(() => {
    if (headRef.current) headRef.current.indeterminate = head === 'mixed';
  }, [head, bulk.selecting]);

  return (
    <>
      <div className="hatch-progress-select-toggle">
        <Button aria-pressed={bulk.selecting} onClick={() => bulk.onSelecting(!bulk.selecting)}>
          Select
        </Button>
      </div>

      {bulk.selecting && (
        <>
          <div className="hatch-progress-select">
            <label className="hatch-progress-tick">
              <input
                ref={headRef}
                type="checkbox"
                aria-label="Tick every child"
                checked={head === 'all'}
                onChange={() => bulk.onTicked(new Set(head === 'all' ? [] : listed.map((child) => child.key)))}
              />
            </label>
            <span className="hatch-progress-select-count" aria-live="polite">
              {chosen.length} ticked
            </span>
            <StatusPicker
              issueKey="ticked"
              label="Move the ticked children"
              status={null}
              statuses={statuses}
              size="sm"
              disabled={chosen.length === 0}
              onMove={(id) => bulk.onMove(chosen, id)}
              blocked={(target) => bulkBlocked(target, chosen, moves.projectsByKey)}
            />
          </div>

          {bulk.outcome && (
            <div className="hatch-bulk-outcome hatch-progress-outcome" role="status">
              <p>{summarize(bulk.outcome)}</p>
              {bulk.outcome.failures.length > 0 && (
                <ul className="hatch-bulk-failures">
                  {bulk.outcome.failures.map((failure) => (
                    <li key={failure.key}>
                      <code>{failure.key}</code> — {failure.reason}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}
        </>
      )}
    </>
  );
}

/** The scoped `work/next`, settled: the issue an agent would take under this
    one, or the sentence saying why the ask itself did not go through. Null
    where neither has arrived. */
interface NextAnswer {
  work: Work | null;
  error: string | null;
}

/**
 * What an agent would pick up under this issue, and the one command that sets
 * it going.
 *
 * The last sentence of the loop this tracker exists for: find the project worth
 * furthering, find the next actionable story under it, and move it forward. The
 * Plan page answers the first; this answers the second, on the page of the epic
 * somebody has already chosen - once, rather than on every card of a screen
 * holding twenty-eight of them.
 *
 * Which issue is next is not decided here and could not be: the rule is the
 * server's (WorkController), and a copy of it in a browser would disagree with
 * the CLI the first time a column was renamed. This draws the answer.
 */
function Next({ answer, rollup }: { answer: NextAnswer | null; rollup: IssueRollup }) {
  // Not back yet. Said with nothing rather than with a second "Loading…" under
  // a meter that has already painted - the card is readable, and this line
  // arriving a moment later is what it is.
  if (answer === null) return null;

  // The ask failed while the rollup did not. Muted rather than red: the meter
  // above is the card's subject and it is fine, and this is one line of it
  // that could not be filled in.
  if (answer.error !== null) {
    return <p className="hatch-next-none text-muted">Could not ask what is next here: {answer.error}</p>;
  }

  if (answer.work !== null) {
    const found = answer.work.issue;
    return (
      <p className="hatch-next">
        <span className="hatch-next-label">Next</span>
        <Link to={`/issues/${found.key}`} className="hatch-plan-key">
          {found.key}
        </Link>
        <span className="hatch-next-title">— {found.title}</span>
        <Command command={`hatch work ${found.key}`} />
      </p>
    );
  }

  // A 204: nothing under here is an agent's to move. That has several causes -
  // it is all shipped, it is all in review, it is all waiting on a date - and
  // only one of them is worth naming, because only one of them is somebody's
  // to fix from this page.
  const waiting = rollup.rollup.waiting;
  const holder = waitingChild(rollup);

  return (
    <p className="hatch-next-none text-muted">
      Nothing under this is an agent&rsquo;s to move.{' '}
      {waiting > 0 && (
        <>
          {waiting} question{waiting === 1 ? ' is' : 's are'} waiting on a person
          {holder && (
            <>
              , on{' '}
              <Link to={`/issues/${holder}`} className="hatch-plan-key">
                {holder}
              </Link>
            </>
          )}
          .
        </>
      )}
    </p>
  );
}

/** One direct child: what it is, and either how far along it is or where it sits. */
function ChildRow({
  child,
  card,
  statuses,
  below,
  moves,
  bulk,
}: {
  child: ChildRollup;
  /** The child as the cards under the issue hold it, which says whether its
      human work is ready or blocked. */
  card: IssueCard | undefined;
  statuses: Status[];
  below: boolean;
  moves?: ChildMoves;
  bulk?: ChildBulk;
}) {
  const status = statuses.find((s) => s.id === child.issue.statusId);
  const row = useRef<HTMLLIElement>(null);
  const refocus = moves?.refocus;
  const onRefocused = moves?.onRefocused;
  // The row is keyed, so a row that changed place is this same instance and the
  // effect still runs. The picker's own focus is lost when `busy` disables its button.
  useEffect(() => {
    if (refocus !== child.issue.key) return;
    row.current?.querySelector<HTMLButtonElement>('button.hatch-status-pill-press')?.focus();
    onRefocused?.();
  }, [refocus, child.issue.key, onRefocused]);
  const picker =
    moves && status ? (
      <StatusPicker
        key={child.issue.key}
        issueKey={child.issue.key}
        status={status}
        statuses={statuses}
        size="sm"
        busy={moves.moving.has(child.issue.key)}
        onMove={(id) => moves.onMove(child.issue, id)}
        onRemand={(id) => moves.onRemand(child.issue, id)}
        blocked={(target) => columnBlocked(target, child.issue, moves.projectsByKey)}
      />
    ) : null;
  const waiting = child.rollup.waiting;
  // Ready human work itself, or ready human work somewhere beneath; a row that
  // is both says only the first. A blocked row with ready work beneath says
  // both, and keeps the purple edge: the edge says which way to drill.
  const ready = card !== undefined && isReadyHumanWork(card);
  const blocked = card !== undefined && isBlockedHumanWork(card) ? card : null;
  const marked = ready || below;

  return (
    <li
      ref={row}
      className={[
        'hatch-progress-row',
        marked && 'hatch-progress-row--human',
        moves && !child.isLeaf && 'hatch-progress-row--picker',
      ]
        .filter(Boolean)
        .join(' ')}
    >
      {bulk?.selecting && (
        <label className="hatch-progress-tick">
          <input
            type="checkbox"
            aria-label={`Include ${child.issue.key}`}
            checked={bulk.ticked.has(child.issue.key)}
            onChange={(e) => {
              const next = new Set(bulk.ticked);
              if (e.target.checked) next.add(child.issue.key);
              else next.delete(child.issue.key);
              bulk.onTicked(next);
            }}
          />
        </label>
      )}
      <Link to={`/issues/${child.issue.key}`} className="hatch-plan-key">
        {child.issue.key}
      </Link>
      <TypeBadge type={child.issue.type} fill={tileFill(statuses, child.issue.statusId)} />
      <span className="hatch-progress-title">{child.issue.title}</span>

      {/* Which way to drill. Said in words as well as the wash, so the colour is
          never the only signal. */}
      {blocked && (
        <span
          className="hatch-human-chip hatch-human-chip--blocked"
          title={blockedReasons(blocked)
            .map((reason) => reason.text)
            .join(' ')}
        >
          human work · blocked
        </span>
      )}
      {marked && (
        <span
          className="hatch-human-chip"
          title={
            ready
              ? `${child.issue.key} is open human work: a person has to do it`
              : `Ready human work waits somewhere beneath ${child.issue.key}`
          }
        >
          {ready ? 'human work · ready' : 'human work ready below'}
        </span>
      )}

      {/* Somebody owes an answer at or below this child, which is why the bar
          above has stopped. Worn by the row rather than printed inside the
          meter's counts, so it is in the same place on a leaf - which has no
          meter to put it in and is exactly the row most likely to be the one
          holding everything up. */}
      {waiting > 0 && (
        <span
          className="hatch-meter-waiting"
          title={`${waiting} unanswered question${waiting === 1 ? '' : 's'} at or below ${child.issue.key}`}
        >
          waiting
        </span>
      )}

      {/* isLeaf decides, not the shape of the numbers: a story with one task
          and a task with none both roll up to a single leaf, and only one of
          them has a bar worth drawing. */}
      {child.isLeaf ? (
        status ? (
          (picker ?? <StatusPill status={status} />)
        ) : (
          <span className="text-muted">unknown</span>
        )
      ) : (
        <>
          {picker}
          <StatusMeter rollup={child.rollup} statuses={statuses} size="sm" counts waiting={false} />
        </>
      )}
    </li>
  );
}

/** The title, editable where it is read. A separate edit screen for one string is a screen too many. */
function InlineTitle({ issue, onSave }: { issue: Issue; onSave: (title: string) => void }) {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(issue.title);
  const [known, setKnown] = useState(issue.title);

  // Re-syncs when the title changes underneath - a refetch on focus, or
  // somebody else's edit - so the editor does not hand back a stale string on
  // its next save. Adjusted during render rather than in an effect: an effect
  // would paint the old value first, and React documents this shape for
  // exactly this case.
  if (issue.title !== known) {
    setKnown(issue.title);
    setDraft(issue.title);
  }

  if (!editing) {
    return (
      <button type="button" className="hatch-inline-title" onClick={() => setEditing(true)}>
        {issue.title}
      </button>
    );
  }

  function commit() {
    setEditing(false);
    if (draft.trim() && draft !== issue.title) onSave(draft.trim());
  }

  return (
    <input
      className="hatch-inline-title-input"
      value={draft}
      autoFocus
      onChange={(e) => setDraft(e.target.value)}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === 'Enter') commit();
        if (e.key === 'Escape') {
          setDraft(issue.title);
          setEditing(false);
        }
      }}
    />
  );
}

/**
 * The issue's two texts: the description, first, and - once the issue has one -
 * Hatch's Specification after it, drawn as the highlighted section. Raw
 * markdown in a textarea with a preview toggle, each text with its own editor;
 * stored and edited raw on purpose - what the database holds is what somebody
 * wrote. Saving one text sends that text alone (`textPatch`).
 *
 * Once a Specification exists the description is folded when the page opens,
 * under a section name of its own: `IssueSection` remembers open or closed by
 * name for every issue at once, so sharing the plain name would let one press on
 * any issue's description decide the fold for all of them.
 */
export function Texts({
  issue,
  onSave,
}: {
  issue: Issue;
  onSave: (which: IssueText, next: string) => Promise<boolean>;
}) {
  const coarse = useCoarsePointer();
  const specified = hasSpecification(issue.specification);

  // A Specification with no description: nothing to fold and no writer to
  // name, so the page says so and offers to write one (HA-2929).
  const noDescription = specified && !hasDescription(issue.description);

  // Said only where the upgrade left this ticket whole. A person's save of the
  // description reads back null, so the line goes when the page reloads.
  const leftWhole = leftWholeLine(issue.leftWholeReason, issue.leftWholeName);

  return (
    <>
      {noDescription ? (
        <AddDescription
          title={null}
          value={issue.description}
          onSave={(next) => onSave('description', next)}
          editorClassName="hatch-grows"
          projectId={issue.projectId}
        />
      ) : (
      <IssueSection
        id={specified ? 'description-with-specification' : 'description'}
        title={descriptionHeading(issue.descriptionWrittenByKind)}
        defaultOpen={!specified}
      >
        {/* `title={null}`: IssueSection already draws the heading in the
            summary, so DescriptionEditor's own `.hatch-section-head` row holds
            only the Edit/Preview/Save group - it is `justify-content:
            space-between`, so they still sit right. A <button> inside a
            <summary> would toggle the <details> on every press unless the
            handler stopped propagation, which is a trap rather than a feature;
            keeping the actions in the body avoids it rather than working around
            it. */}
        {leftWhole && <p className="text-muted">{leftWhole}</p>}
        <DescriptionEditor
          title={null}
          value={issue.description}
          onSave={(next) => onSave('description', next)}
          editorClassName="hatch-grows"
          clampTo={coarse ? 3 : null}
          projectId={issue.projectId}
        />
      </IssueSection>
      )}
      {specified && (
        <IssueSection id="specification" title={specificationHeading(issue.specificationWrittenByKind)} highlight>
          <DescriptionEditor
            title={null}
            noun="specification"
            value={issue.specification}
            onSave={(next) => onSave('specification', next)}
            editorClassName="hatch-grows"
            clampTo={coarse ? 3 : null}
            projectId={issue.projectId}
          />
        </IssueSection>
      )}
    </>
  );
}

export function Comments({
  issueKey,
  comments,
  answered,
  claim,
  onAdded,
  onError,
}: {
  issueKey: string;
  comments: Comment[];
  /** This issue's own answered questions, for the promote press under the
      answer comment each one's newest answer landed as. */
  answered: Question[];
  /** Only to say where a message to the agent stands - a note shows nothing of it. */
  claim: Issue['claim'];
  onAdded: () => void;
  onError: (message: string) => void;
}) {
  const [body, setBody] = useState('');
  useHoldsUnsavedText(body.trim() !== '');
  const [saving, setSaving] = useState(false);
  const now = new Date();
  const coarse = useCoarsePointer();

  async function submit() {
    setSaving(true);
    try {
      await addComment(issueKey, { body });
      setBody('');
      onAdded();
    } catch (err) {
      onError(message(err));
    } finally {
      setSaving(false);
    }
  }

  return (
    <IssueSection id="comments" title={<NewestFirstTitle>Comments</NewestFirstTitle>} count={comments.length}>
      <div className="hatch-comment-box">
        <MarkdownEditor
          value={body}
          onChange={setBody}
          rows={3}
          className="hatch-grows"
          deferred
          ariaLabel="Comment"
          placeholder="Markdown, like everything else."
        />
        <Button variant="primary" loading={saving} disabled={!body.trim()} onClick={() => void submit()}>
          Comment
        </Button>
      </div>

      {comments.length === 0 && <p className="text-muted">Nothing said yet.</p>}

      <ul className="hatch-comments">
        {newestFirst(comments).map((comment) => (
          <li key={comment.id} id={`comment-${comment.id}`} className={`hatch-comment${comment.kind ? ` hatch-comment-${comment.kind}` : ''}`}>
            <div className="hatch-comment-head">
              <strong>{comment.author}</strong>
              {comment.authorKind === 'key' && <Badge>a session</Badge>}
              {/* The thread still shows everything, newest first -
                  the card above is for acting, this is for reading back what
                  was decided and when. */}
              {comment.kind === 'question' && <Badge>asked</Badge>}
              {comment.kind === 'answer' && <Badge>answered</Badge>}
              {comment.kind === 'message' && <Badge>to the agent</Badge>}
              {comment.kind === 'repeat' && <Badge>asked again</Badge>}
              <span className="text-muted">{new Date(comment.createdAt).toLocaleString()}</span>
              <MessageState status={messageState(comment, claim, issueKey, now)} />
            </div>
            <ProseClamp
              source={comment.body}
              limit={coarse ? 3 : null}
              className={comment.kind === 'question' ? 'hatch-question-body' : undefined}
            />
            {comment.options && <QuestionOptions options={comment.options} />}
            {comment.askedAgain && <AskedAgainLine askedAgain={comment.askedAgain} />}
            {comment.kind === 'answer' &&
              answered
                .filter((q) => q.id === comment.answersId && promotableAnswer(q.answers)?.id === comment.id)
                .map((q) => (
                  <PromotePress key={q.id} issueKey={issueKey} questionId={q.id} ambitionKey={q.ambitionKey} answer={comment.body} />
                ))}
          </li>
        ))}
      </ul>
    </IssueSection>
  );
}

/** The audit trail, collapsed. It is there to be looked up, not to be read. */
/**
 * How many of an epic's stories may run at once. Committed on blur, the way
 * StatusesPage's LimitField is - blur-commit, re-sync when the value changes
 * underneath - but bare rather than WipSliceSetting-shaped: an epic's limit
 * is not a slice of the board, so it is not that component and not its
 * helpers, only its pattern.
 */
function WipLimitField({ type, limit, onSetLimit }: { type: IssueType; limit: number | null; onSetLimit: (limit: string) => void }) {
  const [draft, setDraft] = useState(wipLimitDraft(limit));
  const [known, setKnown] = useState(limit);

  // Re-syncs when the issue changes underneath - see StatusesPage's ColorCell.
  if (limit !== known) {
    setKnown(limit);
    setDraft(wipLimitDraft(limit));
  }

  return (
    <Field label={wipLimitLabel(type)} hint={wipLimitHint(type)}>
      <input
        inputMode="numeric"
        value={draft}
        placeholder={wipLimitPlaceholder(type)}
                onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const next = wipLimitRequest(draft);
          if (next !== wipLimitDraft(limit)) onSetLimit(next);
        }}
      />
    </Field>
  );
}

/**
 * Where this issue is reviewed, editable right where it is read - blur-commit,
 * re-sync when it changes underneath, the way WipLimitField is. For the
 * changeset built out of band, with nowhere else in the web UI to link it
 * back from. Emptying it clears the field, the same as the API reads it -
 * see IssuePatchRequest. A bad address comes back as the server's own
 * sentence, in the page's error line above.
 */
function PullRequestField({ url, onSave }: { url: string | null; onSave: (url: string) => void }) {
  const [draft, setDraft] = useState(url ?? '');
  const [known, setKnown] = useState(url);

  // Re-syncs when the issue changes underneath - see WipLimitField.
  if (url !== known) {
    setKnown(url);
    setDraft(url ?? '');
  }

  return (
    <Field label="Pull request" hint="An absolute address. Emptied, it clears.">
      <input
        type="url"
        value={draft}
        placeholder="https://github.com/owner/repo/pull/12"
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const trimmed = draft.trim();
          if (trimmed !== (url ?? '')) onSave(trimmed);
        }}
      />
    </Field>
  );
}

/**
 * This issue's own runner tags, editable right where they are read -
 * blur-commit, re-sync when they change underneath, the way WipLimitField
 * is. `RunnerTagsField` already renders its own Field around the textarea,
 * so this wraps it in a bare div for the blur handler rather than a second
 * Field, which would stack two "Runner tags" labels in the DOM.
 */
function IssueRunnerTagsOwnField({ tags, busy, onSave }: { tags: string[]; busy: boolean; onSave: (tags: string[]) => void }) {
  const [draft, setDraft] = useState(runnerTagsDraft(tags));
  const [known, setKnown] = useState(tags);

  // Re-syncs when the issue changes underneath - see WipLimitField.
  if (!sameTags(tags, known)) {
    setKnown(tags);
    setDraft(runnerTagsDraft(tags));
  }

  return (
    <div
      onBlur={() => {
        const next = runnerTagsRequest(draft);
        if (!sameTags(next, tags)) onSave(next);
      }}
    >
      <RunnerTagsField
        label="Runner tags"
        hint="One tag per line. Only a runner advertising every one of these, and every tag inherited below, is handed this ticket. Blank adds nothing."
        value={draft}
        busy={busy}
        onChange={setDraft}
      />
    </div>
  );
}

/** One sentence per ancestor or project a tag is inherited from, in order -
    the project unlinked, an issue linked back to its own page. */
function RunnerTagsInherited({ from }: { from: RunnerTagSource[] }) {
  if (from.length === 0) return null;
  return (
    <>
      {from.map((source) => (
        <p key={`${source.kind}-${source.key}`} className="hatch-section-hint text-muted">
          Also {joinTags(source.tags)} from{' '}
          {source.kind === 'issue' ? <Link to={`/issues/${source.key}`}>{source.key}</Link> : runnerTagsFromLabel(source)}.
        </p>
      ))}
    </>
  );
}

/**
 * This issue's own dangerous reason, editable right where it is read -
 * blur-commit, re-sync when it changes underneath, on PullRequestField.
 */
function DangerousOwnField({ reason, busy, onSave }: { reason: string | null; busy: boolean; onSave: (reason: string) => void }) {
  const [draft, setDraft] = useState(dangerousDraft(reason));
  const [known, setKnown] = useState(reason);

  // Re-syncs when the issue changes underneath - see WipLimitField.
  if (reason !== known) {
    setKnown(reason);
    setDraft(dangerousDraft(reason));
  }

  return (
    <Field label="Dangerous" hint="One line: why running this could destabilise a machine. Emptied, it clears the flag.">
      <input
        type="text"
        value={draft}
        maxLength={200}
        disabled={busy}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const next = dangerousRequest(draft);
          if (next !== (reason ?? '')) onSave(next);
        }}
      />
    </Field>
  );
}

/** The sentence naming the ancestor a dangerous reason is inherited from -
    null where the reason is this issue's own, or there is none. */
function DangerousInherited({ from, reason }: { from: string | null; reason: string | null }) {
  if (!from) return null;
  return (
    <p className="hatch-section-hint text-muted">
      Inherited from <Link to={`/issues/${from}`}>{from}</Link>: {reason}
    </p>
  );
}

/** A release that carried a failure: which runner could not go on and why, what the tool said, and a link to the runner. Not a question - it asks for nothing. */
export function ReleaseFailure({ event }: { event: IssueEvent }) {
  const kind = typeof event.payload?.failure === 'string' ? event.payload.failure : '';
  const said = describe(event);
  return (
    <span className="hatch-release-failure">
      <span>{releaseFailureWords(kind, event.actor)}</span>
      {said !== '' && <span className="text-muted"> - {said}</span>}{' '}
      <Link to={`/runners/${encodeURIComponent(event.actor)}`}>{event.actor}</Link>
    </span>
  );
}

/** Who wrote an event: the actor, and where a conversation wrote it, the person it was for - "Nimbus, for Ada". */
export function EventActor({ event }: { event: IssueEvent }) {
  return <span>{event.for ? `${event.actor}, for ${event.for}` : event.actor}</span>;
}

/** The trail, read once somebody opens it: `events` is null until it lands, and `onOpened` is what asks for it.
    `onOlder` reads the next page behind what is shown, while `olderMayExist` says there is one to read - while
    it is true the count is left off, since "(100)" would undercount what a press would find. */
function EventTrail({
  events,
  error = null,
  onOpened,
  olderMayExist,
  olderLoading,
  olderError,
  onOlder,
}: {
  events: IssueEvent[] | null;
  error?: string | null;
  onOpened?: () => void;
  olderMayExist: boolean;
  olderLoading: boolean;
  olderError: string | null;
  onOlder: () => void;
}) {
  return (
    <IssueSection
      id="history"
      title={<NewestFirstTitle>History</NewestFirstTitle>}
      count={olderMayExist ? undefined : events?.length}
      defaultOpen={false}
      onOpened={onOpened}
    >
      {error && <p className="text-danger">{error}</p>}
      {!events && !error && <p className="text-muted">Loading…</p>}
      <ul className="hatch-events">
        {(events ?? []).map((event) => (
          <li key={event.id} className="hatch-event">
            <span className="text-muted">{new Date(event.at).toLocaleString()}</span>
            <Badge>{kindBadge(event.kind)}</Badge>
            <EventActor event={event} />
            {event.kind === 'claim_released' && typeof event.payload?.failure === 'string' ? (
              <ReleaseFailure event={event} />
            ) : (
              <span className="text-muted">{describe(event)}</span>
            )}
          </li>
        ))}
      </ul>
      {olderMayExist && (
        <Button loading={olderLoading} onClick={onOlder}>
          Show older events
        </Button>
      )}
      {olderError && <p className="text-danger">{olderError}</p>}
    </IssueSection>
  );
}

