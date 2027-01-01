import { useId } from 'react';
import { Link } from 'react-router-dom';
import { useSortable } from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
import { ProjectMark, markVars, useCallout } from '@hatch/ui';
import { ClaimBadge } from './ClaimBadge';
import { FlowBand } from './FlowBand';
import { MomentChip } from './MomentChip';
import { ContributionBadge, ContributionMark } from './ContributionMark';
import { ParkedMark } from './ParkedMark';
import { SplitAskedMark } from './SplitAsked';
import { TypeGlyph } from './TypeGlyph';
import { TrunkFixMark } from './TrunkFixMark';
import { statusVars } from '../lib/color';
import type { CardAge } from '../lib/cardAge';
import { dangerousTitle } from '../lib/dangerous';
import { designMarkTitle } from '../lib/design';
import { inheritedSentences } from '../lib/inherited';
import { localModelLevel } from '../lib/localModel';
import { PRE_APPROVAL_LEVELS } from '../lib/preApproval';
import { tileMarks } from '../lib/tileMarks';
import { PRIORITY_LEVELS } from '../lib/priority';
import { humanWorkValue, keepsRunnersOff } from '../lib/humanWork';
import { humanWorkTitle, isBlockedHumanWork, isReadyHumanWork } from '../lib/humanWorkState';
import { projectLogoUrl } from '../lib/projectLogo';
import { isPlainClick, type ClickIntent } from '../lib/pointer';
import type { FlowBandKind } from '../lib/queue';
import type { Spot } from '../lib/spotlight';
import { countWords, needsMe, storyCount, stripLabel } from '../lib/storiesOnEpics';
import { truncate } from '../lib/text';
import { hasTrunkFix } from '../lib/trunkFix';
import type { IssueCard, Project, Status } from '../types';

export interface CardProps {
  card: IssueCard;
  /** Its ready date has not arrived. Shown only when a column's fold is open. */
  waiting?: boolean;
  /** In a column that means the work shipped, where a due date has nothing left to warn about. */
  terminal?: boolean;
  /** The card's own project, resolved by the board - null draws no mark, the
      same key the board always drew before this had anything to add. */
  project?: Project | null;
  /** The epic's own stories, rank order - absent or empty for every other card. */
  stories?: IssueCard[];
  /** How many more stories the epic has that were left out of `stories` - a
      limited board read leaves out the old ones in Done. They are counted, as
      done, but never drawn as a dot or a line. */
  trimmed?: number;
  /** Every column, for a story's own dot colour and title - absent only where `stories` is too. */
  statuses?: Status[];
  /** How long it has sat in its column, when that is longer than normal - null or
      absent for none. Worked out by the board (`cardAge`), which holds the normals. */
  age?: CardAge | null;
  /** Open human work sits somewhere beneath this card: draws the border. Worked
      out by the board (`awaitingHuman`), which holds every card. */
  awaitsHuman?: boolean;
}

interface BoardCardProps {
  /** The console found this one: draw the ring. */
  found?: boolean;
  /** It is not dragged and nothing is dropped on it: a card in the Parking Lot.
      A plain link with the same face. */
  fixed?: boolean;
  /** Absent at phone width (BoardPage's `PhoneColumn`): a tap falls through to
      the `<Link>`'s own navigation, which is AC2's "goes to the issue page" -
      the peek is a desk affordance, a modal over a board still visible behind
      it, and phone width shows no board behind it to peek over. */
  onPeek?: (card: IssueCard) => void;
  /** How many ancestors in this card's lineage group are drawn above it in the
      column - 0 at the top of its own stack. See lib/lineage.ts. Absent from
      CardPreview on purpose: the preview follows the cursor, not a place in a
      column, and takes no indent. */
  depth?: number;
  /** Where this card sits in the work queue, or null/absent for none - see
      lib/queue.ts's `flowBand`. Absent from CardProps on purpose: the preview
      follows the cursor across columns its row does not describe. */
  band?: { kind: FlowBandKind; words: string } | null;
  /** What the callout over the band says - `flowSentence`, null/absent for none. */
  sentence?: string | null;
  /** HA-973's paint for HA-972's spotlight - absent from CardPreview on
      purpose: the card under the cursor during a drag never wears one. */
  spot?: Spot;
  /** The epic's stories are hidden - only meaningful once `stories.length > 0`.
      Default false (expanded). Absent from CardPreview, which draws no lines
      at all and so has nothing to collapse. */
  collapsed?: boolean;
  /** Pressed on the strip, with the card's own key - BoardPage's own state
      decides what `collapsed` is next. Absent wherever `onToggle` would have
      nothing to toggle: CardPreview, and every card with no stories. */
  onToggle?: (key: string) => void;
}

