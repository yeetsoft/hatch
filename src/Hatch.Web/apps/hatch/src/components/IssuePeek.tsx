import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ticketPictures } from '../lib/ticketPictures';
import { Button, Modal, ProjectMark } from '@hatch/ui';
import { deleteSplitRequest, getIssue, getIssueQuestions, patchIssue, setLookAgain, setPriority, setPreApproval } from '../api/client';
import { SplitAskedLine } from './SplitAsked';
import type { SplitAskedFields } from '../lib/splitAsked';
import { AddDescription } from './AddDescription';
import { DescriptionEditor } from './DescriptionEditor';
import { PriorityControl, type PriorityOwn } from './PriorityControl';
import { PreApprovalControl, type PreApprovalOwn } from './PreApprovalControl';
import { MomentChip } from './MomentChip';
import { HumanWorkBelow } from './HumanWorkBelow';
import { HumanWorkStrip } from './HumanWorkStrip';
import { Waiting } from './OpenQuestions';
import { PullRequestLink } from './PullRequestLink';
import { StatusPicker } from './StatusPicker';
import { ParkedLine } from './ParkedMark';
import { StatusPill } from './StatusPill';
import { TypeBadge } from './TypeBadge';
import { TrunkFixMark } from './TrunkFixMark';
import { canSplit } from '../lib/split';
import { appHref } from '../lib/basename';
import { categoryStep } from '../lib/category';
import { askToDelete } from '../lib/deletion';
import { designMarkTitle } from '../lib/design';
import { isSettled } from '../lib/columns';
import { inheritedSentences } from '../lib/inherited';
import { message } from '../lib/errors';
import { descriptionHeading, hasDescription, leftWholeLine, hasSpecification, specificationHeading, textPatch, type IssueText } from '../lib/issueTexts';
import { moveBlocked } from '../lib/protectedColumns';
import { fromQuestion } from '../lib/questions';
import { projectLogoUrl } from '../lib/projectLogo';
import { preApprovalStamp, priorityStamp } from '../lib/peekLevels';
import { scopedPath } from '../lib/scope';
import { useScope } from '../lib/useScope';
import { useStandalone } from '../lib/viewport';
import type { AssigneeDirectory, Issue, IssueCard, IssueWriterKind, Parked, Project, Question, Status } from '../types';

/** The two texts the peek reads and who last wrote each. */
export interface PeekTextsValue {
  description: string;
  specification: string;
  descriptionWrittenByKind: IssueWriterKind | null;
  specificationWrittenByKind: IssueWriterKind | null;
  /** Why the upgrade left this ticket whole, and the name it names - see Issue. */
  leftWholeReason?: string | null;
  leftWholeName?: string | null;
}

const textsOf = (issue: Issue): PeekTextsValue => ({
  description: issue.description,
  specification: issue.specification ?? '',
  descriptionWrittenByKind: issue.descriptionWrittenByKind ?? null,
  specificationWrittenByKind: issue.specificationWrittenByKind ?? null,
  leftWholeReason: issue.leftWholeReason ?? null,
  leftWholeName: issue.leftWholeName ?? null,
});

/** The fields of an issue the waiting-to-be-split line reads. */
const splitAskedOf = ({ splitAskedAt, splitAskedQuestion, splitAskedBy, splitHeld }: Issue): SplitAskedFields => ({
  splitAskedAt,
  splitAskedQuestion,
  splitAskedBy,
  splitHeld,
});

/** What the peek had to ask for, and the card it asked about. `texts`
    undefined is "not here yet", which is what the Loading line reads off; so is
    `pullRequestUrl`, where null is the server saying there is none. */