/** Owed an answer, and drawn as such wherever the card is drawn. */
const askingClass = (card: IssueCard) => (card.openQuestions > 0 && !card.parked ? ' asking' : '');

/** Sat in its column longer than is normal for it. A tint over the whole card, so it
    is seen from across the board; the chip carries the words. A parked card is not
    waiting its turn, so it is never aged: see `ageOf`. */
const agedClass = (age?: CardAge | null) => (age ? ' aged' : '');

/** The age a card wears: none while it is parked, whatever the board worked out. */
const ageOf = (card: IssueCard, age?: CardAge | null) => (card.parked ? null : age);

/** The wash says a person can do this now, so only ready human work wears it. */
const humanClass = (card: IssueCard) => (isReadyHumanWork(card) ? ' human' : '');

/** The mark for who works it. Blocked human work is the same mark hollowed out. */
function HumanWorkMark({ card }: { card: IssueCard }) {
  const value = humanWorkValue(card.humanWork);
  const local = card.humanWork === 'local';
  const blocked = !local && isBlockedHumanWork(card);
  return (
    <span
      className={`hatch-card-humanwork ${value.class}${blocked ? ' blocked' : ''}`}
      title={
        local
          ? `Local work - somebody is working this outside the runners, and no runner picks it up${card.humanWorkFrom ? `, inherited from ${card.humanWorkFrom}` : ''}`
          : humanWorkTitle(card)
      }
    >
      {blocked ? '◇' : value.glyph}
    </span>
  );
}

/** Open human work somewhere beneath it. A ring in the human-work colour, drawn
    wherever the card is, the preview under the cursor included. */
const awaitsClass = (awaits?: boolean) => (awaits ? ' awaits-human' : '');

/** Somebody said this one first, or emergency-first. Wherever the card is
    drawn, including the preview under the cursor - a card being moved is
    exactly the card where knowing which one goes first matters. */
const priorityClass = (card: IssueCard) => (card.priority === 'normal' ? '' : ` ${card.priority}`);

/** What the tile says in words about the levels it draws, word for word what
    the marks it replaced said. Low and paused are still marks, and say their own. */
const PRIORITY_SENTENCE: Partial<Record<IssueCard['priority'], string>> = {
  emergency: 'Emergency - the highest priority, first above everything expedited',
  expedited: 'Expedited - this one goes first',
  economy: 'Economy - worked only with usage that would otherwise go spare',
};
const APPROVAL_SENTENCE: Partial<Record<IssueCard['preApproval'], string>> = {
  express: 'Express - carried past a column marked Express skips, with no session',
  preapproved:
    'Pre-approved - the approve press given in advance: carried into the merge column, or closed, with no session',
};

/** Whether the marks row has anything to draw - the same register the
    assignee chip already used alone, now covering the whole row: a card
    with none of these carries no empty row. The tile draws priority above low
    and pre-approval, so neither is a mark. */
const hasMarks = (card: IssueCard, age?: CardAge | null) =>
  !!age ||
  !!card.parked ||
  !!card.splitAskedAt ||
  card.priority === 'low' ||
  card.priority === 'paused' ||
  card.projectPriority === 'paused' ||
  (card.priority === 'normal' && card.projectPriority === 'low') ||
  !!card.preApprovalPassedOverLevel ||
  !!card.priorityPassedOverLevel ||
  card.localModel !== 'none' ||
  keepsRunnersOff(card.humanWork) ||
  !!card.design ||
  !!card.dangerous ||
  hasTrunkFix(card.trunkFix) ||
  !!card.claim ||
  card.openQuestions > 0 ||
  card.held ||
  !!card.stalledAt ||
  !!card.assignee ||
  !!card.noCode;