interface Asked {
  key: string | null;
  texts?: PeekTextsValue;
  /** What the issue itself waits on, for the strip's ready sentence to count. */
  dependsOnKeys?: string[];
  pullRequestUrl?: string | null;
  /** Why the board calls this open ticket under an epic stuck, or null. Only the single issue read says. */
  stuck?: string | null;
  /** The mark a person set for a session to split the ticket, and who set it. Only the single issue read says who. */
  split?: SplitAskedFields;
  takingBack?: boolean;
  takeBackError?: string;
  loadError?: string;
  /** What the last save of each text was refused with. */
  saveError?: Partial<Record<IssueText, string>>;
  /** The card's own open questions, fetched only while it has any - undefined
      is "not back yet". */
  questions?: Question[];
  questionsError?: string;
  /** What the server last said about the level in effect, the issue's own
      level and where the effective one came from, or undefined while the
      card's own value stands. */
  priority?: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused';
  priorityOwn?: PriorityOwn;
  priorityFrom?: string | null;
  priorityError?: string;
  priorityBusy?: boolean;
  /** What the server last said about why the card is parked, drawn in preference to the card's own after a day to
      look again is set or cleared: the Ballot does not read its card again. Null is the server saying it is not parked. */
  parked?: Parked | null;
  lookAgainBusy?: boolean;
  lookAgainError?: string;
  /** A move is out for this card: the status picker's pill stays disabled
      until it answers. */
  moving?: boolean;
  moveError?: string;
  /** A delete is out for this card: its button is busy until it answers. */
  deleting?: boolean;
  deleteError?: string;
  /** The same, for pre-approval. */
  preApproval?: 'none' | 'express' | 'preapproved';
  preApprovalOwn?: PreApprovalOwn;
  preApprovalFrom?: string | null;
  preApprovalError?: string;
  preApprovalBusy?: boolean;
}

/**
 * What a card says when you click it: everything the board already knew, at
 * once, plus the one field people open a card to read.
 *
 * Key, type, title, column, parent and dates came down with the board
 * (IssueCardDto), so the dialog paints the moment it opens. The description is
 * the exception, and it is fetched here rather than shipped with every card:
 * putting it on the board would slow the request every visit makes to save one
 * on the clicks that actually want a brief. So it arrives a moment later, under
 * its own heading, and can be fixed where it is read - skimming a column and
 * correcting a brief are then the same gesture.
 *
 * The comments and the history are still deliberately not fetched: they are the
 * reason the issue page exists, and so are the title, the type, the column, the
 * parent and the dates. This dialog adds one read, not a second issue page, and
 * it still hands over two ways to go further: the full issue in this tab, or in
 * a new one.
 *
 * That one read also brings the pull request, which shows as the chip the issue
 * page draws, in the row under the key. It rides on the fetch rather than on
 * the card because only this dialog reads it: putting it on IssueCardDto would
 * widen every board payload for a field no card draws. Like the description it
 * is absent until the read answers, so a card that is still loading, or could
 * not be read, shows no chip.
 *
 * It is laid out against the modal's `footer`: the three ways out sit under the
 * body rather than at the end of it, so a card whose brief runs to a page still
 * opens on a dialog you can close. The description gets a box of its own inside
 * that - a paragraph's worth, the same in both views - because the field people
 * open a card to skim should not be the field that fills the dialog.
 *
 * The status pill doubles as the way to move the card: pressed, it opens the
 * same column list the issue page's status bar offers (`StatusPicker`,
 * `StatusSteps`). A move goes through `onMove` rather than growing its own
 * request here, so it is the board's one move path - the same one a drag
 * takes - that earns the drop's Undo chicklet and its offer to close what is
 * under a card sent into a terminal column or onto the shelf. The delete goes
 * up through `onDelete` for the same reason: the board owns closing the peek
 * and repainting, so the dialog only asks, and shows a refusal.
 */