/**
 * One card. A <Link> as well as a draggable, so middle-click, copy-link and
 * open-in-new-tab all work - an issue key is meant to be passed around, and a
 * div with an onClick would make the one gesture that matters impossible.
 *
 * A plain left click opens the summary instead of navigating (see
 * lib/pointer.ts for where that line is drawn), because the question a board
 * raises is usually "what is this one" rather than "take me to it" - and
 * answering it without leaving the board is the difference between a glance and
 * a round trip.
 *
 * The pointer sensor on the board requires a few pixels of movement before a
 * drag starts, which is what lets the same element be a link, a card and a
 * handle at once.
 *
 * An epic carrying stories (HA-1560) is the one card that is not only the
 * <Link>: `useSortable`'s `setNodeRef` moves to a wrapper `<div>`, and the
 * <Link> becomes `setActivatorNodeRef` instead - the drag handle, carrying
 * `attributes`/`listeners` as it always has, but no longer the only thing on
 * the card. The toggle strip and the story lines below it sit beside the
 * <Link> rather than inside it, so a press on either of them is never a press
 * on the activator and never starts a drag. Every card with no stories still
 * renders the bare <Link> it always has (AC6).
 */
export function BoardCard({
  card,
  waiting = false,
  terminal = false,
  project = null,
  stories = [],
  trimmed = 0,
  statuses = [],
  age: boardAge = null,
  awaitsHuman = false,
  found = false,
  fixed = false,
  onPeek,
  depth = 0,
  band = null,
  sentence = null,
  spot,
  collapsed = false,
  onToggle,
}: CardProps & BoardCardProps) {
  const age = ageOf(card, boardAge);
  const { attributes, listeners, setNodeRef, setActivatorNodeRef, transform, transition, isDragging } = useSortable({
    id: card.key,
    disabled: fixed,
  });
  // A disabled sortable still hands out a button's role and its drag wording.
  const lifting = fixed ? null : { ...attributes, ...listeners };
  // Called whether or not there is a band - a hook cannot sit behind one. Only
  // the listeners and the description are conditional, so with flow-viz off
  // nothing is attached. The key is what Callout.Group's onOpenChange reports
  // as open, which is how BoardPage spotlights the board.
  const tip = useCallout(card.key);
  const nested = depth > 0;
  // Always called, even on a card with no stories, where it goes unused -
  // a hook cannot sit behind the branch below.
  const storiesId = useId();

  const classes = (carrying: boolean) =>
    `hatch-card${carrying ? ' hatch-card--carrying' : ''}${isDragging ? ' dragging' : ''}${waiting ? ' waiting' : ''}${askingClass(card)}${agedClass(age)}${humanClass(card)}${awaitsClass(awaitsHuman)}${band ?' banded' : ''}${priorityClass(card)}${found ? ' found' : ''}${nested ? ' nested' : ''}${spot ? ` hatch-spot-${spot}` : ''}`;
  const style = {
    transform: CSS.Transform.toString(transform),
    transition,
    ...(nested ? { '--card-depth': String(depth) } : null),
  };
  const onFaceClick = (e: ClickIntent & { preventDefault: () => void }) => {
    if (!isPlainClick(e) || !onPeek) return;
    e.preventDefault();
    onPeek(card);
  };
  // After the spreads: dnd-kit's attributes carry an aria-describedby of
  // their own, which a plain prop set earlier would lose to.
  const describedBy =
    [fixed ? null : attributes['aria-describedby'], band ? tip.describedBy : null].filter(Boolean).join(' ') || undefined;

  if (stories.length + trimmed === 0) {
    return (
      <Link
        ref={setNodeRef}
        to={`/issues/${card.key}`}
        className={classes(false)}
        // How the board finds the element again: the console's take scrolls to it and focuses it.
        data-issue-key={card.key}
        // iOS starts its own link drag on a held <a>, which would take the touch from the sensor.
        draggable={false}
        style={style}
        onClick={onFaceClick}
        {...(band ? tip.focus : null)}
        {...lifting}
        aria-describedby={describedBy}
      >
        <CardFace card={card} waiting={waiting} terminal={terminal} project={project} stories={stories} trimmed={trimmed} statuses={statuses} age={age} linkRunner />
        <FlowBand band={band} sentence={sentence ?? undefined} tip={band ? tip : undefined} />
      </Link>
    );
  }

  const { total, done } = storyCount(stories, statuses, trimmed);
  const strip = stripLabel(total, done, stories.filter(needsMe).length, stories.some((s) => s.type === 'work'));

  return (
    <div ref={setNodeRef} className={classes(true)} style={style}>
      <Link
        ref={setActivatorNodeRef}
        to={`/issues/${card.key}`}
        className="hatch-card-face"
        data-issue-key={card.key}
        draggable={false}
        onClick={onFaceClick}
        {...(band ? tip.focus : null)}
        {...lifting}
        aria-describedby={describedBy}
      >
        <CardFace
          card={card}
          waiting={waiting}
          terminal={terminal}
          project={project}
          stories={stories}
          trimmed={trimmed}
          statuses={statuses}
          showStrip={false}
          age={age}
          linkRunner
        />
        <FlowBand band={band} sentence={sentence ?? undefined} tip={band ? tip : undefined} />
      </Link>
      <button
        type="button"
        className="hatch-card-stories"
        aria-expanded={!collapsed}
        aria-controls={storiesId}
        aria-label={strip}
        title={strip}
        onClick={() => onToggle?.(card.key)}
      >
        <StoryStrip stories={stories} statuses={statuses} trimmed={trimmed} />
      </button>
      {!collapsed && <StoryLines id={storiesId} stories={stories} statuses={statuses} onPeek={onPeek} />}
    </div>
  );
}

/**
 * The card that follows the cursor during a drag.
 *
 * Without one, dnd-kit leaves the original card in place at 40% opacity and
 * nothing moves under the hand - the board looked, correctly, like it had not
 * understood the gesture. This is the same face, drawn in an overlay layer that
 * is positioned by the cursor rather than by the column it came from.
 */
export function CardPreview({ card: dragged, waiting = false, terminal = false, project = null, stories = [], trimmed = 0, statuses = [], age = null, awaitsHuman = false }: CardProps) {
  // Drawn as a card in a done column is: the pause is a faint card and the bare glyph. The words belong to the lane.
  const card = dragged.parked ? { ...dragged, parked: null } : dragged;
  return (
    <div className={`hatch-card hatch-card-preview${askingClass(card)}${agedClass(age)}${humanClass(card)}${awaitsClass(awaitsHuman)}${priorityClass(card)}`}>
      <CardFace card={card} waiting={waiting} terminal={terminal} project={project} stories={stories} trimmed={trimmed} statuses={statuses} age={age} />
    </div>
  );
}

/**
 * What is drawn on a card, wherever it is drawn.
 *
 * The title is cut twice over: to a fixed number of characters here, and to a
 * fixed number of lines in CSS. The second is what makes every card the same
 * height; the first is what keeps a pasted paragraph out of the DOM, the
 * tooltip, and the drag preview even though the clamp would have hidden it.
 */