export function IssuePeek({
  card,
  status,
  statuses,
  directory,
  project,
  humanBelow,
  cards,
  projectsByKey,
  onExpedited,
  onPriority,
  onMove,
  onRemand,
  onSplit,
  onDelete,
  onClose,
  reread,
}: {
  card: IssueCard | null;
  /** The column it is sitting in, or undefined if the board has moved underneath. */
  status?: Status;
  /** Every column, deferred ones included - `board.statuses` - for the status
      picker's band. */
  statuses: Status[];
  /** Everybody who could own an issue, and who the caller is - fetched once by
      the board and handed down, so a dialog opening does not cost a request to
      find out whether the reader is a person. Null while it is still loading,
      or where it could not be read. */
  directory: AssigneeDirectory | null;
  /** The card's own project, resolved by the board - fetched once by the
      board and handed down, the same convention as `directory`. Null draws no
      mark, exactly as today. */
  project?: Project | null;
  /** The nearest ready human work beneath the card, in board order -
      `humanWorkBeneath` on the board's scoped cards. Listed first in the peek,
      five rows at most. Omitted or empty draws no list and no heading (the
      Ballot passes none). */
  humanBelow?: IssueCard[];
  /** The board's scoped cards by key, for the strip's rows of what the card
      waits on. Omitted (the Ballot passes none), a row draws as its key alone. */
  cards?: Map<string, IssueCard>;
  /** Every project, keyed, for the move permission check - independent of
      `project` above, which is display-only and reads null on a single-project
      board regardless of the real project's `canApprove`. Omitted the same as
      not found: `moveBlocked` already treats that as fails-closed. */
  projectsByKey?: Map<string, Project>;
  /** Something on this card changed on the server: the board reloads. */
  onExpedited: () => void;
  /** Set the card's own priority through the host, which repaints and reloads
      itself. Absent, the peek writes it and says `onExpedited` (the Ballot). */
  onPriority?: (key: string, next: PriorityOwn) => Promise<Issue>;
  /** Move the card to another column, the same path a drag takes. Rejects with
      the server's own sentence on a refusal. Absent where the host has no move
      path of its own (the Ballot): the status then draws as a plain pill. */
  onMove?: (key: string, statusId: number) => Promise<void>;
  /** Ask to remand the card to a dream in a deferred column. The board opens
      the dialog; the peek stays open under it. Absent along with `onMove`. */
  onRemand?: (key: string, statusId: number) => void;
  /** Ask to split the card's epic at its blocker. Offered on an epic, and on an open card the board calls stuck. */
  onSplit?: (key: string) => void;
  /** Delete the card. The board closes the peek and reloads on success; rejects
      with the server's own sentence on a refusal. Absent, the footer draws no
      Delete. */
  onDelete?: (key: string) => Promise<void>;
  onClose: () => void;
  /** Bumped to read the card again without closing it - a split made from its
      own Split button leaves a note under `## Split off` that the first read
      missed (the Ballot passes none). */
  reread?: number;
}) {
  const key = card?.key ?? null;
  /* Everything that had to be asked for, and the card it was asked for.

     One slot rather than three, because which card the answers belong to is
     the thing that has to be right: a response is applied only while its own
     key is still the key on screen, and that guard is the state itself rather
     than a flag beside it, so there is nothing to fall out of step with what
     is drawn. It covers the fetch and the save alike - a save has no cleanup
     function to hang a cancellation flag on, and two stale rules that differ
     is the drift this component is otherwise removing. Without it, a request
     resolving after the operator has clicked a different card paints the old
     issue's brief on the new one. */
  const [asked, setAsked] = useState<Asked>({ key });

  /* Reset while rendering rather than in an effect, which is the same shape as
     the draft reconciliation in DescriptionEditor: the new card's title and
     the old card's description never reach the screen together, because React
     re-renders on this before it commits. An effect would clear it a frame
     late. BoardPage mounts the peek permanently with card={null} while it is
     closed, so nothing here ever unmounts on its own and this is the only
     thing that clears it. */
  if (asked.key !== key) setAsked({ key });

  /* A level the peek asked for is drawn in preference to the card's, so the
     pill answers at once. It is stale once the card's own value moves - the
     board reloaded after the press, or after the console set the level - and
     the card is then the newer word. Cleared the same way, while rendering,
     when what the card says about the level changes. */
  const cardPriority = priorityStamp(card);
  const cardPreApproval = preApprovalStamp(card);
  const [seenPriority, setSeenPriority] = useState(cardPriority);
  const [seenPreApproval, setSeenPreApproval] = useState(cardPreApproval);
  if (seenPriority !== cardPriority) {
    setSeenPriority(cardPriority);
    setAsked((prev) => ({ ...prev, priority: undefined, priorityOwn: undefined, priorityFrom: undefined }));
  }
  /* The same for the day to look again: the card's own pause is the newer word once it moves. */
  const cardParked = JSON.stringify(card?.parked ?? null);
  const [seenParked, setSeenParked] = useState(cardParked);
  if (seenParked !== cardParked) {
    setSeenParked(cardParked);
    setAsked((prev) => ({ ...prev, parked: undefined }));
  }
  if (seenPreApproval !== cardPreApproval) {
    setSeenPreApproval(cardPreApproval);
    setAsked((prev) => ({
      ...prev,
      preApproval: undefined,
      preApprovalOwn: undefined,
      preApprovalFrom: undefined,
    }));
  }

  /** Records an answer, if the card it was asked about is still the one on screen. */
  const apply = useCallback((about: string, answer: Partial<Asked>) => {
    setAsked((prev) => (prev.key === about ? { ...prev, ...answer } : prev));
  }, []);

  useEffect(() => {
    if (!key) return;
    getIssue(key)
      .then((issue) => apply(key, {
          texts: textsOf(issue),
          dependsOnKeys: issue.dependsOnKeys,
          pullRequestUrl: issue.pullRequestUrl,
          stuck: issue.stuck ?? null,
          split: splitAskedOf(issue),
          loadError: undefined,
        }),
      )
      .catch((err: unknown) => apply(key, { loadError: message(err) }));

    if ((card?.openQuestions ?? 0) > 0) {
      getIssueQuestions(key)
        .then((questions) => apply(key, { questions }))
        .catch((err: unknown) => apply(key, { questionsError: message(err) }));
    }
    // `asked` is not reset here: the old text stays on screen until the new
    // text arrives, the same as the first read.
  }, [key, apply, reread, card?.splitAskedAt]);

  /* Re-reads this card's own questions and reloads the board behind the
     dialog; the dialog itself never closes - a card can carry more than one
     question, and answering one is not a reason to lose the others. */
  const answered = useCallback(() => {
    if (!key) return;
    apply(key, { questionsError: undefined });
    getIssueQuestions(key)
      .then((questions) => apply(key, { questions }))
      .catch((err: unknown) => apply(key, { questionsError: message(err) }));
    onExpedited();
  }, [key, apply, onExpedited]);

  /* Takes the mark back. The board reloads, since the card carries the mark too. */
  const takeBackSplit = useCallback(async () => {
    if (!key) return;
    apply(key, { takingBack: true, takeBackError: undefined });
    try {
      const issue = await deleteSplitRequest(key);
      apply(key, { split: splitAskedOf(issue), takingBack: false });
      onExpedited();
    } catch (err) {
      apply(key, { takingBack: false, takeBackError: message(err) });
    }
  }, [key, apply, onExpedited]);

  /* Never throws: DescriptionEditor awaits this and reads the answer, and a
     rejection would leave it reading busy for ever. The board is not reloaded -
     no card draws a description, so there is nothing out there for this to
     change. */
  const save = useCallback(
    async (which: IssueText, next: string): Promise<boolean> => {
      if (!key) return false;
      apply(key, { saveError: undefined });
      try {
        // That text alone: saving one must not re-send the other.
        const issue = await patchIssue(key, textPatch(which, next));
        // From the answer, so the heading follows a save with no reload.
        apply(key, { texts: textsOf(issue), pullRequestUrl: issue.pullRequestUrl });
        return true;
      } catch (err) {
        apply(key, { saveError: { [which]: message(err) } });
        return false;
      }
    },
    [key, apply],
  );

  /* This one first, or further, or no longer. Its own endpoint - the write is
     closed to an API key - and it repaints from the answer rather than from
     the press: the server's value is what is drawn, and a refusal leaves the
     control saying what the issue still holds with the sentence beside it.
     The board behind the dialog is reloaded too, because the float moves the
     card. */
  const changePriority = useCallback(
    async (next: PriorityOwn) => {
      if (!key) return;
      apply(key, { priorityBusy: true, priorityError: undefined });
      try {
        const issue = await (onPriority ? onPriority(key, next) : setPriority(key, next));
        apply(key, {
          priority: issue.priority,
          priorityOwn: issue.priorityOwn,
          priorityFrom: issue.priorityFrom,
          priorityBusy: false,
        });
        if (!onPriority) onExpedited();
      } catch (err) {
        apply(key, { priorityBusy: false, priorityError: message(err) });
      }
    },
    [key, apply, onExpedited, onPriority],
  );

  /* The day to look again, set or cleared from the parked line. Drawn from the answer, as `changePriority` is;
     the board behind is read again so the card's mark follows. A refusal is shown under the control. */
  const changeLookAgain = useCallback(
    async (on: string | null) => {
      if (!key) return;
      apply(key, { lookAgainBusy: true, lookAgainError: undefined });
      try {
        const issue = await setLookAgain(key, on);
        apply(key, { parked: issue.parked ?? null, lookAgainBusy: false });
        onExpedited();
      } catch (err) {
        apply(key, { lookAgainBusy: false, lookAgainError: message(err) });
      }
    },
    [key, apply, onExpedited],
  );

  /* The board's own move path - the optimistic repaint, the request and the
     reload all live in BoardPage's `send`/`commit`, so a refusal has already
     reloaded the board by the time it reaches here. This only tracks the one
     thing that is this dialog's alone: the pill is busy while the request is
     out, and the server's sentence is shown beside the chips on a refusal. */
  const move = useCallback(
    async (statusId: number) => {
      if (!key) return;
      apply(key, { moving: true, moveError: undefined });
      try {
        await onMove?.(key, statusId);
        apply(key, { moving: false });
      } catch (err) {
        apply(key, { moving: false, moveError: message(err) });
      }
    },
    [key, apply, onMove],
  );

  /* Asks first, with the same native confirm and the same sentence as the
     issue page. On success the board has already closed the peek, so there is
     nothing to apply; `apply` is key-guarded in any case. */
  const remove = useCallback(async () => {
    if (!key || !onDelete) return;
    apply(key, { deleting: true, deleteError: undefined });
    const done = await askToDelete(key, (q) => confirm(q), onDelete);
    if (done.outcome === 'cancelled') apply(key, { deleting: false });
    else if (done.outcome === 'refused') apply(key, { deleting: false, deleteError: done.error });
  }, [key, apply, onDelete]);

  /* The approve press given in advance, or no longer. Its own endpoint - the
     write is closed to an API key - and otherwise exactly `changePriority`. */
  const changePreApproval = useCallback(
    async (next: PreApprovalOwn) => {
      if (!key) return;
      apply(key, { preApprovalBusy: true, preApprovalError: undefined });
      try {
        const issue = await setPreApproval(key, next);
        apply(key, {
          preApproval: issue.preApproval,
          preApprovalOwn: issue.preApprovalOwn,
          preApprovalFrom: issue.preApprovalFrom,
          preApprovalBusy: false,
        });
        onExpedited();
      } catch (err) {
        apply(key, { preApprovalBusy: false, preApprovalError: message(err) });
      }
    },
    [key, apply, onExpedited],
  );

  const standalone = useStandalone();
  const { keys } = useScope();

  // Rendered unconditionally so the dialog's own open/closed handling - focus,
  // escape, the scrim - is the one that runs. Its title needs a card, though,
  // so a closed peek has nothing to say. Below every hook: the rules of hooks
  // are an error here.
  if (!card) return <Modal open={false} onClose={onClose} title="" />;

  const moveProject = projectsByKey?.get(card.projectKey) ?? null;
  const said = inheritedSentences(card, card.projectKey);

  // Shipped or shelved: either way nobody is waiting on the date any more, so
  // the due chip stops warning. The same call the issue page makes.
  const stopped = isSettled(status);

  return (
    <Modal
      open
      onClose={onClose}
      title={
        <span className="hatch-peek-key">
          {project && (
            <ProjectMark
              size="sm"
              letters={project.key}
              color={project.color}
              icon={project.icon}
              logoUrl={projectLogoUrl(project)}
              title={project.name}
            />
          )}
          {card.key}
        </span>
      }
      footer={
        <div className="hatch-form-actions">
          {/* Leftmost, away from the primary "Open the issue". */}
          {onDelete && (
            <Button variant="danger" loading={asked.deleting ?? false} onClick={() => void remove()}>
              Delete
            </Button>
          )}
          {/* An anchor rather than a <Link>: target="_blank" opens a second
              document, which React Router does not route. appHref is what keeps
              that second document on the right prefix - see lib/basename.ts.
              Also conditional on useStandalone(): in the installed app there is
              no second document to open into, and "Open the issue" beside it is
              the only way out there is. */}
          {!standalone && (
            <Button as="a" href={appHref(scopedPath(`/issues/${card.key}`, keys))} target="_blank" rel="noreferrer">
              New tab ↗
            </Button>
          )}
          <Button as={Link} variant="primary" to={`/issues/${card.key}`} onClick={onClose}>
            Open the issue
          </Button>
        </div>
      }
    >
      {/* data-console-over: the console may open over this dialog (components/ConsoleProvider.tsx). */}
      <div className="hatch-peek" data-console-over="">
        <HumanWorkStrip
          subject={card}
          cards={cards}
          statuses={statuses}
          dependsOnKeys={asked.dependsOnKeys}
          onFollow={onClose}
          compact
        />
        <HumanWorkBelow cards={humanBelow ?? []} moreTo={`/issues/${card.key}`} onFollow={onClose} />
        <div className="hatch-peek-meta">
          <TypeBadge type={card.type} />
          {(card.category === 'feature' || card.category === 'bug') && (
            <span className={`hatch-category-pill hatch-peek-category ${categoryStep(card.category).class}`}>
              <span aria-hidden="true">{categoryStep(card.category).glyph}</span> {categoryStep(card.category).word}
            </span>
          )}
          <TrunkFixMark fixes={card.trunkFix} />
          {status && !onMove && <StatusPill status={status} size="sm" />}
          {status && onMove && (
            <StatusPicker
              key={card.key}
              issueKey={card.key}
              status={status}
              statuses={statuses}
              busy={asked.moving ?? false}
              onMove={(statusId) => void move(statusId)}
              onRemand={(statusId) => onRemand?.(card.key, statusId)}
              blocked={(target) => moveBlocked(target, moveProject, card)}
            />
          )}
          {onSplit && canSplit(card.type, status, asked.stuck, !!card.hasChildren) && (
            <Button onClick={() => onSplit(card.key)}>Split</Button>
          )}
          {card.parentKey && (
            <Link to={`/issues/${card.parentKey}`} onClick={onClose}>
              ↳ {card.parentKey}
            </Link>
          )}
          {said.pull && <span className="text-muted">{said.pull}</span>}
          {/* No onClose, unlike the parent link: this leaves Hatch for a new
              tab, and the card is meant to still be here when they come back. */}
          <PullRequestLink url={asked.pullRequestUrl ?? null} />
          {asked.moveError && <span className="text-danger">{asked.moveError}</span>}
          {asked.deleteError && <span className="text-danger">{asked.deleteError}</span>}
        </div>

        <p className="hatch-peek-title">{card.title}</p>
        <ParkedLine
          key={card.key}
          card={asked.parked !== undefined ? { ...card, parked: asked.parked } : card}
          clamp
          onLookAgain={(on) => void changeLookAgain(on)}
          busy={asked.lookAgainBusy ?? false}
        />
        {asked.lookAgainError && <p className="text-danger">{asked.lookAgainError}</p>}
        <SplitAskedLine
          issue={asked.split ?? {}}
          clamp
          busy={asked.takingBack ?? false}
          onTakeBack={directory?.me?.kind === 'person' ? () => void takeBackSplit() : undefined}
        />
        {asked.takeBackError && <p className="text-danger">{asked.takeBackError}</p>}

        {/* The same control the issue page draws, so a card's level changes
            without leaving the board. The card's own value until the server has
            said otherwise: the board is reloaded on a press, but the dialog
            stays open over it, and a control that waited for the refetch to
            catch up would read as not having noticed. */}
        <div className="hatch-peek-priority">
          <PriorityControl
            issueKey={card.key}
            priority={asked.priority ?? card.priority}
            priorityOwn={asked.priorityOwn ?? card.priorityOwn}
            priorityFrom={asked.priorityFrom !== undefined ? asked.priorityFrom : card.priorityFrom}
            passedOver={said.priority}
            directory={directory}
            busy={asked.priorityBusy ?? false}
            onChange={(next) => void changePriority(next)}
          />
          {asked.priorityError && <span className="text-danger">{asked.priorityError}</span>}
          <PreApprovalControl
            issueKey={card.key}
            preApproval={asked.preApproval ?? card.preApproval}
            preApprovalOwn={asked.preApprovalOwn ?? card.preApprovalOwn}
            preApprovalFrom={asked.preApprovalFrom !== undefined ? asked.preApprovalFrom : card.preApprovalFrom}
            passedOver={said.preApproval}
            canApprove={moveProject?.canApprove ?? false}
            directory={directory}
            busy={asked.preApprovalBusy ?? false}
            onChange={(next) => void changePreApproval(next)}
          />
          {asked.preApprovalError && <span className="text-danger">{asked.preApprovalError}</span>}
        </div>

        {(card.readyAt || card.dueAt) && (
          <div className="hatch-card-dates">
            <MomentChip kind="ready" value={card.readyAt} />
            <MomentChip kind="due" value={card.dueAt} muted={stopped} />
          </div>
        )}

        {card.noCode && (
          <p className="hatch-peek-nocode">
            <strong>No code</strong> Finished with no code: {card.noCode}
          </p>
        )}

        {card.design && (
          <p className="hatch-peek-design">
            <strong>Design</strong> {designMarkTitle(card.designedAt, card.designDoneAt)}
          </p>
        )}

        {card.openQuestions > 0 &&
          (asked.questionsError ? (
            <p className="text-danger">{asked.questionsError}</p>
          ) : asked.questions === undefined ? (
            <p className="text-muted">Loading…</p>
          ) : (
            <Waiting
              issueKey={card.key}
              questions={asked.questions.map(fromQuestion)}
              pictures={asked.texts && ticketPictures(asked.texts.specification, asked.texts.description)}
              obviated={false}
              onAnswered={answered}
              onLeveled={answered}
            />
          ))}

        <PeekTexts
          cardKey={card.key}
          texts={asked.texts}
          loadError={asked.loadError}
          errors={asked.saveError}
          onSave={save}
        />
      </div>
    </Modal>
  );
}