function CardFace({
  card,
  waiting,
  terminal,
  project,
  stories,
  statuses,
  trimmed = 0,
  age = null,
  showStrip = true,
  linkRunner = false,
}: Required<Omit<CardProps, 'card' | 'age' | 'awaitsHuman' | 'trimmed'>> & {
  card: IssueCard;
  trimmed?: number;
  age?: CardAge | null;
  showStrip?: boolean;
  linkRunner?: boolean;
}) {
  const { total, done } = storyCount(stories, statuses, trimmed);
  const said = inheritedSentences(card, card.projectKey);
  // A passed-over level reads as none or normal on the card, so it draws no
  // mark of its own: these two are the only place it shows. Where one is
  // drawn, the honoured marks keep their fixed text, since the sentence then
  // carries the passed-over level and would read as theirs.
  const passedOverPriority = card.priorityPassedOverLevel
    ? PRIORITY_LEVELS.find((l) => l.name === card.priorityPassedOverLevel)
    : undefined;
  const passedOverApproval = card.preApprovalPassedOverLevel
    ? PRE_APPROVAL_LEVELS.find((l) => l.name === card.preApprovalPassedOverLevel)
    : undefined;
  const priorityTitle = card.priorityPassedOverLevel ? null : said.priority;
  const approvalTitle = card.preApprovalPassedOverLevel ? null : said.preApproval;
  // The tile's title is the type's word, then what its flame says, then what its
  // trail says: the sentences the marks it replaced carried.
  const tileTitle = [
    card.type,
    PRIORITY_SENTENCE[card.priority] && (priorityTitle ?? PRIORITY_SENTENCE[card.priority]),
    APPROVAL_SENTENCE[card.preApproval] && (approvalTitle ?? APPROVAL_SENTENCE[card.preApproval]),
  ]
    .filter(Boolean)
    .join('; ');
  // Low and paused are the two levels the tile does not draw, so they keep a mark: a
  // card at normal in a paused project wears the pause too, and one at normal in a
  // low project wears the low mark. A card with a level of its own says more, so
  // only a card at normal takes its project's.
  const lowByProject = card.priority === 'normal' && card.projectPriority === 'low';
  // While the card is parked the parked mark carries the pause, so the bare glyph is not drawn twice.
  const priorityMark =
    card.priority === 'low' ||
    (card.priority === 'paused' && !card.parked) ||
    lowByProject ||
    (card.priority === 'normal' && card.projectPriority === 'paused' && !card.parked);
  // The trail reaches left of the tile, so the contribution mark and the head's key make room for it.
  const trailed = tileMarks(card.preApproval, card.priority).trail !== '';
  return (
    <>
      <TypeGlyph type={card.type} priority={card.priority} preApproval={card.preApproval} title={tileTitle} />
      {card.contribution && (
        <ContributionMark
          className={`hatch-contribution-mark--card${trailed ? ' hatch-contribution-mark--trailed' : ''}`}
        />
      )}
      <div
        className={`hatch-card-head${trailed ? ' hatch-card-head--trailed' : ''}${
          card.contribution ? ' hatch-card-head--contribution' : ''
        }`}
      >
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
        <span
          className={`hatch-card-key${project ? ' hatch-card-key--tinted' : ''}`}
          style={project ? markVars(project.color) : undefined}
        >
          {card.key}
        </span>
      </div>
      {card.contribution && (
        <div className="hatch-card-origin">
          <ContributionBadge contribution={card.contribution} inLink />
        </div>
      )}
      {hasMarks(card, age) && (
        <div className="hatch-card-marks">
          {/* Why it is parked comes before everything: it is the reason the card is where it is. */}
          <ParkedMark card={card} />
          <SplitAskedMark card={card} />
          {/* This one first - a fact about which card to read next. A card
              whose own priority is normal but whose project is paused wears
              the pause mark too, drawn as the project's own doing rather
              than this issue's. */}
          {priorityMark && (
            <span
              className={`hatch-card-expedited ${
                lowByProject ? 'low' : card.priority === 'normal' ? 'paused' : card.priority
              }`}
              title={
                priorityTitle ??
                (card.priority === 'low'
                  ? 'Low - reached after everything normal, and only while the session window is on pace'
                  : lowByProject
                    ? 'Low - its project is low priority; its tickets wait while another project has work'
                    : card.priority === 'normal'
                    ? 'Paused - its project is paused; a person set it aside and the loop leaves it where it stands'
                    : 'Paused - a person set this aside; the loop leaves it where it stands')
              }
            >
              {card.priority === 'low' || lowByProject ? '↓' : '⏸'}
            </span>
          )}
          {passedOverPriority && (
            <span className="hatch-card-expedited passedover" title={said.priority ?? undefined}>
              {passedOverPriority.glyph}
            </span>
          )}
          {card.dangerous && (
            <span className="hatch-card-dangerous" title={dangerousTitle(card.dangerous)}>
              ⚠
            </span>
          )}
          <TrunkFixMark fixes={card.trunkFix} />
          {passedOverApproval && (
            <span className="hatch-card-preapproved passedover" title={said.preApproval ?? undefined}>
              {passedOverApproval.glyph}
            </span>
          )}
          {card.localModel !== 'none' && (
            <span
              className={`hatch-card-localmodel ${card.localModel}`}
              title={`Local model: ${card.localModel}${card.localModelFrom ? `, inherited from ${card.localModelFrom}` : ''}`}
            >
              {localModelLevel(card.localModel).glyph}
            </span>
          )}
          {keepsRunnersOff(card.humanWork) && <HumanWorkMark card={card} />}
          {card.design && (
            <span className="hatch-card-design" title={designMarkTitle(card.designedAt, card.designDoneAt)}>
              ✎
            </span>
          )}
          {card.noCode && (
            <span className="hatch-card-nocode" title={`Finished with no code - ${card.noCode}`}>
              😎
            </span>
          )}
          {/* Something is holding this one right now. On the face rather than on
              the page, so the drag preview carries it too - a card being moved is
              exactly the card where knowing a runner is mid-increment on it
              matters. */}
          <ClaimBadge claim={card.claim} linkRunner={linkRunner} />
          {/* Drawn on the card and not only on the issue page, because a question
              nobody can see is a question nobody answers - and this card is the
              reason the column below it has stopped moving. */}
          {card.openQuestions > 0 && (
            <span
              className="hatch-card-asking"
              title={`${card.openQuestions} unanswered question${card.openQuestions === 1 ? '' : 's'}`}
            >
              ?{card.openQuestions > 1 && <span className="hatch-card-asking-count">{card.openQuestions}</span>}
            </span>
          )}
          {/* Its own badge, distinct from the asking one above - after HA-341 a
              held or stalled issue is no longer a question, and a reader who
              sees the asking badge should still be able to trust that somebody
              is actually being asked something. Held takes precedence, the same
              order markState resolves in, so a card never wears both. */}
          {card.held && (
            <span className="hatch-card-held" title={`Held${card.stalledWhy ? ` - ${card.stalledWhy}` : ''}`}>
              🔒
            </span>
          )}
          {!card.held && card.stalledAt && (
            <span className="hatch-card-stalled" title={`Stalled${card.stalledWhy ? ` - ${card.stalledWhy}` : ''}`}>
              ⏳
            </span>
          )}
          {/* Words as well as the tint, since a tint alone is a colour some readers
              cannot tell. Not drawn where the server did not call the card aged. */}
          {age && (
            <span className="hatch-card-age" title={age.title}>
              <svg viewBox="0 0 16 16" width="12" height="12" aria-hidden="true" focusable="false">
                <circle cx="8" cy="8" r="6.25" fill="none" stroke="currentColor" strokeWidth="1.5" />
                <path d="M8 4.5V8l2.5 1.5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
              </svg>
              {age.words}
            </span>
          )}
          {/* Nothing at all where there is no assignee - not an empty chip and
              not a dash. Most of the board owns nothing, and a placeholder on
              every card would be noise the eye has to skip past to find the
              three that do. */}
          {card.assignee && (
            <span
              className="hatch-card-assignee"
              title={
                card.assignee.kind === 'person'
                  ? `Assigned to ${card.assignee.name} - an unattended pass leaves it alone`
                  : `Assigned to the API key ${card.assignee.name}`
              }
            >
              {card.assignee.name}
            </span>
          )}
        </div>
      )}
      <div className="hatch-card-title" title={card.title}>
        {truncate(card.title)}
      </div>
      {card.parentKey && (
        <div className="hatch-card-parent" title={said.pull ?? undefined}>
          ↳ {card.parentKey}
        </div>
      )}
      {stories.length + trimmed > 0 && showStrip && (
        <div className="hatch-card-stories" aria-label={stripLabel(total, done, stories.filter(needsMe).length, stories.some((s) => s.type === 'work'))}>
          <StoryStrip stories={stories} statuses={statuses} trimmed={trimmed} />
        </div>
      )}
      {(card.dueAt || waiting) && (
        <div className="hatch-card-dates">
          {/* Only a waiting card shows its ready date. Once it has passed it has
              nothing left to say, and every card on the board would carry one. */}
          {waiting && <MomentChip kind="ready" value={card.readyAt} />}
          <MomentChip kind="due" value={card.dueAt} muted={terminal || !!card.parked} />
        </div>
      )}
    </>
  );
}

/**
 * The dots-and-count a story strip draws, with no wrapper of its own - the
 * non-interactive `<div>` (CardPreview, and CardFace's own strip) and the
 * toggle `<button>` (BoardCard, once there is something to collapse) each
 * supply their own element and their own `aria-*`, and share only this.
 */
export function StoryStrip({
  stories,
  statuses,
  trimmed = 0,
}: {
  stories: IssueCard[];
  statuses: Status[];
  trimmed?: number;
}) {
  const { total, done } = storyCount(stories, statuses, trimmed);
  const needing = stories.filter(needsMe).length;
  return (
    <>
      {stories.map((story) => {
        const column = statuses.find((s) => s.id === story.statusId);
        const needs = needsMe(story);
        return (
          <span
            key={story.key}
            className={`hatch-card-story-dot${needs ? ' hatch-card-story-dot--needs-me' : ''}`}
            style={statusVars(column?.color)}
            title={`${story.key} - ${column?.name ?? ''}${needs ? ' - needs me' : ''}`}
          />
        );
      })}
      <span className="hatch-card-stories-words">{countWords(total, done, needing)}</span>
    </>
  );
}

/**
 * Whether a click on a story line is the app's to take over - the same
 * question `isPlainClick` settles for the card's own `<Link>`, curried over
 * the story and the peek callback so the event handler is a pure function of
 * the two: a test calls `lineClick(story, onPeek)` once and exercises the
 * result against a plain object, with no DOM in the run at all.
 *
 * A modified click, or no `onPeek` to call (the phone, which draws no lines),
 * is left to the browser's own navigation to `/issues/{key}`.
 */