/**
 * The description, then - where the issue has one - the Specification, each in
 * a box of its own with its own editor. A function of its props alone, so a
 * static render can hold it: the effect that loads the texts never runs there.
 * The description does not fold here, and neither text is clamped.
 */
export function PeekTexts({
  cardKey,
  texts,
  loadError,
  errors,
  onSave,
}: {
  cardKey: string;
  /** Undefined while the read is out. */
  texts?: PeekTextsValue;
  loadError?: string;
  errors?: Partial<Record<IssueText, string>>;
  onSave: (which: IssueText, next: string) => Promise<boolean>;
}) {
  const head = (text: string) => <h4 className="hatch-section-title">{text}</h4>;

  if (loadError || texts === undefined) {
    const title = head('Description');
    return (
      <div className="hatch-peek-description">
        <div className="hatch-section-head">{title}</div>
        {loadError ? <p className="text-danger">{loadError}</p> : <p className="text-muted">Loading…</p>}
      </div>
    );
  }

  const leftWhole = leftWholeLine(texts.leftWholeReason, texts.leftWholeName);

  return (
    <>
      <div className="hatch-peek-description">
        {/* The key is load-bearing: it is what gives a second card a fresh
            draft and a fresh preview flag rather than the first card's. */}
        {hasSpecification(texts.specification) && !hasDescription(texts.description) ? (
          // A Specification with no description: say so, and offer to write
          // one, rather than an empty box or a writer's name (HA-2929).
          <AddDescription
            key={cardKey}
            title={head('Description')}
            value={texts.description}
            onSave={(next) => onSave('description', next)}
            error={errors?.description ?? null}
            editorClassName="hatch-peek-box"
            previewClassName="hatch-peek-box"
            rows={8}
          />
        ) : (
          <DescriptionEditor
            key={cardKey}
            title={head(descriptionHeading(texts.descriptionWrittenByKind))}
            note={leftWhole && <p className="text-muted">{leftWhole}</p>}
            value={texts.description}
            onSave={(next) => onSave('description', next)}
            error={errors?.description ?? null}
            editorClassName="hatch-peek-box"
            previewClassName="hatch-peek-box"
            rows={8}
          />
        )}
      </div>
      {hasSpecification(texts.specification) && (
        <div className="hatch-peek-description hatch-issue-section--highlight">
          <DescriptionEditor
            key={cardKey}
            noun="specification"
            title={head(specificationHeading(texts.specificationWrittenByKind))}
            value={texts.specification}
            onSave={(next) => onSave('specification', next)}
            error={errors?.specification ?? null}
            editorClassName="hatch-peek-box"
            previewClassName="hatch-peek-box"
            rows={8}
          />
        </div>
      )}
    </>
  );
}