export const lineClick =
  (story: IssueCard, onPeek?: (card: IssueCard) => void) =>
  (event: ClickIntent & { preventDefault: () => void }): void => {
    if (!isPlainClick(event) || !onPeek) return;
    event.preventDefault();
    onPeek(story);
  };

/**
 * One line per story, each its own `<Link>` and a sibling of the card's own -
 * never nested inside it, since an anchor inside an anchor is never valid
 * markup and the epic's own click would otherwise win every time.
 */
export function StoryLines({
  id,
  stories,
  statuses,
  onPeek,
}: {
  id: string;
  stories: IssueCard[];
  statuses: Status[];
  onPeek?: (card: IssueCard) => void;
}) {
  return (
    <ul id={id} className="hatch-card-story-lines">
      {stories.map((story) => {
        const column = statuses.find((s) => s.id === story.statusId);
        const needs = needsMe(story);
        return (
          <li key={story.key} style={statusVars(column?.color)}>
            <Link
              className="hatch-card-story-line"
              to={`/issues/${story.key}`}
              title={`${story.key} - ${column?.name ?? ''}${needs ? ' - needs me' : ''}`}
              onClick={lineClick(story, onPeek)}
            >
              <span className={`hatch-card-story-icon${needs ? ' hatch-card-story-icon--needs-me' : ''}`} />
              <span className="hatch-card-story-title">{truncate(story.title)}</span>
              <span className={`hatch-card-story-column${needs ? ' hatch-card-story-column--needs-me' : ''}`}>
                {needs ? 'Needs me' : (column?.name ?? '')}
              </span>
            </Link>
          </li>
        );
      })}
    </ul>
  );
}
